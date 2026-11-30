using System;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

/// <summary>
/// 全局低层键盘钩子（WH_KEYBOARD_LL），运行在独立的专用线程上。
///
/// 为什么不放在 UI 线程：系统要求钩子回调在 LowLevelHooksTimeout（约 1 秒）内返回，
/// 超时多次后 Win7+ 会静默摘除钩子且不通知程序——界面会继续显示"已锁定"，键盘却已恢复。
/// UI 线程一旦卡顿（弹窗、界面重绘、GC），还会拖慢全系统的每一次按键。
/// 专用线程只跑一个空消息循环，回调永远能立即得到处理。
///
/// 闭环自检：锁定时每 15s、未锁定时每 60s 用 SendInput 发一对 VK_F24（带专属 dwExtraInfo 魔数），
/// 钩子回调必须在 300ms 内看到并吞掉它。收不到回执且不在安全桌面时判定钩子被摘除，
/// 抛 <see cref="ProbeFaulted"/> 通知主窗体重装；重装失败由主窗体清除锁定标志，杜绝"假锁"。
/// </summary>
internal static class KeyboardHook
{
    private const int WH_KEYBOARD_LL = 13;
    private const int HC_ACTION = 0;
    private const int LLKHF_UP = 0x80;
    private const int LLKHF_INJECTED = 0x10;

    private const uint WM_QUIT = 0x0012;
    private const uint WM_TIMER = 0x0113;
    private const uint WM_INPUT = 0x00FF;
    private const uint WM_INPUT_DEVICE_CHANGE = 0x00FE;
    private const uint WM_APP_RESET = 0x800A;
    private const uint WM_APP_PROBE = 0x800B;
    private const uint PM_NOREMOVE = 0x0000;
    private const uint PM_REMOVE = 0x0001;

    private const int ProbeIntervalMs = 15000;
    private const int UnlockedTicksPerProbe = 4; // 15s × 4 = 60s
    private const int VK_F24 = 0x87;

    private const uint INPUT_KEYBOARD = 1;
    private const uint KEYEVENTF_KEYUP = 0x0002;
    private const int ExtendedInfoOffset = 16; // KBDLLHOOKSTRUCT.dwExtraInfo
    private const uint DESKTOP_SWITCHDESKTOP = 0x0100;

    private const uint RID_INPUT = 0x10000003;
    private const uint RIDEV_REMOVE = 0x00000001;
    private const uint RIDEV_INPUTSINK = 0x00000100;
    private const uint RIDEV_DEVNOTIFY = 0x00002000;
    private const ushort HID_USAGE_PAGE_GENERIC = 0x01;
    private const ushort HID_USAGE_GENERIC_KEYBOARD = 0x06;
    private const ushort RI_KEY_BREAK = 0x01;
    private const int RawBufferBytes = 128;
    private const int RawMatchWindowMs = 40;
    private const int LastKindFallbackMs = 120;
    private static readonly IntPtr HWND_MESSAGE = new IntPtr(-3);

    private static readonly IntPtr ProbeMagic = new IntPtr(unchecked((int)0x4B4C5F50)); // "KL_P"
    private static readonly int InputSize = Marshal.SizeOf(typeof(INPUT));

