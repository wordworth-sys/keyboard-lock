using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace KeyboardLock.Alu
{
    /// <summary>动画缓动类型。EaseOutBack 带轻微过冲，用于胶囊滑出。</summary>
    internal enum AluEase
    {
        Linear,
        EaseOutCubic,
        EaseInOutCubic,
        EaseOutBack
    }

    /// <summary>
    /// 单个通道的补间。只记录起点/终点/起始时刻，任意时刻都可按时间戳求值；
    /// 没有帧依赖，掉帧时仍然按真实时间收敛，不会出现"慢动作"。
    /// </summary>
    internal struct AluTween
    {
        public float From;
        public float To;
        public float Value;
        public int StartMs;
        public int DurationMs;
        public bool Active;
        public AluEase Ease;

        public float Evaluate(int now)
        {
            if (!Active)
                return Value;

            int elapsed = unchecked(now - StartMs);
            if (elapsed <= 0)
                return From;
            if (elapsed >= DurationMs)
                return To;

            float t = (float)elapsed / DurationMs;
            return From + (To - From) * AluAnimator.EaseCurve(Ease, t);
        }
    }

    /// <summary>
    /// 120fps 时间戳动画引擎：八个固定通道（主滑块 / 悬停 / 按压 / 窗口键 / OSD 滑出 / OSD 透明 / LED 呼吸）。
    ///
    /// 静止时计时器完全停止并归还 1ms 系统时钟精度（timeEndPeriod），待机 0% CPU；
    /// 只有存在活动补间时才启动 8ms 定时器并 timeBeginPeriod(1)。
    /// 尊重系统"在控件和元素内播放动画"辅助功能设置：关闭时直接跳到终值。
    /// </summary>
    internal sealed class AluAnimator : IDisposable
    {
        public const int ChannelSlider = 0;
        public const int ChannelHoverMain = 1;
        public const int ChannelPressMain = 2;
        public const int ChannelHoverMinimize = 3;
        public const int ChannelHoverClose = 4;
        public const int ChannelOsdSlide = 5;
        public const int ChannelOsdAlpha = 6;
        public const int ChannelLedBreath = 7;
        private const int ChannelCount = 8;

        private const int FrameIntervalMs = 8; // 120fps 预算 8.33ms

        [DllImport("winmm.dll")]
        private static extern uint timeBeginPeriod(uint uPeriod);

        [DllImport("winmm.dll")]
        private static extern uint timeEndPeriod(uint uPeriod);

        [DllImport("user32.dll")]
        private static extern bool SystemParametersInfo(uint uiAction, uint uiParam, ref int pvParam, uint fWinIni);

        private const uint SPI_GETCLIENTAREAANIMATION = 0x1042;

        private readonly AluTween[] tweens = new AluTween[ChannelCount];
        private readonly Timer timer;
        private readonly Stopwatch clock = Stopwatch.StartNew();
        private bool running;
        private bool disposed;

        /// <summary>每帧回调（在 UI 线程上）。订阅方只做重绘，不做耗时操作。</summary>
        public event Action Frame;

        public AluAnimator()
        {
            timer = new Timer();
            timer.Interval = FrameIntervalMs;
            timer.Tick += OnTimerTick;
        }

        /// <summary>当前是否有仍在收敛的补间。</summary>
        public bool IsAnimating
        {
            get
            {
                for (int i = 0; i < ChannelCount; i++)
                {
                    if (tweens[i].Active && !tweens[i].IsFinished(Now))
                        return true;
                }
                return false;
            }
        }

        private int Now
        {
            get { return unchecked((int)clock.ElapsedMilliseconds); }
        }

        public float GetValue(int channel)
        {
            if (channel < 0 || channel >= ChannelCount)
                return 0f;
            return tweens[channel].Value;
        }

        /// <summary>立即设定通道值（不播放动画）。</summary>
        public void SetImmediate(int channel, float value)
        {
            if (channel < 0 || channel >= ChannelCount)
                return;

            tweens[channel].Value = value;
            tweens[channel].From = value;
            tweens[channel].To = value;
            tweens[channel].Active = false;

            if (!IsAnimating)
                StopClock();
        }

        /// <summary>供测试/隐藏收尾使用：当前 8ms 定时器是否仍在运行。</summary>
        internal bool IsClockRunning
        {
            get { return running; }
        }

        /// <summary>把所有活动通道立即收敛到终值并停表（归还 timeEndPeriod(1)）。窗口隐藏入托盘时调用。</summary>
        public void SnapToTargets()
        {
            if (disposed)
                return;

            for (int i = 0; i < ChannelCount; i++)
            {
                AluTween tween = tweens[i];
                if (!tween.Active)
                    continue;
                tween.Value = tween.To;
                tween.Active = false;
                tweens[i] = tween;
            }

            RaiseFrame();
            StopClock();
        }

        /// <summary>从当前值平滑过渡到目标值。durationMs &lt;= 0 或系统关闭动画时立即到位。</summary>
        public void AnimateTo(int channel, float target, int durationMs, AluEase ease)
        {
            AnimateToAt(channel, target, AnimationsEnabled() ? durationMs : 0, ease, Now);
        }

        /// <summary>可注入时钟的补间入口（单元测试用）。</summary>
        internal void AnimateToAt(int channel, float target, int durationMs, AluEase ease, int now)
        {
            if (channel < 0 || channel >= ChannelCount)
                return;

            if (durationMs <= 0)
            {
                SetImmediate(channel, target);
                RaiseFrame();
                return;
            }

            AluTween tween = tweens[channel];
            float from = tween.Active ? tween.Evaluate(now) : tween.Value;

            if (Math.Abs(from - target) < 0.0001f)
            {
                bool changed = tween.Active || tween.Value != target;
                SetImmediate(channel, target);
                if (changed)
                    RaiseFrame();
                return;
            }

            tween.From = from;
            tween.To = target;
            tween.Value = from;
            tween.StartMs = now;
            tween.DurationMs = durationMs;
            tween.Ease = ease;
            tween.Active = true;
            tweens[channel] = tween;

            EnsureClock();
        }

        /// <summary>按给定时刻推进所有通道并触发一帧；定时器与测试共用。</summary>
        internal void TickAt(int now)
        {
            bool anyActive = false;
            for (int i = 0; i < ChannelCount; i++)
            {
                AluTween tween = tweens[i];
                if (!tween.Active)
                    continue;

                if (tween.IsFinished(now))
                {
                    tween.Value = tween.To;
                    tween.Active = false;
                }
                else
                {
                    tween.Value = tween.Evaluate(now);
                    anyActive = true;
                }
                tweens[i] = tween;
            }

            RaiseFrame();

            if (!anyActive)
                StopClock();
        }

        private void OnTimerTick(object sender, EventArgs e)
        {
            TickAt(Now);
        }

        private void EnsureClock()
        {
            if (running || disposed)
                return;

            running = true;
            try
            {
                timeBeginPeriod(1);
            }
            catch (Exception)
            {
            }
            timer.Start();
        }

        private void StopClock()
        {
            if (!running)
                return;

            running = false;
            timer.Stop();
            try
            {
                timeEndPeriod(1);
            }
            catch (Exception)
            {
            }
        }

        private void RaiseFrame()
        {
            Action handler = Frame;
            if (handler == null)
                return;
            try
            {
                handler();
            }
            catch (Exception)
            {
            }
        }

        /// <summary>读取系统"在控件和元素内播放动画"辅助功能设置；读取失败时按开启处理。</summary>
        private static bool AnimationsEnabled()
        {
            try
            {
                int enabled = 1;
                if (SystemParametersInfo(SPI_GETCLIENTAREAANIMATION, 0, ref enabled, 0))
                    return enabled != 0;
            }
            catch (Exception)
            {
            }
            return true;
        }

        /// <summary>缓动曲线：全部满足 f(0)=0、f(1)=1。</summary>
        internal static float EaseCurve(AluEase ease, float t)
        {
            if (t <= 0f)
                return 0f;
            if (t >= 1f)
                return 1f;

            if (ease == AluEase.EaseOutCubic)
            {
                float inv = 1f - t;
                return 1f - inv * inv * inv;
            }

            if (ease == AluEase.EaseInOutCubic)
            {
                if (t < 0.5f)
                    return 4f * t * t * t;
                float f = -2f * t + 2f;
                return 1f - (f * f * f) / 2f;
            }

            if (ease == AluEase.EaseOutBack)
            {
                const float C1 = 1.70158f;
                const float C3 = C1 + 1f;
                float x = t - 1f;
                return 1f + C3 * x * x * x + C1 * x * x;
            }

            return t;
        }

        public void Dispose()
        {
            if (disposed)
                return;
            disposed = true;

            StopClock();
            timer.Tick -= OnTimerTick;
            timer.Dispose();
            Frame = null;
        }
    }

    /// <summary>AluTween 的只读判定扩展（结构体本身不持有计时器）。</summary>
    internal static class AluTweenExtensions
    {
        public static bool IsFinished(this AluTween tween, int now)
        {
            return !tween.Active || unchecked(now - tween.StartMs) >= tween.DurationMs;
        }
    }
}
