using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

using KeyboardLock.Alu;

/// <summary>
/// 屏幕顶部悬浮胶囊：分层窗口 + 逐像素 Alpha，永不抢焦点（WS_EX_NOACTIVATE + MA_NOACTIVATE）。
///
/// 两种模式：
///   · AutoHide：加锁/解锁/切换范围时从当前鼠标所在屏幕顶部滑出，2.2s 后收回；
///     锁定时鼠标移到屏幕顶部居中热区可再次唤出，悬停时暂停倒计时。
///   · PinnedWhileLocked：锁定期间常驻迷你胶囊，宝石红 LED 以 2.4s 周期低频呼吸。
///
/// 所有动画由 <see cref="AluAnimator"/> 驱动；静止时定时器全部停止。
/// </summary>
internal sealed class AluOsdForm : Form
{
    private const int WM_MOUSEACTIVATE = 0x0021;
    private const int MA_NOACTIVATE = 3;
    private const int SW_HIDE = 0;
    private const int SW_SHOWNOACTIVATE = 4;
    private const uint MONITOR_DEFAULTTONEAREST = 2;
    private const int MDT_EFFECTIVE_DPI = 0;

    private const float SlideDistance = 28f;
    private const int AutoHideMs = 2200;
    private const int UnlockedFeedbackMs = 1600;

    [DllImport("user32.dll")]
    private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromPoint(POINT pt, uint dwFlags);

    [DllImport("shcore.dll")]
    private static extern int GetDpiForMonitor(IntPtr hmonitor, int dpiType, out uint dpiX, out uint dpiY);

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT
    {
        public int X;
        public int Y;
    }

    private readonly AluAnimator animator = new AluAnimator();
    private readonly AluLayeredSurface surface = new AluLayeredSurface();
    private readonly AluOsdModel model = new AluOsdModel();
    private readonly Timer autoHideTimer = new Timer();
    private readonly Timer hotZoneTimer = new Timer();
    private readonly Timer breathTimer = new Timer();

    private AluOsdFonts fonts;
    private float scale = 1f;
    private bool mini;
    private bool visible;
    private bool hovering;
    private bool hideWhenSettled;
    private int bitmapX;
    private int bitmapY;
    private float breathPhase;
    private bool resourcesReleased;

    /// <summary>点击胶囊上的解锁/重新锁定按钮。</summary>
    public event EventHandler ToggleRequested;

    public AluOsdForm()
    {
        AutoScaleMode = AutoScaleMode.None;
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        TopMost = true;
        BackColor = Color.Black;
        Size = new Size(1, 1);

        autoHideTimer.Interval = AutoHideMs;
        autoHideTimer.Tick += OnAutoHideTick;

        hotZoneTimer.Interval = 150;
        hotZoneTimer.Tick += OnHotZoneTick;

        breathTimer.Interval = 50; // 20fps 低频呼吸，足够顺滑且几乎不耗 CPU
        breathTimer.Tick += OnBreathTick;

        animator.Frame += OnAnimatorFrame;
    }

    protected override bool ShowWithoutActivation
    {
        get { return true; }
    }

    protected override CreateParams CreateParams
    {
        get
        {
            CreateParams cp = base.CreateParams;
            // WS_EX_TOPMOST | WS_EX_TOOLWINDOW | WS_EX_LAYERED | WS_EX_NOACTIVATE
            cp.ExStyle |= 0x00000008 | 0x00000080 | 0x00080000 | 0x08000000;
            cp.Style |= unchecked((int)0x80000000); // WS_POPUP
            return cp;
        }
    }

    /// <summary>
    /// 根据当前锁定状态刷新胶囊：锁定+常驻模式显示迷你胶囊；其余情况显示 2.2s 展开提示。
    /// 必须在 UI 线程调用。
    /// </summary>
    public void RefreshStatus(bool locked, bool available, string scopeLabel)
    {
        model.Locked = locked;
        model.HookAvailable = available;
        model.ScopeLabel = string.IsNullOrEmpty(scopeLabel) ? "全部键盘" : scopeLabel;

        bool pinned = AppSettings.OsdMode == LockPolicy.OsdMode.PinnedWhileLocked;
        if (pinned && locked && available)
        {
            ShowPersistentMini();
            return;
        }

        if (pinned && !locked)
        {
            ShowTransient(UnlockedFeedbackMs);
            return;
        }

        ShowTransient(AutoHideMs);
    }

