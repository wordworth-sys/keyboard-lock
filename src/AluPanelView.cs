using System;
using System.Drawing;
using System.Windows.Forms;

namespace KeyboardLock.Alu
{
    /// <summary>
    /// 方案 B 交互层：中央电源圆盘点击锁/解，三段药丸直选锁定范围，标题栏拖动，
    /// 右上角双键最小化 / 收进托盘。
    /// </summary>
    internal sealed class AluPanelView : Control
    {
        private readonly AluPanelRenderer renderer = new AluPanelRenderer();
        private readonly AluAnimator animator = new AluAnimator();
        private readonly Timer breathTimer = new Timer();

        private AluHitTarget pressedTarget = AluHitTarget.None;
        private AluHitTarget hoverTarget = AluHitTarget.None;
        private AluPanelState state = AluPanelState.Unlocked;
        private float breathPhase;
        private bool perDeviceSupported = true;

        public event EventHandler ToggleRequested;
        public event EventHandler MinimizeRequested;
        public event EventHandler CloseToTrayRequested;
        public event EventHandler DragRequested;

        /// <summary>免驱动模式下点击「内置 / 外接」：请求主窗体给出驱动安装引导。</summary>
        public event EventHandler PerDeviceGuideRequested;

        /// <summary>三段药丸直选：请求切换为对应显式 LockMode。</summary>
        public event Action<LockPolicy.LockMode> ScopeRequested;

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
            renderer.LockProgress = 0f;
            renderer.HoverScopeSegment = -1;

            animator.Frame += OnAnimatorFrame;

            breathTimer.Interval = 40; // 25fps 低频呼吸；隐藏立即停表
            breathTimer.Tick += OnBreathTick;
        }

        public AluPanelState State
        {
            get { return state; }
            set
            {
                if (state == value)
                    return;

                state = value;
                renderer.State = value;

                float target = value == AluPanelState.Locked ? 1f : 0f;
                if (Visible)
                {
                    animator.AnimateTo(AluAnimator.ChannelSlider, target, 180, AluEase.EaseOutCubic);
                    UpdateBreathTimer();
                }
                else
                {
                    animator.SetImmediate(AluAnimator.ChannelSlider, target);
                    renderer.LockProgress = target;
                    renderer.LedBreath = 0f;
                    breathTimer.Stop();
                }

                Invalidate(renderer.DialBounds);
                Invalidate(renderer.ScopeBounds);
            }
        }

        /// <summary>当前实际生效的锁定范围；由主窗体在拓扑/模式变化后推送。</summary>
        public LockPolicy.LockScope Scope
        {
            get { return renderer.Scope; }
            set
            {
                if (renderer.Scope == value)
                    return;
                renderer.Scope = value;
                Invalidate(renderer.ScopeBounds);
            }
        }

        /// <summary>
        /// 当前后端是否支持按物理设备分流。false 时「内置 / 外接」显示为不可直选的磨砂灰态，
        /// 点击只弹出驱动引导，绝不改变实际锁定范围。
        /// </summary>
        public bool PerDeviceSupported
        {
            get { return perDeviceSupported; }
            set
            {
                if (perDeviceSupported == value)
                    return;
                perDeviceSupported = value;
                renderer.PerDeviceSupported = value;
                Invalidate(renderer.ScopeBounds);
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            renderer.Draw(e.Graphics, ClientSize, e.ClipRectangle);
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);

            AluHitTarget target = renderer.HitTest(e.Location);
            SetHover(target);

            int segment = -1;
            if (target == AluHitTarget.ScopeBuiltIn)
                segment = 0;
            else if (target == AluHitTarget.ScopeAll)
                segment = 1;
            else if (target == AluHitTarget.ScopeExternal)
                segment = 2;

            if (segment != renderer.HoverScopeSegment)
            {
                renderer.HoverScopeSegment = segment;
                Invalidate(renderer.ScopeBounds);
            }
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            SetHover(AluHitTarget.None);
            if (renderer.HoverScopeSegment != -1)
            {
                renderer.HoverScopeSegment = -1;
                Invalidate(renderer.ScopeBounds);
            }
        }

