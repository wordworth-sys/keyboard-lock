using System;
using System.Drawing;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

using KeyboardLock.Alu;
using Microsoft.Win32;

public class KeyboardLockForm : Form
{
    private const int WM_NCLBUTTONDOWN = 0xA1;
    private const int HTCAPTION = 0x2;
    private const int WM_INPUT_DEVICE_CHANGE = 0x00FE;

    private const uint RIDEV_REMOVE = 0x00000001;
    private const uint RIDEV_DEVNOTIFY = 0x00002000;
    private const ushort HID_USAGE_PAGE_GENERIC = 0x01;
    private const ushort HID_USAGE_GENERIC_KEYBOARD = 0x06;

    private const uint SWP_NOSIZE = 0x0001;
    private const uint SWP_NOMOVE = 0x0002;
    private const uint SWP_NOACTIVATE = 0x0010;

    private static readonly IntPtr HWND_TOPMOST = new IntPtr(-1);
    private static readonly IntPtr HWND_NOTOPMOST = new IntPtr(-2);

    [StructLayout(LayoutKind.Sequential)]
    private struct RAWINPUTDEVICE
    {
        public ushort usUsagePage;
        public ushort usUsage;
        public uint dwFlags;
        public IntPtr hwndTarget;
    }

    [DllImport("user32.dll")]
    private static extern bool ReleaseCapture();