    /// <summary>关闭并释放 OSD 资源。</summary>
    public void Shutdown()
    {
        autoHideTimer.Stop();
        hotZoneTimer.Stop();
        breathTimer.Stop();
        if (IsHandleCreated)
            ShowWindow(Handle, SW_HIDE);
        visible = false;
        Dispose();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
            ReleaseResources();
        base.Dispose(disposing);
    }

    private void ReleaseResources()
    {
        if (resourcesReleased)
            return;
        resourcesReleased = true;

        autoHideTimer.Stop();
        autoHideTimer.Dispose();
        hotZoneTimer.Stop();
        hotZoneTimer.Dispose();
        breathTimer.Stop();
        breathTimer.Dispose();

        animator.Frame -= OnAnimatorFrame;
        animator.Dispose();
        surface.Dispose();

        if (fonts != null)
        {
            fonts.Dispose();
            fonts = null;
        }
    }

    private void ShowPersistentMini()
    {
        autoHideTimer.Stop();
        hotZoneTimer.Stop();
        hideWhenSettled = false;
        SetMode(true);
        EnsureVisible();
        AnimateShow();
        breathPhase = 0f;
        model.LedBreath = 0.5f;
        breathTimer.Start();
        ComposeAndUpdate();
    }

    private void ShowTransient(int durationMs)
    {
        breathTimer.Stop();
        model.LedBreath = 0f;
        hotZoneTimer.Stop();
        hideWhenSettled = false;
        SetMode(false);
        EnsureVisible();
        AnimateShow();

        autoHideTimer.Stop();
        autoHideTimer.Interval = durationMs;
        if (!hovering)
            autoHideTimer.Start();

        // 已可见时连续触发（跨副屏、快速锁/解）也必须立刻按新位置/文案重绘。
        ComposeAndUpdate();
    }

    private void SetMode(bool miniMode)
    {
        // 即使模式未变也要重新计算当前位置：光标可能已移动到另一块不同 DPI 的屏幕。
        mini = miniMode;
        UpdatePlacement();
    }

    private void EnsureVisible()
    {
        if (visible)
            return;

        IntPtr handle = Handle;
        if (handle == IntPtr.Zero)
            return;

        UpdatePlacement();
        animator.SetImmediate(AluAnimator.ChannelOsdSlide, 0f);
        animator.SetImmediate(AluAnimator.ChannelOsdAlpha, 0f);
        ShowWindow(handle, SW_SHOWNOACTIVATE);
        visible = true;
    }

    private void AnimateShow()
    {
        animator.AnimateTo(AluAnimator.ChannelOsdSlide, 1f, 180, AluEase.EaseOutBack);
        animator.AnimateTo(AluAnimator.ChannelOsdAlpha, 1f, 180, AluEase.EaseOutCubic);
    }

    private void BeginHide()
    {
        if (!visible || hideWhenSettled)
            return;

        hideWhenSettled = true;
        animator.AnimateTo(AluAnimator.ChannelOsdSlide, 0f, 200, AluEase.EaseOutCubic);
        animator.AnimateTo(AluAnimator.ChannelOsdAlpha, 0f, 200, AluEase.EaseOutCubic);
    }

    private void HideWindow()
    {
        hideWhenSettled = false;
        visible = false;
        model.HoverButton = false;
        breathTimer.Stop();
        if (IsHandleCreated)
            ShowWindow(Handle, SW_HIDE);

        if (model.Locked && AppSettings.OsdMode == LockPolicy.OsdMode.AutoHide)
            hotZoneTimer.Start();
    }

    private void OnAnimatorFrame()
    {
        if (!visible)
            return;

        if (hideWhenSettled && !animator.IsAnimating)
        {
            HideWindow();
            return;
        }

        ComposeAndUpdate();
    }

    private void ComposeAndUpdate()
    {
        if (!visible || !IsHandleCreated)
            return;

        Size size = AluOsdPainter.BitmapSize(mini, scale);
        if (!surface.EnsureSize(size.Width, size.Height))
            return;

        if (fonts == null)
            return;

        Graphics graphics = surface.Graphics;
        if (graphics == null)
            return;

        surface.Clear();
        AluOsdPainter.Draw(graphics, mini, model, scale, fonts);

        float slide = animator.GetValue(AluAnimator.ChannelOsdSlide);
        if (slide < 0f)
            slide = 0f;
        if (slide > 1.12f)
            slide = 1.12f;

        float alphaValue = animator.GetValue(AluAnimator.ChannelOsdAlpha);
        if (alphaValue < 0f)
            alphaValue = 0f;
        if (alphaValue > 1f)
            alphaValue = 1f;

        int offsetY = (int)Math.Round((slide - 1f) * SlideDistance * scale);
        byte constantAlpha = (byte)Math.Round(alphaValue * 255f);

        surface.Update(Handle, bitmapX, bitmapY + offsetY, constantAlpha);
    }