    private delegate IntPtr LowLevelKeyboardProc(int nCode, IntPtr wParam, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential)]
    private struct MSG
    {
        public IntPtr hwnd;
        public uint message;
        public IntPtr wParam;
        public IntPtr lParam;
        public uint time;
        public int ptX;
        public int ptY;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct KEYBDINPUT
    {
        public ushort wVk;
        public ushort wScan;
        public uint dwFlags;
        public uint time;
        public IntPtr dwExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MOUSEINPUT
    {
        public int dx;
        public int dy;
        public uint mouseData;
        public uint dwFlags;
        public uint time;
        public IntPtr dwExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct HARDWAREINPUT
    {
        public uint uMsg;
        public ushort wParamL;
        public ushort wParamH;
    }

    [StructLayout(LayoutKind.Explicit)]
    private struct INPUTUNION
    {
        [FieldOffset(0)] public MOUSEINPUT mi;
        [FieldOffset(0)] public KEYBDINPUT ki;
        [FieldOffset(0)] public HARDWAREINPUT hi;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct INPUT
    {
        public uint type;
        public INPUTUNION u;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WNDCLASS
    {
        public uint style;
        public IntPtr lpfnWndProc;
        public int cbClsExtra;
        public int cbWndExtra;
        public IntPtr hInstance;
        public IntPtr hIcon;
        public IntPtr hCursor;
        public IntPtr hbrBackground;
        public string lpszMenuName;
        public string lpszClassName;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RAWINPUTDEVICE
    {
        public ushort usUsagePage;
        public ushort usUsage;
        public uint dwFlags;
        public IntPtr hwndTarget;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RAWINPUTHEADER
    {
        public uint dwType;
        public uint dwSize;
        public IntPtr hDevice;
        public IntPtr wParam;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RAWKEYBOARD
    {
        public ushort MakeCode;
        public ushort Flags;
        public ushort Reserved;
        public ushort VKey;
        public uint Message;
        public uint ExtraInformation;
    }

    private delegate IntPtr WndProcDelegate(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr SetWindowsHookEx(int idHook, LowLevelKeyboardProc lpfn, IntPtr hMod, uint dwThreadId);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool UnhookWindowsHookEx(IntPtr hhk);

    [DllImport("user32.dll")]
    private static extern IntPtr CallNextHookEx(IntPtr hhk, int nCode, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern int GetMessage(out MSG lpMsg, IntPtr hWnd, uint wMsgFilterMin, uint wMsgFilterMax);

    [DllImport("user32.dll")]
    private static extern bool PeekMessage(out MSG lpMsg, IntPtr hWnd, uint wMsgFilterMin, uint wMsgFilterMax, uint wRemoveMsg);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool PostThreadMessage(uint idThread, uint msg, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint SendInput(uint nInputs, ref INPUT pInputs, int cbSize);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr SetTimer(IntPtr hWnd, IntPtr nIDEvent, uint uElapse, IntPtr lpTimerFunc);

    [DllImport("user32.dll")]
    private static extern bool KillTimer(IntPtr hWnd, IntPtr uIDEvent);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr OpenInputDesktop(uint dwFlags, bool fInherit, uint dwDesiredAccess);

    [DllImport("user32.dll")]
    private static extern bool CloseDesktop(IntPtr hDesktop);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool GetUserObjectInformationW(IntPtr hObj, int nIndex, StringBuilder pvInfo, int nLength, out int lpnLengthNeeded);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool RegisterRawInputDevices(ref RAWINPUTDEVICE pRawInputDevices, uint uiNumDevices, uint cbSize);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint GetRawInputData(IntPtr hRawInput, uint uiCommand, IntPtr pData, ref uint pcbSize, uint cbSizeHeader);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern ushort RegisterClassW(ref WNDCLASS lpWndClass);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool UnregisterClassW(string lpClassName, IntPtr hInstance);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr CreateWindowExW(uint dwExStyle, string lpClassName, string lpWindowName,
        uint dwStyle, int x, int y, int nWidth, int nHeight, IntPtr hWndParent, IntPtr hMenu, IntPtr hInstance, IntPtr lpParam);

    [DllImport("user32.dll")]
    private static extern bool DestroyWindow(IntPtr hWnd);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr DefWindowProcW(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

    [DllImport("kernel32.dll")]
    private static extern uint GetCurrentThreadId();

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr GetModuleHandle(string lpModuleName);

    // 必须用静态字段持有委托，防止被 GC 回收后钩子回调到野指针。
    private static readonly LowLevelKeyboardProc hookProc = HookCallback;
    private static readonly object startStopLock = new object();

    private static Thread thread;
    private static uint threadId;
    private static IntPtr hookId = IntPtr.Zero;

    // 0 = 未锁定，1 = 已锁定。UI 线程和钩子线程都会读写，统一走 Interlocked/Volatile。
    private static int lockedFlag;

    // 只在钩子线程上访问。
    private static readonly KeyFilter filter = new KeyFilter();
    private static ProbeWatchdog watchdog = new ProbeWatchdog();
    private static int probeTicksSinceSend;
    private static IntPtr probeTimerId;
    private static IntPtr ackTimerId;

    private static int selfHealCount;
    private static int probeFaultCount;
    private static int probeSentCount;
    private static int probeAckCount;
    private static int scopeValue; // LockPolicy.LockScope，默认 0 = AllKeyboards

    // Raw Input：消息窗、预分配解析缓冲与最近设备类别索引都只在钩子线程上访问。
    // 预分配的做法保证 HookCallback 里 DrainRawInput 不产生任何堆分配。
    private static readonly RawEventRing rawRing = new RawEventRing();
    private static readonly LockPolicy.RawKeyboardKind[] lastKindByScan = new LockPolicy.RawKeyboardKind[256];
    private static readonly int[] lastKindTick = new int[256];
    private static readonly bool[] lastKindSeen = new bool[256];
    private static readonly WndProcDelegate rawWndProc = RawWindowProc;
    private static readonly string rawClassName = "KeyboardLockRawInputMsg";
    private static IntPtr rawHwnd;
    private static IntPtr rawBuffer;
    private static int rawInputRegistered; // 0/1，跨线程读取用 Volatile
    private static int deviceChangePending;

    /// <summary>Raw Input 注册成功且消息窗可用；失败时只能按单层模式（全部键盘）工作。</summary>
    public static bool IsRawInputAvailable
    {
        get { return Volatile.Read(ref rawHwnd) != IntPtr.Zero && Volatile.Read(ref rawInputRegistered) != 0; }
    }

    /// <summary>设备增减（热插拔）。在钩子线程上触发，订阅方应立刻转到后台线程刷新拓扑。</summary>
    public static event Action DeviceListChanged;

    /// <summary>用户按下 Ctrl+Alt+U 切换了锁定状态。注意：在钩子线程上触发，订阅方需自行封送回 UI 线程。</summary>
    public static event Action HotkeyToggled;

    /// <summary>闭环探针超时且不在安全桌面：钩子疑似被系统摘除，订阅方（主窗体）应重装。</summary>
    public static event Action ProbeFaulted;

    public static bool IsLocked
    {
        get { return Volatile.Read(ref lockedFlag) != 0; }
    }

    public static bool IsRunning
    {
        get { return Volatile.Read(ref hookId) != IntPtr.Zero; }
    }

    /// <summary>累计自愈重装次数（由主窗体在重装成功后登记）。</summary>
    public static int SelfHealCount
    {
        get { return Volatile.Read(ref selfHealCount); }
    }

    /// <summary>累计判定钩子失联次数。</summary>
    public static int ProbeFaultCount
    {
        get { return Volatile.Read(ref probeFaultCount); }
    }

    /// <summary>登记一次成功的自愈重装。</summary>
    public static void NoteSelfHealed()
    {
        Interlocked.Increment(ref selfHealCount);
    }

    /// <summary>INPUT 结构的运行时尺寸（x64 必须 40，x86 必须 28），供自检与测试核验联合体布局。</summary>
    internal static int ProbeInputSize
    {
        get { return InputSize; }
    }

    /// <summary>探针累计注入次数（端到端心跳测试用）。</summary>
    internal static int ProbeSentCount
    {
        get { return Volatile.Read(ref probeSentCount); }
    }

    /// <summary>探针累计闭环回执次数（端到端心跳测试用）。</summary>
    internal static int ProbeAckCount
    {
        get { return Volatile.Read(ref probeAckCount); }
    }

    /// <summary>钩子线程是否已创建周期探针计时器。</summary>
    internal static bool HasProbeTimer
    {
        get { return Volatile.Read(ref probeTimerId) != IntPtr.Zero; }
    }

    /// <summary>测试用：投递一次立即自检请求（不改变锁定状态）。</summary>
    internal static void RequestProbeForTest()
    {
        RequestProbe();
    }

    /// <summary>判断一个按键事件是否是本进程发出的闭环探针（VK_F24 + 专属魔数）。</summary>
    internal static bool IsProbePacket(int vk, IntPtr extraInfo)
    {
        return vk == VK_F24 && extraInfo == ProbeMagic;
    }

    public static void SetLocked(bool locked)
    {
        Interlocked.Exchange(ref lockedFlag, locked ? 1 : 0);
        RequestProbe();
    }

    /// <summary>设置当前生效的锁定范围（由设备拓扑与用户模式算出）。</summary>
    public static void SetScope(LockPolicy.LockScope scope)
    {
        Volatile.Write(ref scopeValue, (int)scope);
    }

    public static LockPolicy.LockScope CurrentScope
    {
        get { return (LockPolicy.LockScope)Volatile.Read(ref scopeValue); }
    }

    /// <summary>更新盲打口令，立即热更新到钩子线程的状态机。</summary>
    public static void SetPassphrase(string passphrase)
    {
        filter.SetPassphrase(passphrase);
    }

    /// <summary>原子地翻转锁定状态，返回翻转后的值。</summary>
    public static bool Toggle()
    {
        int oldValue, newValue;
        do
        {
            oldValue = Volatile.Read(ref lockedFlag);
            newValue = oldValue ^ 1;
        }
        while (Interlocked.CompareExchange(ref lockedFlag, newValue, oldValue) != oldValue);
        RequestProbe();
        return newValue != 0;
    }

    /// <summary>启动钩子线程并安装钩子。安装失败时返回 false，并给出 Win32 错误码。</summary>
    public static bool Start(out int win32Error)
    {
        lock (startStopLock)
        {
            win32Error = 0;

            // INPUT 的联合体布局若与当前进程位数不符，SendInput 会写入错误尺寸甚至破坏栈，
            // 宁可不装钩子也不能带病运行（x64 必须 40 字节，x86 必须 28 字节）。
            int expectedInputSize = IntPtr.Size == 8 ? 40 : 28;
            if (InputSize != expectedInputSize)
            {
                win32Error = 87; // ERROR_INVALID_PARAMETER
                return false;
            }

            if (thread != null)
            {
                if (!thread.IsAlive)
                {
                    // 线程已死但 hookId 可能残留：先清干净再允许重装，不能因为 IsRunning=true 直接返回成功。
                    Volatile.Write(ref hookId, IntPtr.Zero);
                    thread = null;
                    threadId = 0;
                }
                else if (IsRunning)
                {
                    return true;
                }
                else
                {
                    win32Error = 1460; // ERROR_TIMEOUT：上一轮线程尚未退出
                    return false;
                }
            }

            bool ok = false;
            int error = 0;
            // 启动握手：0 = 等待线程上报，1 = 线程已上报结果，2 = 调用方已超时放弃。
            // 线程与调用方各自只做一次 CAS，谁先成功谁说了算，不会出现"钩子装上了却没人管"的泄漏。
            int handshake = 0;

            using (ManualResetEvent ready = new ManualResetEvent(false))
            {
                Thread t = new Thread(delegate()
                {
                    MSG msg;
                    uint tid = GetCurrentThreadId();
                    // 先让系统为本线程建立消息队列，保证之后 PostThreadMessage(WM_QUIT) 一定能送达。
                    PeekMessage(out msg, IntPtr.Zero, 0, 0, PM_NOREMOVE);

                    IntPtr h = SetWindowsHookEx(WH_KEYBOARD_LL, hookProc, GetModuleHandle(null), 0);
                    int localError = h == IntPtr.Zero ? Marshal.GetLastWin32Error() : 0;

                    if (Interlocked.CompareExchange(ref handshake, 1, 0) != 0)
                    {
                        // 调用方已超时放弃：不触碰任何静态状态，自行卸载句柄收尾，避免污染后续新一轮钩子。
                        if (h != IntPtr.Zero)
                            UnhookWindowsHookEx(h);
                        ReleaseRawResources();
                        return;
                    }

                    // 赢得握手后再发布线程 ID、重置状态机与钩子句柄。
                    if (h != IntPtr.Zero)
                    {
                        threadId = tid;
                        filter.ResetHeld();
                        watchdog = new ProbeWatchdog();
                        probeTicksSinceSend = 0;
                        rawRing.Clear();
                        Array.Clear(lastKindSeen, 0, lastKindSeen.Length);
                        rawBuffer = Marshal.AllocHGlobal(RawBufferBytes);
                        CreateRawMessageWindow();
                        ok = true;
                    }
                    else
                    {
                        error = localError;
                    }
                    Volatile.Write(ref hookId, h);

                    try
                    {
                        ready.Set();
                    }
                    catch (ObjectDisposedException)
                    {
                        // 调用方在同步等待结束后释放了事件。
                    }

                    if (!ok)
                        return;

                    // 15s 基础节拍：锁定时每拍发探针，未锁定时每 4 拍（60s）发一次。
                    // 线程计时器必须传 nIDEvent=0，由系统生成唯一 ID；传非零但不存在的 ID 会被忽略并另生成 ID，
                    // 之后用常量去比对 WM_TIMER.wParam 将永远失败。
                    probeTimerId = SetTimer(IntPtr.Zero, IntPtr.Zero, ProbeIntervalMs, IntPtr.Zero);
                    // 若计时器创建失败（系统资源耗尽），心跳自检不可用但锁定仍有效；
                    // 不在钩子线程立刻触发重装，避免 SetTimer 持续失败时形成重装风暴。

                    // 低层钩子回调在本线程从 GetMessage 中取消息时被调用；收到 WM_QUIT 时 GetMessage 返回 0。
                    try
                    {
                        while (GetMessage(out msg, IntPtr.Zero, 0, 0) > 0)
                        {
                            if (msg.message == WM_INPUT)
                            {
                                HandleRawInput(msg.lParam);
                            }
                            else if (msg.message == WM_INPUT_DEVICE_CHANGE)
                            {
                                OnDeviceListChanged();
                            }
                            else if (msg.message == WM_APP_RESET)
                            {
                                filter.ResetHeld();
                            }
                            else if (msg.message == WM_APP_PROBE)
                            {
                                OnProbeRequested();
                            }
                            else if (msg.message == WM_TIMER)
                            {
                                OnTimer(msg.wParam);
                            }
                        }
                    }
                    catch (Exception)
                    {
                        // 消息循环里的异常绝不能逃出后台线程（.NET 2+ 会终止整个进程）。
                    }
                    finally
                    {
                        KillThreadTimers();
                        ReleaseRawResources();

                        IntPtr owned = Interlocked.CompareExchange(ref hookId, IntPtr.Zero, h);
                        if (owned == h)
                            UnhookWindowsHookEx(h);
                    }
                });
                t.Name = "KeyboardLock.Hook";
                t.IsBackground = true;
                t.Priority = ThreadPriority.Highest;
                t.Start();

                if (!ready.WaitOne(5000))
                {
                    if (Interlocked.CompareExchange(ref handshake, 2, 0) == 0)
                    {
                        // 线程 5 秒内没有上报：放弃它。线程之后完成安装时会看到 handshake == 2 并自行卸载。
                        error = 1460; // ERROR_TIMEOUT
                        ok = false;
                    }
                    else
                    {
                        // 线程恰在超时瞬间赢得了握手（handshake == 1），等它把静态字段写完并 Set 即可。
                        // 仍保留上界：线程若在 CAS 之后、Set 之前异常死亡，UI 不能永久挂起。
                        if (!ready.WaitOne(2000))
                        {
                            error = 1460; // ERROR_TIMEOUT
                            ok = false;
                        }
                    }
                }
                thread = ok ? t : null;
            }

            win32Error = error;
            return ok;
        }
    }

    /// <summary>通知钩子线程清空记录的按键按住状态（用于会话解锁、睡眠唤醒等场景），并立即做一次闭环自检。</summary>
    public static void ResetHeldState()
    {
        uint tid = Volatile.Read(ref threadId);
        if (tid != 0 && IsRunning)
        {
            PostThreadMessage(tid, WM_APP_RESET, IntPtr.Zero, IntPtr.Zero);
            PostThreadMessage(tid, WM_APP_PROBE, IntPtr.Zero, IntPtr.Zero);
        }
    }

    /// <summary>
    /// 保持当前锁定状态并重新安装低层键盘钩子（用于睡眠恢复或会话切换后确保钩子有效）。
    /// 残留的"按住"状态由新钩子线程启动时自行清理，这里不跨线程碰 filter。
    /// </summary>
    public static bool Reinstall(out int win32Error)
    {
        if (IsHookThread())
        {
            // 钩子线程里 Join 自己会抛 ThreadStateException 或死锁；调用方应封送回 UI 线程。
            win32Error = 87; // ERROR_INVALID_PARAMETER
            return false;
        }

        lock (startStopLock)
        {
            if (!StopThreadLocked())
            {
                win32Error = 1460; // ERROR_TIMEOUT
                return false;
            }
            return Start(out win32Error);
        }
    }

    /// <summary>解除锁定、卸载钩子并结束钩子线程。</summary>
    public static void Stop()
    {
        if (IsHookThread())
            return;

        lock (startStopLock)
        {
            Interlocked.Exchange(ref lockedFlag, 0);
            StopThreadLocked();
        }
    }

    /// <summary>当前调用是否就在钩子线程上（用于拒绝自 Join）。</summary>
    private static bool IsHookThread()
    {
        uint tid = Volatile.Read(ref threadId);
        return tid != 0 && GetCurrentThreadId() == tid;
    }

    /// <summary>通知当前钩子线程退出并等待其结束；若超时则保留线程引用（防止双线程并发访问 filter）并兜底卸载旧钩子句柄。</summary>
    private static bool StopThreadLocked()
    {
        if (thread == null)
            return true;

        PostThreadMessage(threadId, WM_QUIT, IntPtr.Zero, IntPtr.Zero);
        if (!thread.Join(1000))
        {
            IntPtr staleHook = Interlocked.Exchange(ref hookId, IntPtr.Zero);
            if (staleHook != IntPtr.Zero)
                UnhookWindowsHookEx(staleHook);
            return false;
        }

        thread = null;
        threadId = 0;
        return true;
    }

    private static void RequestProbe()
    {
        // 钩子回调会调用 Toggle() → RequestProbe()：这里绝不能取 startStopLock。
        // UI 线程在 Stop/Reinstall 中持有该锁并 Join 钩子线程，取锁会互等到 Join 超时，进而静默丢失保护。
        uint tid = Volatile.Read(ref threadId);
        if (tid != 0 && IsRunning)
            PostThreadMessage(tid, WM_APP_PROBE, IntPtr.Zero, IntPtr.Zero);
    }

    /// <summary>只允许钩子线程调用：锁定状态变化后立即自检，未锁定时重置 60s 计数。</summary>
    private static void OnProbeRequested()
    {
        probeTicksSinceSend = 0;
        if (IsSecureDesktopActive())
            return;
        SendProbe();
    }

    private static void OnTimer(IntPtr timerId)
    {
        if (timerId == probeTimerId)
        {
            if (IsLocked)
            {
                if (!IsSecureDesktopActive())
                    SendProbe();
            }
            else
            {
                probeTicksSinceSend++;
                if (probeTicksSinceSend >= UnlockedTicksPerProbe)
                {
                    probeTicksSinceSend = 0;
                    if (!IsSecureDesktopActive())
                        SendProbe();
                }
            }
            return;
        }

        if (timerId != ackTimerId)
            return;

        // 只结算并销毁当前代回执计时器，避免把新探针刚装上的计时器误杀。
        IntPtr expiredId = ackTimerId;
        ackTimerId = IntPtr.Zero;
        KillTimer(IntPtr.Zero, expiredId);

        if (!watchdog.Evaluate(Environment.TickCount))
        {
            // 系统节拍可能让 300ms 计时器提前几十毫秒触发：仍在途就补装短计时器，别让 pending 永远悬着。
            if (watchdog.IsPending)
                ArmAckTimer(50);
            return;
        }

        Interlocked.Increment(ref probeFaultCount);
        if (IsSecureDesktopActive())
            return;

        RaiseProbeFaulted();
    }

    /// <summary>发送一对带魔数的 VK_F24 探针；在途探针未结算时跳过本轮。</summary>
    private static void SendProbe()
    {
        int now = Environment.TickCount;
        if (!watchdog.OnProbeSent(now))
            return;

        INPUT down = new INPUT();
        down.type = INPUT_KEYBOARD;
        down.u.ki.wVk = VK_F24;
        down.u.ki.dwExtraInfo = ProbeMagic;

        INPUT up = down;
        up.u.ki.dwFlags = KEYEVENTF_KEYUP;

        // SendInput 受 UIPI 约束：前台是提权窗口或输入被 BlockInput 时可能插入 0 条。
        // 这不能当作钩子被摘除的证据，否则会周期性误自愈、在重装窗口漏放按键。
        uint inserted = SendInput(1, ref down, InputSize);
        if (inserted == 0)
        {
            watchdog.CancelPending();
            return;
        }
        SendInput(1, ref up, InputSize);
        Interlocked.Increment(ref probeSentCount);

        ArmAckTimer(ProbeWatchdog.AckTimeoutMs);
    }

    private static void ArmAckTimer(int milliseconds)
    {
        KillAckTimer();
        ackTimerId = SetTimer(IntPtr.Zero, IntPtr.Zero, (uint)milliseconds, IntPtr.Zero);
        if (ackTimerId == IntPtr.Zero)
        {
            // 无法创建回执计时器时不能把探针永远挂在 pending，否则后续探针全部被拒绝。
            watchdog.CancelPending();
        }
    }

    private static void KillAckTimer()
    {
        if (ackTimerId == IntPtr.Zero)
            return;

        IntPtr id = ackTimerId;
        ackTimerId = IntPtr.Zero;
        KillTimer(IntPtr.Zero, id);
    }

    private static void KillThreadTimers()
    {
        if (probeTimerId != IntPtr.Zero)
        {
            KillTimer(IntPtr.Zero, probeTimerId);
            probeTimerId = IntPtr.Zero;
        }
        KillAckTimer();
    }

    /// <summary>
    /// 安全桌面 / 锁屏 / UAC 期间收不到钩子回调是正常现象，不能误判为钩子被摘除。
    /// 通过读取当前输入桌面名称判断：只有 "Default" 才是普通用户桌面。
    /// </summary>
    private static bool IsSecureDesktopActive()
    {
        IntPtr desktop = OpenInputDesktop(0, false, DESKTOP_SWITCHDESKTOP);
        if (desktop == IntPtr.Zero)
            return true;

        try
        {
            StringBuilder name = new StringBuilder(256);
            int needed;
            if (!GetUserObjectInformationW(desktop, 2 /* UOI_NAME */, name, 512, out needed))
                return true;
            return !string.Equals(name.ToString(), "Default", StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception)
        {
            return true;
        }
        finally
        {
            CloseDesktop(desktop);
        }
    }

    private static void RaiseHotkeyToggled()
    {
        Action handler = HotkeyToggled;
        if (handler == null)
            return;
        try
        {
            handler();
        }
        catch
        {
        }
    }

    private static void RaiseProbeFaulted()
    {
        Action handler = ProbeFaulted;
        if (handler == null)
            return;
        try
        {
            handler();
        }
        catch
        {
        }
    }

    /// <summary>在钩子线程上创建 HWND_MESSAGE 纯消息窗并注册键盘 Raw Input（含设备变更通知）。</summary>
    private static void CreateRawMessageWindow()
    {
        try
        {
            IntPtr instance = GetModuleHandle(null);
            WNDCLASS wc = new WNDCLASS();
            wc.style = 0;
            wc.lpfnWndProc = Marshal.GetFunctionPointerForDelegate(rawWndProc);
            wc.hInstance = instance;
            wc.lpszClassName = rawClassName;

            ushort atom = RegisterClassW(ref wc);
            // 1410 = ERROR_CLASS_ALREADY_EXISTS：上一次线程异常退出留下的同名类，仍可直接建窗。
            if (atom == 0 && Marshal.GetLastWin32Error() != 1410)
                return;

            IntPtr window = CreateWindowExW(
                0, rawClassName, string.Empty, 0,
                0, 0, 0, 0,
                HWND_MESSAGE, IntPtr.Zero, instance, IntPtr.Zero);
            if (window == IntPtr.Zero)
                return;

            Volatile.Write(ref rawHwnd, window);

            RAWINPUTDEVICE device = new RAWINPUTDEVICE();
            device.usUsagePage = HID_USAGE_PAGE_GENERIC;
            device.usUsage = HID_USAGE_GENERIC_KEYBOARD;
            device.dwFlags = RIDEV_INPUTSINK | RIDEV_DEVNOTIFY;
            device.hwndTarget = window;

            bool registered = RegisterRawInputDevices(
                ref device, 1, (uint)Marshal.SizeOf(typeof(RAWINPUTDEVICE)));
            Volatile.Write(ref rawInputRegistered, registered ? 1 : 0);
        }
        catch (Exception)
        {
            Volatile.Write(ref rawInputRegistered, 0);
        }
    }

    /// <summary>注销 Raw Input、销毁消息窗并释放预分配解析缓冲。只在钩子线程退出路径调用。</summary>
    private static void ReleaseRawResources()
    {
        try
        {
            if (Volatile.Read(ref rawHwnd) != IntPtr.Zero)
            {
                if (Volatile.Read(ref rawInputRegistered) != 0)
                {
                    RAWINPUTDEVICE remove = new RAWINPUTDEVICE();
                    remove.usUsagePage = HID_USAGE_PAGE_GENERIC;
                    remove.usUsage = HID_USAGE_GENERIC_KEYBOARD;
                    remove.dwFlags = RIDEV_REMOVE;
                    remove.hwndTarget = IntPtr.Zero;
                    RegisterRawInputDevices(ref remove, 1, (uint)Marshal.SizeOf(typeof(RAWINPUTDEVICE)));
                    Volatile.Write(ref rawInputRegistered, 0);
                }

                IntPtr window = Volatile.Read(ref rawHwnd);
                Volatile.Write(ref rawHwnd, IntPtr.Zero);
                DestroyWindow(window);
            }

            UnregisterClassW(rawClassName, GetModuleHandle(null));
        }
        catch (Exception)
        {
            Volatile.Write(ref rawHwnd, IntPtr.Zero);
            Volatile.Write(ref rawInputRegistered, 0);
        }

        if (rawBuffer != IntPtr.Zero)
        {
            Marshal.FreeHGlobal(rawBuffer);
            rawBuffer = IntPtr.Zero;
        }
    }

    /// <summary>窗口过程：Raw Input 数据与设备变更。消息循环也会直接处理这两类消息，双路径都安全。</summary>
    private static IntPtr RawWindowProc(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam)
    {
        try
        {
            if (msg == WM_INPUT)
            {
                HandleRawInput(lParam);
                return IntPtr.Zero;
            }

            if (msg == WM_INPUT_DEVICE_CHANGE)
            {
                if (Interlocked.Exchange(ref deviceChangePending, 1) == 0)
                    OnDeviceListChanged();
                return IntPtr.Zero;
            }
        }
        catch (Exception)
        {
        }

        return DefWindowProcW(hWnd, msg, wParam, lParam);
    }

    /// <summary>
    /// 解析一条 RAWKEYBOARD 并压入环形队列。使用启动时分配一次的 128 字节非托管缓冲，
    /// 钩子热路径上零堆分配；任何异常都吞在内部，绝不影响低级钩子回调。
    /// </summary>
    private static void HandleRawInput(IntPtr rawInputHandle)
    {
        try
        {
            IntPtr buffer = rawBuffer;
            if (buffer == IntPtr.Zero)
                return;

            uint headerSize = (uint)Marshal.SizeOf(typeof(RAWINPUTHEADER));
            uint size = 0;
            uint probe = GetRawInputData(rawInputHandle, RID_INPUT, IntPtr.Zero, ref size, headerSize);
            if (probe == unchecked((uint)-1) || size == 0 || size > RawBufferBytes)
                return;

            uint written = GetRawInputData(rawInputHandle, RID_INPUT, buffer, ref size, headerSize);
            if (written != size)
                return;

            RAWINPUTHEADER header = Marshal.PtrToStructure<RAWINPUTHEADER>(buffer);
            if (header.dwType != 1) // RIM_TYPEKEYBOARD
                return;

            IntPtr keyboardPointer = new IntPtr(buffer.ToInt64() + headerSize);
            RAWKEYBOARD keyboard = Marshal.PtrToStructure<RAWKEYBOARD>(keyboardPointer);

            bool isUp = (keyboard.Flags & RI_KEY_BREAK) != 0;
            int scan = keyboard.MakeCode & 0xFF;
            LockPolicy.RawKeyboardKind kind = RawDeviceManager.GetKind(header.hDevice);
            int now = Environment.TickCount;
            rawRing.Push(keyboard.VKey, scan, isUp, kind, unchecked((uint)now));

            if (scan != 0 && kind != LockPolicy.RawKeyboardKind.Unknown)
            {
                lastKindByScan[scan] = kind;
                lastKindTick[scan] = now;
                lastKindSeen[scan] = true;
            }
        }
        catch (Exception)
        {
        }
    }

    /// <summary>把已排队到消息窗的 WM_INPUT 非阻塞排空（最多 64 条），供钩子回调在判定前调用。</summary>
    private static void DrainRawInput()
    {
        IntPtr window = Volatile.Read(ref rawHwnd);
        if (window == IntPtr.Zero)
            return;

        MSG msg;
        int guard = 0;
        while (guard < 64 && PeekMessage(out msg, window, WM_INPUT, WM_INPUT, PM_REMOVE))
        {
            HandleRawInput(msg.lParam);
            guard++;
        }
    }

    /// <summary>
    /// 解析本次按键来源：40ms 环形窗口精确匹配；若 WM_INPUT 比低级钩子晚到，则回退到同扫描码
    /// 最近 120ms 内记录过的设备类别。两者都没有才返回 Unknown（策略按外接放行）。
    /// </summary>
    private static LockPolicy.RawKeyboardKind ResolveKind(int vk, int scanCode, bool isUp)
    {
        // Raw Input 事件与钩子回调必须使用同一时钟源：统一取用户态 Environment.TickCount。
        // KBDLLHOOKSTRUCT.time 是内核更早的时间戳，混用会让 now - ts 变成巨大无符号数。
        int tick = Environment.TickCount;
        uint now = unchecked((uint)tick);

        LockPolicy.RawKeyboardKind kind;
        if (rawRing.TryFind(vk, scanCode, isUp, now, RawMatchWindowMs, out kind))
            return kind;

        // 兜底同样用同一 tick，并用有符号差值容忍 ±120ms 的正负偏移与 49.7 天回绕。
        int scan = scanCode & 0xFF;
        if (scan != 0 && lastKindSeen[scan])
        {
            int diff = unchecked(tick - lastKindTick[scan]);
            if (diff >= -LastKindFallbackMs && diff <= LastKindFallbackMs)
                return lastKindByScan[scan];
        }

        return LockPolicy.RawKeyboardKind.Unknown;
    }

    /// <summary>软件注入的按键直接归为 Virtual，避免被 120ms 物理扫描码兜底误判为内置键盘。</summary>
    internal static LockPolicy.RawKeyboardKind ResolveEventKind(int flags, int vk, int scanCode, bool isUp)
    {
        if ((flags & LLKHF_INJECTED) != 0)
            return LockPolicy.RawKeyboardKind.Virtual;
        return ResolveKind(vk, scanCode, isUp);
    }

    internal static void SeedScanFallbackForTest(int scanCode, LockPolicy.RawKeyboardKind kind)
    {
        int scan = scanCode & 0xFF;
        if (scan == 0)
            return;
        lastKindByScan[scan] = kind;
        lastKindTick[scan] = Environment.TickCount;
        lastKindSeen[scan] = true;
    }

    internal static void ClearScanFallbackForTest()
    {
        Array.Clear(lastKindSeen, 0, lastKindSeen.Length);
    }

    private static void OnDeviceListChanged()
    {
        Interlocked.Exchange(ref deviceChangePending, 0);
        Action handler = DeviceListChanged;
        if (handler == null)
            return;
        try
        {
            handler();
        }
        catch
        {
        }
    }

    private static IntPtr HookCallback(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode != HC_ACTION)
            return CallNextHookEx(IntPtr.Zero, nCode, wParam, lParam);

        try
        {
            // KBDLLHOOKSTRUCT: vkCode @0, scanCode @4, flags @8, time @12, dwExtraInfo @16。逐字段读取，不分配。
            int vk = Marshal.ReadInt32(lParam);
            int scanCode = Marshal.ReadInt32(lParam, 4);
            int flags = Marshal.ReadInt32(lParam, 8);
            bool isUp = (flags & LLKHF_UP) != 0;
            uint time = unchecked((uint)Marshal.ReadInt32(lParam, 12));
            IntPtr extraInfo = Marshal.ReadIntPtr(lParam, ExtendedInfoOffset);

            // 闭环探针：无论锁定与否，刷新回执并彻底吞掉，绝不泄漏给前台软件或污染口令状态。
            if (IsProbePacket(vk, extraInfo))
            {
                KillAckTimer();
                watchdog.OnProbeAck();
                Interlocked.Increment(ref probeAckCount);
                return (IntPtr)1;
            }

            // 先把同一线程消息队列里已到达的 WM_INPUT 排空，才能把本次按键归属到具体键盘。
            // PeekMessage 非阻塞、零分配；没有 Raw Input 时直接跳过。
            DrainRawInput();
            LockPolicy.RawKeyboardKind kind = ResolveEventKind(flags, vk, scanCode, isUp);

            int action = filter.Process(
                vk,
                scanCode,
                isUp,
                time,
                IsLocked,
                kind,
                CurrentScope);

            if (action == KeyFilter.ToggleLock)
            {
                Toggle();
                RaiseHotkeyToggled();
                return (IntPtr)1;
            }

            return action == KeyFilter.Block
                ? (IntPtr)1
                : CallNextHookEx(IntPtr.Zero, nCode, wParam, lParam);
        }
        catch
        {
            // 包括 Toggle/RaiseHotkeyToggled/CallNextHookEx 在内的任何异常都不得穿出原生回调（会终止进程）。
            // 出错时宁可放行这一个键，也不能让用户系统级卡键。
            try
            {
                return CallNextHookEx(IntPtr.Zero, nCode, wParam, lParam);
            }
            catch
            {
                return IntPtr.Zero;
            }
        }
    }
}