    [DllImport("user32.dll")]
    private static extern IntPtr SendMessage(IntPtr hWnd, int Msg, int wParam, int lParam);

    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int x, int y, int cx, int cy, uint flags);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool RegisterRawInputDevices(ref RAWINPUTDEVICE pRawInputDevices, uint uiNumDevices, uint cbSize);

    [DllImport("gdi32.dll")]
    private static extern IntPtr CreateRoundRectRgn(int nLeftRect, int nTopRect, int nRightRect, int nBottomRect, int nWidthEllipse, int nHeightEllipse);

    [DllImport("gdi32.dll")]
    private static extern bool DeleteObject(IntPtr hObject);

    [DllImport("user32.dll")]
    private static extern uint GetDpiForSystem();

    [DllImport("kernel32.dll")]
    private static extern IntPtr GetCurrentProcess();

    [DllImport("kernel32.dll")]
    private static extern bool SetProcessWorkingSetSize(IntPtr hProcess, IntPtr minSize, IntPtr maxSize);

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);

    private bool hookAvailable;
    private int hookError;
    private bool reallyExit;
    private readonly bool silentStart;

    private AluPanelView panelView;
    private AluOsdForm osd;
    private NotifyIcon tray;
    private ContextMenuStrip trayMenu;
    private ToolStripMenuItem mnuToggle;
    private ToolStripMenuItem mnuAutoStart;
    private ToolStripMenuItem mnuScopeAuto;
    private ToolStripMenuItem mnuScopeBuiltIn;
    private ToolStripMenuItem mnuScopeAll;
    private ToolStripMenuItem mnuScopeExternal;
    private ToolStripMenuItem mnuScopeStatus;
    private ToolStripMenuItem mnuOsdAutoHide;
    private ToolStripMenuItem mnuOsdPinned;
    private Font menuFont;
    private Font menuFontBold;
    private int deviceRefreshPending;
    private bool deviceNotifyRegistered;
    private System.Windows.Forms.Timer hookWatchTimer;
    private System.Windows.Forms.Timer trimTimer;
    private int retryCountdown;

    /// <param name="silent">
    /// true 表示开机自启：只驻留托盘、不显示窗口（仍会安装键盘钩子，快捷键照常可用）。
    /// </param>
    public KeyboardLockForm(bool silent)
    {
        silentStart = silent;
        AutoScaleMode = AutoScaleMode.None;
        Text = "键盘锁";
        FormBorderStyle = FormBorderStyle.None;
        MaximizeBox = false;
        MinimizeBox = true;
        StartPosition = FormStartPosition.CenterScreen;
        ShowInTaskbar = true;
        BackColor = Color.FromArgb(0xD3, 0xD9, 0xE2);

        float scale = GetSystemDpiScale();
        ApplyWindowScale(scale);

        // 图标和圆角区域只创建一次：窗口句柄重建时 WinForms 会沿用这两个属性，不会重复分配 GDI 对象。
        try
        {
            Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
        }
        catch
        {
        }

        KeyboardHook.HotkeyToggled += OnHotkeyToggled;
        KeyboardHook.ProbeFaulted += OnProbeFaulted;
        Shown += OnFormShown;

        // 配置必须在第一次装钩子前加载好：口令热更新到状态机，锁定模式稍后由设备拓扑解析。
        AppSettings.EnsureLoaded();
        KeyboardHook.SetPassphrase(AppSettings.Passphrase);

        // 锁屏 / 切换用户 / 睡眠期间，低层钩子收不到任何 KEYUP：回来后清掉残留的"按住"状态，
        // 睡眠唤醒后再顺手重装一次钩子，防止系统在此期间静默摘除了它。
        SystemEvents.SessionSwitch += OnSessionSwitch;
        SystemEvents.PowerModeChanged += OnPowerModeChanged;

        panelView = new AluPanelView();
        panelView.Dock = DockStyle.Fill;
        panelView.ToggleRequested += delegate { ToggleLock(); };
        panelView.ScopeRequested += delegate(LockPolicy.LockMode mode) { SetLockMode(mode); };
        panelView.PerDeviceGuideRequested += delegate { ShowPerDeviceGuide(); };
        panelView.MinimizeRequested += delegate { WindowState = FormWindowState.Minimized; };
        panelView.CloseToTrayRequested += delegate { HideToTray(); };
        panelView.DragRequested += delegate { StartWindowDrag(); };
        Controls.Add(panelView);

        // 钩子线程存活看护：线程异常退出时 IsRunning 会变 false，这里负责清锁并退避重装。
        hookWatchTimer = new System.Windows.Forms.Timer();
        hookWatchTimer.Interval = 2000;
        hookWatchTimer.Tick += OnHookWatchTick;
        hookWatchTimer.Start();

        // 藏入托盘 500ms 后温和交还闲置物理内存页；面板静态缓存已由 AluPanelView 释放。
        trimTimer = new System.Windows.Forms.Timer();
        trimTimer.Interval = 500;
        trimTimer.Tick += OnTrimTick;
    }

    private void HideToTray()
    {
        Hide();
        if (trimTimer != null)
        {
            trimTimer.Stop();
            trimTimer.Start();
        }
    }

    private void OnTrimTick(object sender, EventArgs e)
    {
        trimTimer.Stop();
        try
        {
            SetProcessWorkingSetSize(GetCurrentProcess(), new IntPtr(-1), new IntPtr(-1));
        }
        catch (Exception)
        {
        }
    }

    /// <summary>用系统原生移动循环拖动窗口（按住 ESC 可取消）。</summary>
    private void StartWindowDrag()
    {
        ReleaseCapture();
        SendMessage(Handle, WM_NCLBUTTONDOWN, HTCAPTION, 0);
    }

    /// <summary>按当前显示器 DPI 重设客户区尺寸与圆角区域；面板渲染器会自动跟随新尺寸等比重建。</summary>
    private void ApplyWindowScale(float scale)
    {
        if (scale <= 0f)
            scale = 1f;

        int width = (int)Math.Round(288 * scale);
        int height = (int)Math.Round(308 * scale);
        ClientSize = new Size(width, height);

        int radius = (int)Math.Round(16 * scale);
        IntPtr hrgn = CreateRoundRectRgn(0, 0, width + 1, height + 1, radius * 2, radius * 2);
        if (hrgn == IntPtr.Zero)
            return;

        Region newRegion = Region.FromHrgn(hrgn);
        DeleteObject(hrgn);

        Region oldRegion = Region;
        Region = newRegion;
        if (oldRegion != null)
            oldRegion.Dispose();
    }

    protected override void OnDpiChanged(DpiChangedEventArgs e)
    {
        base.OnDpiChanged(e);
        ApplyWindowScale(e.DeviceDpiNew / 96f);
        if (panelView != null)
            panelView.Invalidate();
    }

    private static float GetSystemDpiScale()
    {
        try
        {
            uint dpi = GetDpiForSystem();
            if (dpi > 0)
                return dpi / 96f;
        }
        catch
        {
        }

        try
        {
            using (Graphics g = Graphics.FromHwnd(IntPtr.Zero))
            {
                if (g.DpiX > 0f)
                    return g.DpiX / 96f;
            }
        }
        catch
        {
        }
        return 1f;
    }

    private void CreateTray()
    {
        menuFont = new Font("Microsoft YaHei UI", 9F);
        menuFontBold = new Font(menuFont, FontStyle.Bold);

        trayMenu = new ContextMenuStrip();
        trayMenu.Font = menuFont;

        ToolStripMenuItem mnuShow = new ToolStripMenuItem("显示主界面");
        mnuShow.Font = menuFontBold;
        mnuShow.Click += delegate { ShowFromTray(); };

        mnuToggle = new ToolStripMenuItem("锁定键盘 (Ctrl+Alt+U)");
        mnuToggle.Enabled = hookAvailable;
        mnuToggle.Click += delegate { ToggleLock(); };

        ToolStripMenuItem mnuScope = new ToolStripMenuItem("锁定范围");
        mnuScopeAuto = CreateScopeItem("智能自动 (默认：有外接时仅锁内置)", LockPolicy.LockMode.Auto);
        mnuScopeBuiltIn = CreateScopeItem("仅锁内置键盘", LockPolicy.LockMode.BuiltInOnly);
        mnuScopeAll = CreateScopeItem("锁定全部键盘", LockPolicy.LockMode.AllKeyboards);
        mnuScopeExternal = CreateScopeItem("仅锁外接键盘", LockPolicy.LockMode.ExternalOnly);
        mnuScopeStatus = new ToolStripMenuItem(string.Empty);
        mnuScopeStatus.Enabled = false;

        mnuScope.DropDownItems.Add(mnuScopeAuto);
        mnuScope.DropDownItems.Add(mnuScopeBuiltIn);
        mnuScope.DropDownItems.Add(mnuScopeAll);
        mnuScope.DropDownItems.Add(mnuScopeExternal);
        mnuScope.DropDownItems.Add(new ToolStripSeparator());
        mnuScope.DropDownItems.Add(mnuScopeStatus);

        ToolStripMenuItem mnuOsd = new ToolStripMenuItem("顶部悬浮胶囊");
        mnuOsdAutoHide = CreateOsdItem("自动收起 (2.2 秒)", LockPolicy.OsdMode.AutoHide);
        mnuOsdPinned = CreateOsdItem("锁定时常驻顶部", LockPolicy.OsdMode.PinnedWhileLocked);
        mnuOsd.DropDownItems.Add(mnuOsdAutoHide);
        mnuOsd.DropDownItems.Add(mnuOsdPinned);

        ToolStripMenuItem mnuPassphrase = new ToolStripMenuItem("设置紧急盲打口令...");
        mnuPassphrase.Click += delegate { ShowPassphraseDialog(); };

        mnuAutoStart = new ToolStripMenuItem("开机静默启动");
        mnuAutoStart.Checked = AutoStart.IsEnabled;
        mnuAutoStart.Click += delegate { ToggleAutoStart(); };

        ToolStripMenuItem mnuExit = new ToolStripMenuItem("完全退出");
        mnuExit.Click += delegate { ExitApp(); };

        trayMenu.Items.Add(mnuShow);
        trayMenu.Items.Add(mnuToggle);
        trayMenu.Items.Add(new ToolStripSeparator());
        trayMenu.Items.Add(mnuScope);
        trayMenu.Items.Add(mnuOsd);
        trayMenu.Items.Add(mnuPassphrase);
        trayMenu.Items.Add(new ToolStripSeparator());
        trayMenu.Items.Add(mnuAutoStart);
        trayMenu.Items.Add(new ToolStripSeparator());
        trayMenu.Items.Add(mnuExit);

        // 每次打开菜单都顺手刷新一次设备状态：热插拔通知偶尔会被系统合并，菜单必须是实时的。
        trayMenu.Opening += delegate
        {
            RefreshTopology();
            ApplyScope();
            UpdateMenus();
        };

        UpdateMenus();

        tray = new NotifyIcon();
        tray.Icon = Icon;
        tray.Text = hookAvailable ? "键盘锁 · 未锁定" : "键盘锁 · 钩子不可用";
        tray.ContextMenuStrip = trayMenu;
        tray.Visible = true;
        // 只订阅左键单击：双击会先触发两次单击，再订阅 DoubleClick 只会让 ShowFromTray 多跑一遍。
        tray.MouseClick += delegate(object s, MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left)
                ShowFromTray();
        };
    }

    private ToolStripMenuItem CreateScopeItem(string text, LockPolicy.LockMode mode)
    {
        ToolStripMenuItem item = new ToolStripMenuItem(text);
        item.Click += delegate { RequestLockMode(mode); };
        return item;
    }

    /// <summary>只有内核分流可用时才允许直选单类键盘；免驱动时点击即给出安装引导。</summary>
    private void RequestLockMode(LockPolicy.LockMode mode)
    {
        if (!KeyboardHook.IsPerDeviceRoutingAvailable && mode != LockPolicy.LockMode.AllKeyboards)
        {
            ShowPerDeviceGuide();
            return;
        }

        SetLockMode(mode);
    }

    /// <summary>
    /// 明确告知当前是免驱动绿色模式：Windows 低级键盘钩子拿不到来源设备，只能锁全部。
    /// 不改变锁定状态、不覆盖用户保存的偏好，装好驱动重启后原偏好自动生效。
    /// </summary>
    private void ShowPerDeviceGuide()
    {
        DialogResult result = MessageBox.Show(
            this,
            "当前为免驱动绿色模式。Windows 低级键盘钩子本身不区分物理键盘来源，因此只能锁定全部键盘。\n\n" +
            "如果需要「只锁笔记本自带键盘」或「只锁外接键盘」，请安装开源的 Interception 键盘过滤驱动，" +
            "并把 64 位 interception.dll 放到 KeyboardLock.exe 同目录（或 %LocalAppData%\\KeyboardLock\\）。" +
            "安装驱动后需要重启电脑一次才能生效。\n\n" +
            "是否现在打开 Interception 官方下载页面？",
            "单键盘分流需要驱动",
            MessageBoxButtons.YesNo,
            MessageBoxIcon.Information);

        if (result != DialogResult.Yes)
            return;

        try
        {
            System.Diagnostics.Process.Start("https://github.com/oblitum/Interception/releases");
        }
        catch (Exception)
        {
            MessageBox.Show(
                this,
                "无法自动打开浏览器，请手动访问：\nhttps://github.com/oblitum/Interception/releases",
                "键盘锁",
                MessageBoxButtons.OK,
                MessageBoxIcon.Information);
        }
    }

    private ToolStripMenuItem CreateOsdItem(string text, LockPolicy.OsdMode mode)
    {
        ToolStripMenuItem item = new ToolStripMenuItem(text);
        item.Click += delegate { SetOsdMode(mode); };
        return item;
    }

    private void SetLockMode(LockPolicy.LockMode mode)
    {
        AppSettings.SetLockMode(mode);
        ApplyScope();
        UpdateMenus();
        UpdatePanelState();
        UpdateTrayText();
        RefreshOsd();
    }

    private void SetOsdMode(LockPolicy.OsdMode mode)
    {
        AppSettings.SetOsdMode(mode);
        UpdateMenus();
        RefreshOsd();
    }

    private void ShowPassphraseDialog()
    {
        using (PassphraseDialog dialog = new PassphraseDialog(AppSettings.Passphrase))
        {
            if (dialog.ShowDialog(this) != DialogResult.OK)
                return;

            bool saved = AppSettings.SetPassphrase(dialog.Passphrase);
            KeyboardHook.SetPassphrase(AppSettings.Passphrase);

            if (!saved)
            {
                MessageBox.Show(
                    this,
                    "口令已在本打开的程序中生效，但写入配置文件失败。\n重启后会恢复原口令，请检查程序目录或 LocalAppData 的写权限。",
                    "键盘锁",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Warning);
            }
        }
    }

    /// <summary>刷新托盘菜单的单选状态与设备状态行。</summary>
    private void UpdateMenus()
    {
        if (mnuScopeAuto == null)
            return;

        LockPolicy.LockMode mode = AppSettings.LockMode;
        bool perDevice = KeyboardHook.IsPerDeviceRoutingAvailable;
        const string driverHint = "（需安装 Interception 驱动）";

        mnuScopeAuto.Text = perDevice ? "智能自动 (默认：有外接时仅锁内置)" : "智能自动" + driverHint;
        mnuScopeBuiltIn.Text = perDevice ? "仅锁内置键盘" : "仅锁内置键盘" + driverHint;
        mnuScopeAll.Text = "锁定全部键盘";
        mnuScopeExternal.Text = perDevice ? "仅锁外接键盘" : "仅锁外接键盘" + driverHint;

        // 免驱动时实际范围恒为全部键盘：只勾「全部」，绝不显示与事实不符的单键盘勾选。
        mnuScopeAuto.Checked = perDevice && mode == LockPolicy.LockMode.Auto;
        mnuScopeBuiltIn.Checked = perDevice && mode == LockPolicy.LockMode.BuiltInOnly;
        mnuScopeAll.Checked = !perDevice || mode == LockPolicy.LockMode.AllKeyboards;
        mnuScopeExternal.Checked = perDevice && mode == LockPolicy.LockMode.ExternalOnly;

        LockPolicy.OsdMode osd = AppSettings.OsdMode;
        if (mnuOsdAutoHide != null)
            mnuOsdAutoHide.Checked = osd == LockPolicy.OsdMode.AutoHide;
        if (mnuOsdPinned != null)
            mnuOsdPinned.Checked = osd == LockPolicy.OsdMode.PinnedWhileLocked;

        if (mnuToggle != null)
            mnuToggle.Enabled = hookAvailable;

        if (mnuScopeStatus != null)
            mnuScopeStatus.Text = BuildDeviceStatus();
    }

    private string BuildDeviceStatus()
    {
        if (!hookAvailable)
            return "模式：键盘保护不可用";
        if (!KeyboardHook.IsPerDeviceRoutingAvailable)
            return "模式：免驱动单文件（仅支持全部键盘）";

        int physicalExternal = RawDeviceManager.ExternalCount - RawDeviceManager.VirtualCount;
        string text = "驱动分流就绪 · 内置 " + RawDeviceManager.BuiltInCount + " · 外接 " + physicalExternal;
        if (RawDeviceManager.VirtualCount > 0)
            text += " · 虚拟 " + RawDeviceManager.VirtualCount;
        return text + " → " + LockPolicy.ScopeLabel(KeyboardHook.CurrentScope);
    }

    private void UpdateTrayText()
    {
        if (tray == null)
            return;

        if (!hookAvailable)
            tray.Text = "键盘锁 · 钩子不可用";
        else if (!KeyboardHook.IsLocked)
            tray.Text = "键盘锁 · 未锁定";
        else
            tray.Text = "键盘锁 · 已锁定 · " + LockPolicy.ScopeLabel(KeyboardHook.CurrentScope);
    }

    protected override CreateParams CreateParams
    {
        get
        {
            CreateParams cp = base.CreateParams;
            cp.Parent = IntPtr.Zero;
            cp.ExStyle |= 0x00040000; // WS_EX_APPWINDOW
            // 无边框窗体默认没有这两个样式：补上后，界面里的「–」有系统最小化动画，
            // 点任务栏按钮也能正常最小化/还原；无标题栏时它们不会绘制任何系统按钮。
            cp.Style |= 0x00020000 | 0x00080000; // WS_MINIMIZEBOX | WS_SYSMENU
            return cp;
        }
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);

        try
        {
            int preference = 2; // DWMWCP_ROUND
            DwmSetWindowAttribute(Handle, 33, ref preference, sizeof(int));
        }
        catch
        {
        }

        RegisterDeviceNotifications();
        StartHook();
    }

    private void StartHook()
    {
        int error;
        hookAvailable = KeyboardHook.Start(out error);
        hookError = error;

        // 钩子装好后再枚举设备：热插拔监听已就绪，不会漏掉外接键盘插拔事件。
        RefreshTopology();
        ApplyScope();
    }

    private void RegisterDeviceNotifications()
    {
        if (deviceNotifyRegistered || !IsHandleCreated)
            return;

        try
        {
            RAWINPUTDEVICE device = new RAWINPUTDEVICE();
            device.usUsagePage = HID_USAGE_PAGE_GENERIC;
            device.usUsage = HID_USAGE_GENERIC_KEYBOARD;
            device.dwFlags = RIDEV_DEVNOTIFY;
            device.hwndTarget = Handle;

            deviceNotifyRegistered = RegisterRawInputDevices(
                ref device, 1, (uint)Marshal.SizeOf(typeof(RAWINPUTDEVICE)));
        }
        catch (Exception)
        {
            deviceNotifyRegistered = false;
        }
    }

    private void UnregisterDeviceNotifications()
    {
        if (!deviceNotifyRegistered)
            return;

        deviceNotifyRegistered = false;
        try
        {
            RAWINPUTDEVICE remove = new RAWINPUTDEVICE();
            remove.usUsagePage = HID_USAGE_PAGE_GENERIC;
            remove.usUsage = HID_USAGE_GENERIC_KEYBOARD;
            remove.dwFlags = RIDEV_REMOVE;
            remove.hwndTarget = IntPtr.Zero;
            RegisterRawInputDevices(ref remove, 1, (uint)Marshal.SizeOf(typeof(RAWINPUTDEVICE)));
        }
        catch (Exception)
        {
        }
    }

    /// <summary>同步刷新键盘拓扑（枚举通常只需几毫秒；菜单打开、启动时调用）。</summary>
    private void RefreshTopology()
    {
        RawDeviceManager.Refresh();
        // 驱动后端的设备类别缓存按设备 ID 缓存：拓扑刷新后必须让按键热路径重新查硬件 ID。
        KeyboardHook.InvalidateDeviceKinds();
    }

    /// <summary>按当前配置模式与设备拓扑计算实际锁定范围，并发布到当前输入后端。</summary>
    private void ApplyScope()
    {
        // 免驱动模式无法区分单块键盘：必须强制全部键盘，绝不制造「已选仅锁内置」的假象。
        LockPolicy.LockScope scope = RawDeviceManager.ResolveEffectiveScope(
            AppSettings.LockMode, KeyboardHook.IsPerDeviceRoutingAvailable);

        KeyboardHook.SetScope(scope);
    }

    /// <summary>主窗体收到系统键盘增减通知：转到后台枚举并失效驱动硬件缓存，再封送回 UI 更新。</summary>
    private void OnDeviceListChanged()
    {
        if (Interlocked.Exchange(ref deviceRefreshPending, 1) != 0)
            return;

        ThreadPool.QueueUserWorkItem(delegate(object state)
        {
            try
            {
                RawDeviceManager.Refresh();
                KeyboardHook.InvalidateDeviceKinds();
            }
            finally
            {
                Interlocked.Exchange(ref deviceRefreshPending, 0);
            }
            PostToUiThread(OnTopologyChangedOnUi);
        });
    }

    private void OnTopologyChangedOnUi()
    {
        ApplyScope();
        UpdateMenus();
        UpdatePanelState();
        UpdateTrayText();
        RefreshOsd();
    }

    /// <summary>惰性创建顶部胶囊（必须在 UI 线程；首次显示前不建任何窗口句柄）。</summary>
    private void EnsureOsd()
    {
        if (osd != null)
            return;

        osd = new AluOsdForm();
        osd.ToggleRequested += OnOsdToggleRequested;
    }

    private void OnOsdToggleRequested(object sender, EventArgs e)
    {
        ToggleLock();
    }

    /// <summary>把当前锁定态、钩子可用性与生效范围推送到顶部胶囊。</summary>
    private void RefreshOsd()
    {
        if (reallyExit || IsDisposed)
            return;

        EnsureOsd();
        osd.RefreshStatus(
            KeyboardHook.IsLocked,
            hookAvailable,
            LockPolicy.ScopeLabel(KeyboardHook.CurrentScope));
    }

    private void OnHotkeyToggled()
    {
        // 在钩子线程上被调用：只投递，绝不在这里做任何耗时操作。
        PostToUiThread(OnLockStateChanged);
    }

    private void OnProbeFaulted()
    {
        // 钩子线程判定自检探针超时：封送回 UI 线程重装，避免在钩子线程里 Join 自己。
        PostToUiThread(ReinstallAfterProbeFault);
    }

    private void ReinstallAfterProbeFault()
    {
        ReinstallHook();
        if (hookAvailable)
            KeyboardHook.NoteSelfHealed();
    }

    /// <summary>把一个动作封送到 UI 线程执行；窗口句柄已销毁时静默丢弃。</summary>
    private void PostToUiThread(MethodInvoker action)
    {
        try
        {
            if (IsHandleCreated && !IsDisposed)
                BeginInvoke(action);
        }
        catch (InvalidOperationException)
        {
            // 窗口句柄恰好在退出过程中被销毁，忽略即可。
        }
    }

    private void OnSessionSwitch(object sender, SessionSwitchEventArgs e)
    {
        switch (e.Reason)
        {
            case SessionSwitchReason.SessionUnlock:
            case SessionSwitchReason.SessionLogon:
            case SessionSwitchReason.ConsoleConnect:
            case SessionSwitchReason.RemoteConnect:
                // 锁屏期间松开的键，其 KEYUP 永远不会送到本钩子：把"按住"记录清掉。
                KeyboardHook.ResetHeldState();
                break;
        }
    }

    private void OnPowerModeChanged(object sender, PowerModeChangedEventArgs e)
    {
        if (e.Mode != PowerModes.Resume)
            return;

        // SystemEvents 的回调线程不固定；重装钩子需等待旧线程退出与新线程就绪，统一封送到 UI 线程做。
        PostToUiThread(ReinstallHook);
    }

    private void ReinstallHook()
    {
        ReinstallHook(false);
    }

    /// <param name="quiet">后台退避重试：成功/失败都不弹 OSD，避免每 10 秒打扰用户。</param>
    private void ReinstallHook(bool quiet)
    {
        int error;
        hookAvailable = KeyboardHook.Reinstall(out error);
        hookError = error;

        // 重装失败时键盘实际已不受控，必须同步清掉锁定标志，避免标题/置顶残留及后续唤醒自动上锁。
        if (!hookAvailable)
            KeyboardHook.SetLocked(false);
        else
            retryCountdown = 0;

        // 睡眠 / 坞站变化后设备拓扑可能已变；Raw Input 也可能重装失败。
        // 必须重新枚举并发布范围，否则 Auto 会停留在旧的 BuiltInOnly，Unknown 设备全部放行 → 假锁。
        RefreshTopology();
        ApplyScope();

        UpdateMenus();
        UpdateTrayText();
        UpdatePanelState();

        if (!quiet)
            RefreshOsd();
    }

    /// <summary>每 2 秒检查钩子线程是否存活；失联时清锁并按 10 秒节奏退避重装。</summary>
    private void OnHookWatchTick(object sender, EventArgs e)
    {
        if (reallyExit)
            return;

        if (!hookAvailable)
        {
            if (retryCountdown > 0)
            {
                retryCountdown--;
                return;
            }

            retryCountdown = 5;
            ReinstallHook(true);
            return;
        }

        if (KeyboardHook.IsRunning)
            return;

        // 线程意外死亡但 hookId 尚未清零：立即视为钩子不可用，先清锁再重装。
        bool wasLocked = KeyboardHook.IsLocked;
        hookAvailable = false;
        hookError = 1460;
        KeyboardHook.SetLocked(false);
        retryCountdown = 0;
        UpdateMenus();
        UpdateTrayText();
        UpdatePanelState();
        if (wasLocked && osd != null)
            RefreshOsd();
        ReinstallHook(true);
    }

    /// <summary>
    /// 开机静默启动：只把程序跑进托盘，不显示窗口。
    /// 仍然会创建窗口句柄（键盘钩子装在句柄创建之后），否则快捷键就失效了。
    /// </summary>
    public void StartSilently()
    {
        EnsureNativeHandle();

        if (tray == null)
            CreateTray();

        UpdatePanelState();

        // 开机时不该弹模态框：钩子失败只体现在托盘悬停提示上。
    }

    /// <summary>强制创建窗口句柄（不会显示窗口）。</summary>
    private void EnsureNativeHandle()
    {
        try
        {
            // 访问 Handle 才会真正建窗；句柄建不出来时只是钩子装不上，
            // 不该在开机时抛异常弹崩溃框，托盘悬停提示会显示「钩子不可用」。
            IntPtr handle = Handle;
            if (handle == IntPtr.Zero)
                hookAvailable = false;
        }
        catch
        {
            hookAvailable = false;
        }
    }

    /// <summary>托盘菜单：切换开机自启。</summary>
    private void ToggleAutoStart()
    {
        bool want = !AutoStart.IsEnabled;
        bool ok = want ? AutoStart.Enable() : AutoStart.Disable();

        if (ok)
        {
            if (mnuAutoStart != null)
                mnuAutoStart.Checked = want;
            return;
        }

        MessageBox.Show(
            this,
            want
                ? "写入启动文件夹快捷方式失败。\n\n可以手动在「启动」文件夹里创建一个指向 KeyboardLock.exe 的快捷方式，\n并加上命令行参数 " + AutoStart.SilentArgument + "。"
                : "删除启动文件夹里的快捷方式失败，请手动删除「" + AutoStart.ShortcutPath + "」。",
            "键盘锁",
            MessageBoxButtons.OK,
            MessageBoxIcon.Warning);
    }

    private void ShowHookError()
    {
        MessageBox.Show(
            this,
            "键盘钩子安装失败（Win32 错误码 " + hookError + "），锁定功能已禁用。\n\n" +
            "常见原因：杀毒软件 / 安全软件拦截了全局键盘钩子。\n" +
            "可以把 KeyboardLock.exe 加入信任列表后重新启动程序。",
            "键盘锁",
            MessageBoxButtons.OK,
            MessageBoxIcon.Warning);
    }

    private void OnFormShown(object sender, EventArgs e)
    {
        if (tray == null)
            CreateTray();

        UpdatePanelState();

        if (!hookAvailable)
            ShowHookError();
    }

    private void ToggleLock()
    {
        // 钩子没装上时拒绝切换，否则界面会显示"已锁定"而键盘实际仍可用。
        if (!hookAvailable)
            return;

        KeyboardHook.Toggle();
        OnLockStateChanged();
    }

    private void OnLockStateChanged()
    {
        bool isLocked = KeyboardHook.IsLocked;

        Text = isLocked ? "键盘锁 — 已锁定" : "键盘锁";

        if (mnuToggle != null)
            mnuToggle.Text = isLocked ? "解锁键盘 (Ctrl+Alt+U)" : "锁定键盘 (Ctrl+Alt+U)";

        UpdateTrayText();
        UpdateMenus();

        if (IsHandleCreated)
        {
            SetWindowPos(
                Handle,
                isLocked ? HWND_TOPMOST : HWND_NOTOPMOST,
                0, 0, 0, 0,
                SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
        }

        UpdatePanelState();
        RefreshOsd();
    }

    /// <summary>把当前锁定状态同步到自绘面板。</summary>
    private void UpdatePanelState()
    {
        if (panelView == null)
            return;

        panelView.Scope = KeyboardHook.CurrentScope;
        panelView.PerDeviceSupported = KeyboardHook.IsPerDeviceRoutingAvailable;

        if (!hookAvailable)
            panelView.State = AluPanelState.Unavailable;
        else
            panelView.State = KeyboardHook.IsLocked ? AluPanelState.Locked : AluPanelState.Unlocked;
    }

    private void ShowFromTray()
    {
        Show();
        WindowState = FormWindowState.Normal;
        Activate();
        BringToFront();
        UpdatePanelState();
    }

    private void ExitApp()
    {
        reallyExit = true;
        Close();

        // 静默模式下没有 Application.Run(form)，消息循环要自己收尾。
        if (silentStart)
            Application.Exit();
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        // 系统关机、任务管理器关闭、应用主动退出都真正结束进程并干净卸载钩子；
        // 用户点窗口 × / Alt+F4（UserClosing）才收进托盘。
        bool systemShutdown =
            e.CloseReason == CloseReason.WindowsShutDown ||
            e.CloseReason == CloseReason.TaskManagerClosing ||
            e.CloseReason == CloseReason.ApplicationExitCall;

        if (!reallyExit && !systemShutdown)
        {
            e.Cancel = true;
            HideToTray();
            return;
        }

        reallyExit = true;
        if (hookWatchTimer != null)
        {
            hookWatchTimer.Stop();
            hookWatchTimer.Tick -= OnHookWatchTick;
            hookWatchTimer.Dispose();
            hookWatchTimer = null;
        }
        if (trimTimer != null)
        {
            trimTimer.Stop();
            trimTimer.Tick -= OnTrimTick;
            trimTimer.Dispose();
            trimTimer = null;
        }

        KeyboardHook.HotkeyToggled -= OnHotkeyToggled;
        KeyboardHook.ProbeFaulted -= OnProbeFaulted;
        // SystemEvents 是进程级静态事件：不注销会让本窗体对象一直被它引用。
        SystemEvents.SessionSwitch -= OnSessionSwitch;
        SystemEvents.PowerModeChanged -= OnPowerModeChanged;
        UnregisterDeviceNotifications();
        KeyboardHook.Stop(); // 同时会解除锁定

        if (osd != null)
        {
            osd.ToggleRequested -= OnOsdToggleRequested;
            osd.Shutdown();
            osd = null;
        }

        // 托盘图标与菜单不在控件树里，需要手动释放。
        if (tray != null)
        {
            tray.Visible = false;
            tray.Dispose();
            tray = null;
        }
        if (trayMenu != null)
        {
            trayMenu.Dispose();
            trayMenu = null;
        }
        if (menuFontBold != null)
        {
            menuFontBold.Dispose();
            menuFontBold = null;
        }
        if (menuFont != null)
        {
            menuFont.Dispose();
            menuFont = null;
        }
        // Control.Dispose 不会自动释放赋给窗体的托管 Region，先解绑再释放以避免 GDI 句柄泄漏。
        if (Region != null)
        {
            Region oldRegion = Region;
            Region = null;
            oldRegion.Dispose();
        }

        base.OnFormClosing(e);
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        base.OnFormClosed(e);

        // 静默模式使用无参 Application.Run()：任务管理器关闭或系统关机时须显式结束消息循环。
        if (silentStart)
            Application.Exit();
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == WM_INPUT_DEVICE_CHANGE)
        {
            OnDeviceListChanged();
            return;
        }

        if (Program.ShowInstanceMessage != 0 && m.Msg == Program.ShowInstanceMessage)
        {
            ShowFromTray();
            return;
        }

        base.WndProc(ref m);
    }
}

