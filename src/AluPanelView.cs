using System;
using System.Drawing;
using System.Windows.Forms;

namespace KeyboardLock.Alu
{
    /// <summary>
    /// 承载 <see cref="AluPanelRenderer"/> 的控件：把鼠标事件翻译成面板动作，
    /// 并用 <see cref="AluAnimator"/> 驱动滑块、悬停、按压与 LED 呼吸。
    ///
    /// 交互：
    ///   · 主键 / 状态窗点击切换锁定；
    ///   · 滑块可按住拖拽，松手时过半吸附翻转，未过半回弹；
    ///   · 标题栏拖动窗口，右上角双键最小化 / 收进托盘。
    /// </summary>
    internal sealed class AluPanelView : Control
    {
        private readonly AluPanelRenderer renderer = new AluPanelRenderer();
        private readonly AluAnimator animator = new AluAnimator();
        private readonly Timer breathTimer = new Timer();

        private AluHitTarget pressedTarget = AluHitTarget.None;
        private AluHitTarget hoverTarget = AluHitTarget.None;
        private AluPanelState state = AluPanelState.Unlocked;
        private bool sliderDragging;
        private int dragStartX;
        private float dragStartPosition;
        private float breathPhase;

        /// <summary>点一下凹槽模块、主操作键或滑块导轨（切换锁定）。</summary>
        public event EventHandler ToggleRequested;

        /// <summary>点最小化。</summary>
        public event EventHandler MinimizeRequested;

        /// <summary>点关闭（收进托盘）。</summary>
        public event EventHandler CloseToTrayRequested;

        /// <summary>在标题栏上按下鼠标（拖动窗口）。</summary>
        public event EventHandler DragRequested;

        public AluPanelView()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.UserPaint |
                     ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.ResizeRedraw |
                     ControlStyles.Selectable, true);
            DoubleBuffered = true;
            TabStop = false;
            BackColor = AluPalette.ChassisMid;

            renderer.State = AluPanelState.Unlocked;
            renderer.Scope = LockPolicy.LockScope.AllKeyboards;
            renderer.SliderPosition = 0f;

            animator.Frame += OnAnimatorFrame;