        private void SetHover(AluHitTarget target)
        {
            if (target == hoverTarget)
                return;

            hoverTarget = target;
            animator.AnimateTo(AluAnimator.ChannelHoverMain,
                target == AluHitTarget.Dial ? 1f : 0f, 100, AluEase.EaseOutCubic);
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
                Raise(DragRequested);
                return;
            }

            if (!renderer.IsInteractive(target))
                return;

            pressedTarget = target;
            Capture = true;

            if (target == AluHitTarget.Dial)
                animator.AnimateTo(AluAnimator.ChannelPressMain, 1f, 70, AluEase.EaseOutCubic);
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);

            if (e.Button != MouseButtons.Left)
                return;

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
                case AluHitTarget.Dial:
                    Raise(ToggleRequested);
                    break;
                case AluHitTarget.ScopeBuiltIn:
                    RaiseScopeOrGuide(LockPolicy.LockMode.BuiltInOnly);
                    break;
                case AluHitTarget.ScopeAll:
                    RaiseScope(LockPolicy.LockMode.AllKeyboards);
                    break;
                case AluHitTarget.ScopeExternal:
                    RaiseScopeOrGuide(LockPolicy.LockMode.ExternalOnly);
                    break;
            }
        }

        protected override void OnMouseCaptureChanged(EventArgs e)
        {
            base.OnMouseCaptureChanged(e);
            if (!Capture)
                ClearPressedState();
        }

        private void ClearPressedState()
        {
            pressedTarget = AluHitTarget.None;
            if (animator.GetValue(AluAnimator.ChannelPressMain) > 0f)
                animator.AnimateTo(AluAnimator.ChannelPressMain, 0f, 70, AluEase.EaseOutCubic);
        }

        private void OnAnimatorFrame()
        {
            float lockProgress = animator.GetValue(AluAnimator.ChannelSlider);
            float dialHover = animator.GetValue(AluAnimator.ChannelHoverMain);
            float dialPress = animator.GetValue(AluAnimator.ChannelPressMain);
            float hoverMinimize = animator.GetValue(AluAnimator.ChannelHoverMinimize);
            float hoverClose = animator.GetValue(AluAnimator.ChannelHoverClose);

            bool dialChanged = lockProgress != renderer.LockProgress
                || dialHover != renderer.DialHover
                || dialPress != renderer.DialPress;
            bool windowsChanged = hoverMinimize != renderer.HoverMinimize
                || hoverClose != renderer.HoverClose;

            renderer.LockProgress = lockProgress;
            renderer.DialHover = dialHover;
            renderer.DialPress = dialPress;
            renderer.HoverMinimize = hoverMinimize;
            renderer.HoverClose = hoverClose;

            if (dialChanged)
                Invalidate(renderer.DialBounds);
            if (windowsChanged)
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
            Invalidate(renderer.DialBounds);
            Invalidate(renderer.ScopeBounds);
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
                case AluHitTarget.Dial:
                case AluHitTarget.Minimize:
                case AluHitTarget.CloseToTray:
                case AluHitTarget.ScopeBuiltIn:
                case AluHitTarget.ScopeAll:
                case AluHitTarget.ScopeExternal:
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

        private static AluHitTarget ToHitTarget(LockPolicy.LockMode mode)
        {
            if (mode == LockPolicy.LockMode.BuiltInOnly)
                return AluHitTarget.ScopeBuiltIn;
            if (mode == LockPolicy.LockMode.ExternalOnly)
                return AluHitTarget.ScopeExternal;
            return AluHitTarget.ScopeAll;
        }

        private void RaiseScope(LockPolicy.LockMode mode)
        {
            Action<LockPolicy.LockMode> handler = ScopeRequested;
            if (handler != null)
                handler(mode);
        }

        private void RaiseScopeOrGuide(LockPolicy.LockMode mode)
        {
            if (AluScopePolicy.ShouldRequestGuide(perDeviceSupported, ToHitTarget(mode)))
            {
                Raise(PerDeviceGuideRequested);
                return;
            }

            RaiseScope(mode);
        }
    }
}