internal static class Program
{
    private static readonly IntPtr HWND_BROADCAST = new IntPtr(0xFFFF);
    private const int ASFW_ANY = -1;

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern uint RegisterWindowMessageW(string lpString);

    [DllImport("user32.dll")]
    private static extern bool PostMessageW(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern bool AllowSetForegroundWindow(int dwProcessId);

    [DllImport("user32.dll")]
    private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

    /// <summary>
    /// 第二个实例用来唤醒第一个实例的系统级唯一消息。广播给所有顶层窗口（包括隐藏在托盘里的），
    /// 不依赖窗口标题——同名的资源管理器文件夹窗口不会被误匹配——也不依赖 MainWindowHandle。
    /// </summary>
    internal static readonly int ShowInstanceMessage = (int)RegisterWindowMessageW("KeyboardLock.ShowInstance.{6F1C2A4E}");

    private static void ActivateExistingInstance()
    {
        if (ShowInstanceMessage == 0)
            return;

        // 当前进程是用户刚双击启动的，持有前台权限；转交给第一个实例，它才能把窗口切到前台。
        AllowSetForegroundWindow(ASFW_ANY);
        PostMessageW(HWND_BROADCAST, ShowInstanceMessage, IntPtr.Zero, IntPtr.Zero);
    }

    /// <summary>命令行里是否带了静默启动参数。</summary>
    private static bool HasSilentArgument(string[] args)
    {
        if (args == null)
            return false;

        for (int i = 0; i < args.Length; i++)
        {
            if (string.Equals(args[i], AutoStart.SilentArgument, StringComparison.OrdinalIgnoreCase))
                return true;
        }
        return false;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void RunApp(bool silent)
    {
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        KeyboardLockForm form = new KeyboardLockForm(silent);

        if (silent)
        {
            // 只进托盘：不显示窗口，但键盘钩子照常装上，快捷键照常可用。
            form.StartSilently();
            Application.Run();
            return;
        }

        form.Show();
        ShowWindow(form.Handle, 5); // SW_SHOW: 防止从后台终端启动时受 STARTUPINFO SW_HIDE 影响
        Application.Run(form);
    }

    [STAThread]
    public static void Main(string[] args)
    {
        bool silent = HasSilentArgument(args);

        bool createdNew;
        using (Mutex mutex = new Mutex(true, @"Local\KeyboardLock_SingleInstance", out createdNew))
        {
            if (!createdNew)
            {
                // 静默自启若遇到已运行的实例则直接退出，不把托盘里的窗口弹出来。
                if (!silent)
                    ActivateExistingInstance();
                return;
            }

            // exe 换了目录或换了版本时，把启动文件夹里的快捷方式指回当前 exe。
            // 放后台做：COM 实例化 + 读 .lnk 不该挡在窗口显示前面。
            AutoStart.EnsureCurrentAsync();

            RunApp(silent);
        }
    }
}