    private bool UpdatePlacement()
    {
        Screen screen = Screen.FromPoint(Cursor.Position);
        Rectangle work = screen.WorkingArea;

        float monitorScale = GetMonitorScale();
        if (Math.Abs(monitorScale - scale) > 0.01f)
        {
            scale = monitorScale;
            if (fonts != null)
            {
                fonts.Dispose();
                fonts = null;
            }
        }

        if (fonts == null)
            fonts = new AluOsdFonts(scale);

        Size size = AluOsdPainter.BitmapSize(mini, scale);
        Point origin = AluOsdPainter.WindowOrigin(work, size, scale, 0);
        bitmapX = origin.X;
        bitmapY = origin.Y;

        return surface.EnsureSize(size.Width, size.Height);
    }

    private float GetMonitorScale()
    {
        try
        {
            POINT point;
            point.X = Cursor.Position.X;
            point.Y = Cursor.Position.Y;
            IntPtr monitor = MonitorFromPoint(point, MONITOR_DEFAULTTONEAREST);
            if (monitor != IntPtr.Zero)
            {
                uint dpiX;
                uint dpiY;
                if (GetDpiForMonitor(monitor, MDT_EFFECTIVE_DPI, out dpiX, out dpiY) == 0 && dpiX > 0)
                    return dpiX / 96f;
            }
        }
        catch (Exception)
        {
        }

        try
        {
            if (IsHandleCreated && DeviceDpi > 0)
                return DeviceDpi / 96f;
        }
        catch (Exception)
        {
        }

        return 1f;
    }

    private void OnAutoHideTick(object sender, EventArgs e)
    {
        autoHideTimer.Stop();
        if (hovering || mini)
            return;
        BeginHide();
    }

    private void OnHotZoneTick(object sender, EventArgs e)
    {
        if (visible || !model.Locked || AppSettings.OsdMode != LockPolicy.OsdMode.AutoHide)
        {
            hotZoneTimer.Stop();
            return;
        }

        Point cursor = Cursor.Position;
        Screen screen = Screen.FromPoint(cursor);
        Rectangle work = screen.WorkingArea;
        int hotHeight = (int)Math.Round(4f * scale) + 1;
        int halfWidth = (int)Math.Round(AluOsdPainter.ExpandedWidth / 2f * scale);
        int center = work.Left + work.Width / 2;

        if (cursor.Y >= work.Top - 2 && cursor.Y <= work.Top + hotHeight
            && Math.Abs(cursor.X - center) <= halfWidth)
        {
            ShowTransient(AutoHideMs);
        }
    }

    private void OnBreathTick(object sender, EventArgs e)
    {
        if (!visible || !mini)
            return;

        breathPhase += 50f / 2400f;
        if (breathPhase >= 1f)
            breathPhase -= 1f;
        model.LedBreath = (float)(0.5 - 0.5 * Math.Cos(breathPhase * Math.PI * 2.0));
        ComposeAndUpdate();
    }

    protected override void OnMouseEnter(EventArgs e)
    {
        base.OnMouseEnter(e);
        hovering = true;
        autoHideTimer.Stop();
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        hovering = false;
        if (model.HoverButton)
        {
            model.HoverButton = false;
            ComposeAndUpdate();
        }

        if (visible && !mini)
        {
            autoHideTimer.Interval = AutoHideMs;
            autoHideTimer.Start();
        }
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);

        RectangleF button = AluOsdPainter.ButtonBounds(mini, scale);
        bool hover = button.Contains(e.X, e.Y);
        if (hover != model.HoverButton)
        {
            model.HoverButton = hover;
            ComposeAndUpdate();
        }
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);

        if (e.Button != MouseButtons.Left)
            return;

        RectangleF button = AluOsdPainter.ButtonBounds(mini, scale);
        if (!button.Contains(e.X, e.Y))
            return;

        EventHandler handler = ToggleRequested;
        if (handler != null)
            handler(this, EventArgs.Empty);
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == WM_MOUSEACTIVATE)
        {
            m.Result = (IntPtr)MA_NOACTIVATE;
            return;
        }

        base.WndProc(ref m);
    }
}