            breathTimer.Interval = 40; // 25fps 低频呼吸，静止时完全停表
            breathTimer.Tick += OnBreathTick;
        }

        /// <summary>面板状态；变更后滑块以 180ms 阻尼动画滑向目标，同时启停 LED 呼吸。</summary>
        public AluPanelState State
        {
            get { return state; }
            set
            {
                if (state == value)
                    return;

                state = value;
                renderer.State = value;

                if (sliderDragging)
                    EndSliderDrag(false);

                float target = value == AluPanelState.Locked ? 1f : 0f;
                animator.AnimateTo(AluAnimator.ChannelSlider, target, 180, AluEase.EaseOutCubic);
                UpdateBreathTimer();
                Invalidate();
            }
        }

        /// <summary>当前实际生效的锁定范围（状态窗副文案）。</summary>
        public LockPolicy.LockScope Scope
        {
            get { return renderer.Scope; }
            set
            {
                if (renderer.Scope == value)
                    return;
                renderer.Scope = value;
                Invalidate(renderer.StatusBounds);
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            renderer.Draw(e.Graphics, ClientSize, e.ClipRectangle);
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);

            if (sliderDragging)
            {
                float travel = renderer.Metrics.ThumbTravel;
                if (travel <= 0f)
                    return;

                float position = dragStartPosition + (e.X - dragStartX) / travel;
                if (position < 0f)
                    position = 0f;
                if (position > 1f)
                    position = 1f;

                renderer.SliderPosition = position;
                Invalidate(renderer.SliderBounds);
                return;
            }

            SetHover(renderer.HitTest(e.Location));
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            if (!sliderDragging)
                SetHover(AluHitTarget.None);
        }

        private void SetHover(AluHitTarget target)
        {
            if (target == hoverTarget)
                return;

            hoverTarget = target;
            animator.AnimateTo(AluAnimator.ChannelHoverMain,
                target == AluHitTarget.MainButton ? 1f : 0f, 100, AluEase.EaseOutCubic);
            animator.AnimateTo(AluAnimator.ChannelHoverMinimize,
                target == AluHitTarget.Minimize ? 1f : 0f, 100, AluEase.EaseOutCubic);
            animator.AnimateTo(AluAnimator.ChannelHoverClose,
                target == AluHitTarget.CloseToTray ? 1f : 0f, 100, AluEase.EaseOutCubic);

            UpdateCursor(target);
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);

            if (e.Button != MouseButtons.Left)
                return;

            AluHitTarget target = renderer.HitTest(e.Location);

            if (target == AluHitTarget.TitleBar)
            {
                // 交给系统原生移动循环，行为与拖动标题栏一致。
                Raise(DragRequested);
                return;
            }

            if (!renderer.IsInteractive(target))
                return;

            if (target == AluHitTarget.SliderBay)
            {
                sliderDragging = true;
                dragStartX = e.X;
                dragStartPosition = renderer.SliderPosition;
                renderer.DraggingSlider = true;
                animator.SetImmediate(AluAnimator.ChannelSlider, renderer.SliderPosition);
                Capture = true;
                Invalidate(renderer.SliderBounds);
                return;
            }

            pressedTarget = target;
            Capture = true;

            if (target == AluHitTarget.MainButton)
                animator.AnimateTo(AluAnimator.ChannelPressMain, 1f, 70, AluEase.EaseOutCubic);
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);

            if (e.Button != MouseButtons.Left)
                return;

            if (sliderDragging)
            {
                float position = renderer.SliderPosition;
                int moved = Math.Abs(e.X - dragStartX);
                // 先只结束拖拽，不预先回弹；是否翻转/回弹由下面唯一分支决定，避免两次反向动画。
                EndSliderDrag(false);

                if (moved < 4)
                {
                    // 点在导轨上但没拖动：等同点击模块切换。
                    Raise(ToggleRequested);
                    return;
                }

                bool wantLocked = position >= 0.5f;
                bool isLocked = state == AluPanelState.Locked;
                if (wantLocked != isLocked)
                {
                    Raise(ToggleRequested);
                }
                else
                {
                    animator.AnimateTo(AluAnimator.ChannelSlider,
                        wantLocked ? 1f : 0f, 180, AluEase.EaseOutCubic);
                }
                return;
            }

            AluHitTarget target = renderer.HitTest(e.Location);
            AluHitTarget released = pressedTarget;
            ClearPressedState();
            Capture = false;

            if (released == AluHitTarget.None || released != target)
                return;

            switch (released)
            {
                case AluHitTarget.Minimize:
                    Raise(MinimizeRequested);
                    break;
                case AluHitTarget.CloseToTray:
                    Raise(CloseToTrayRequested);
                    break;
                case AluHitTarget.ToggleModule:
                case AluHitTarget.MainButton:
                    Raise(ToggleRequested);
                    break;
            }
        }

        protected override void OnMouseCaptureChanged(EventArgs e)
        {
            base.OnMouseCaptureChanged(e);

            if (!Capture)
            {
                if (sliderDragging)
                    EndSliderDrag(true);
                ClearPressedState();
            }
        }

        private void EndSliderDrag(bool scheduleSnap)
        {
            sliderDragging = false;
            renderer.DraggingSlider = false;
            if (Capture)
                Capture = false;
            Invalidate(renderer.SliderBounds);

            if (scheduleSnap)
            {
                float target = state == AluPanelState.Locked ? 1f : 0f;
                animator.AnimateTo(AluAnimator.ChannelSlider, target, 180, AluEase.EaseOutCubic);
            }
        }

        private void ClearPressedState()
        {
            pressedTarget = AluHitTarget.None;
            if (animator.GetValue(AluAnimator.ChannelPressMain) > 0f)
                animator.AnimateTo(AluAnimator.ChannelPressMain, 0f, 70, AluEase.EaseOutCubic);
        }

        private void OnAnimatorFrame()
        {
            float slider = animator.GetValue(AluAnimator.ChannelSlider);
            float hoverMain = animator.GetValue(AluAnimator.ChannelHoverMain);
            float pressMain = animator.GetValue(AluAnimator.ChannelPressMain);
            float hoverMinimize = animator.GetValue(AluAnimator.ChannelHoverMinimize);
            float hoverClose = animator.GetValue(AluAnimator.ChannelHoverClose);

            bool sliderChanged = slider != renderer.SliderPosition;
            bool mainChanged = hoverMain != renderer.HoverMain || pressMain != renderer.PressMain;
            bool windowKeysChanged = hoverMinimize != renderer.HoverMinimize || hoverClose != renderer.HoverClose;

            renderer.SliderPosition = slider;
            renderer.HoverMain = hoverMain;
            renderer.PressMain = pressMain;
            renderer.HoverMinimize = hoverMinimize;
            renderer.HoverClose = hoverClose;

            // 只失效本次真正变化的动态区域，避免 120fps 动画期间无条件整板重绘。
            if (sliderChanged)
                Invalidate(renderer.SliderBounds);
            if (mainChanged)
                Invalidate(renderer.MainButtonBounds);
            if (windowKeysChanged)
                Invalidate(renderer.WindowControlsBounds);
        }

        private void OnBreathTick(object sender, EventArgs e)
        {
            if (state != AluPanelState.Locked || !Visible)
            {
                breathTimer.Stop();
                return;
            }

            breathPhase += 40f / 2400f;
            if (breathPhase >= 1f)
                breathPhase -= 1f;

            renderer.LedBreath = (float)(0.5 - 0.5 * Math.Cos(breathPhase * Math.PI * 2.0));
            Invalidate(renderer.StatusBounds);
        }

        private void UpdateBreathTimer()
        {
            if (state == AluPanelState.Locked && Visible)
                breathTimer.Start();
            else
                breathTimer.Stop();
        }

        protected override void OnVisibleChanged(EventArgs e)
        {
            base.OnVisibleChanged(e);

            if (!Visible)
            {
                // 隐藏入托盘：把所有活动补间收敛到终值并立刻停表（归还 timeEndPeriod(1)），
                // 再释放大块静态位图；再次显示时在首帧按需重建。
                breathTimer.Stop();
                animator.SnapToTargets();
                renderer.LedBreath = 0f;
                renderer.ReleaseStaticCache();
            }
            else
            {
                UpdateBreathTimer();
                Invalidate();
            }
        }

        private void UpdateCursor(AluHitTarget target)
        {
            switch (target)
            {
                case AluHitTarget.TitleBar:
                    Cursor = Cursors.SizeAll;
                    break;
                case AluHitTarget.SliderBay:
                    Cursor = Cursors.SizeWE;
                    break;
                case AluHitTarget.Minimize:
                case AluHitTarget.CloseToTray:
                case AluHitTarget.ToggleModule:
                case AluHitTarget.MainButton:
                    Cursor = Cursors.Hand;
                    break;
                default:
                    Cursor = Cursors.Default;
                    break;
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                breathTimer.Stop();
                breathTimer.Tick -= OnBreathTick;
                breathTimer.Dispose();
                animator.Frame -= OnAnimatorFrame;
                animator.Dispose();
                renderer.Dispose();
            }
            base.Dispose(disposing);
        }

        private void Raise(EventHandler handler)
        {
            if (handler != null)
                handler(this, EventArgs.Empty);
        }
    }
}
