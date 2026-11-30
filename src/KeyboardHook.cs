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

    private const uint WM_QUIT = 0x0012;
    private const uint WM_TIMER = 0x0113;
    private const uint WM_APP_RESET = 0x800A;
    private const uint WM_APP_PROBE = 0x800B;
    private const uint PM_NOREMOVE = 0x0000;

    private const int ProbeTimerId = 1;
    private const int AckTimerId = 2;
    private const int ProbeIntervalMs = 15000;
    private const int UnlockedTicksPerProbe = 4; // 15s × 4 = 60s
    private const int VK_F24 = 0x87;

    private const uint INPUT_KEYBOARD = 1;
    private const uint KEYEVENTF_KEYUP = 0x0002;
    private const int ExtendedInfoOffset = 16; // KBDLLHOOKSTRUCT.dwExtraInfo
    private const uint DESKTOP_SWITCHDESKTOP = 0x0100;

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
    private static extern IntPtr SetTimer(IntPtr hWnd, int nIDEvent, uint uElapse, IntPtr lpTimerFunc);

    [DllImport("user32.dll")]
    private static extern bool KillTimer(IntPtr hWnd, int uIDEvent);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr OpenInputDesktop(uint dwFlags, bool fInherit, uint dwDesiredAccess);

    [DllImport("user32.dll")]
    private static extern bool CloseDesktop(IntPtr hDesktop);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool GetUserObjectInformationW(IntPtr hObj, int nIndex, StringBuilder pvInfo, int nLength, out int lpnLengthNeeded);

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

    private static int selfHealCount;
    private static int probeFaultCount;
    private static int scopeValue; // LockPolicy.LockScope，默认 0 = AllKeyboards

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
                if (IsRunning)
                    return true;
                if (!thread.IsAlive)
                {
                    thread = null;
                    threadId = 0;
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
                        return;
                    }

                    // 赢得握手后再发布线程 ID、重置状态机与钩子句柄。
                    if (h != IntPtr.Zero)
                    {
                        threadId = tid;
                        filter.ResetHeld();
                        watchdog = new ProbeWatchdog();
                        probeTicksSinceSend = 0;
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
                    SetTimer(IntPtr.Zero, ProbeTimerId, ProbeIntervalMs, IntPtr.Zero);

                    // 低层钩子回调在本线程从 GetMessage 中取消息时被调用；收到 WM_QUIT 时 GetMessage 返回 0。
                    while (GetMessage(out msg, IntPtr.Zero, 0, 0) > 0)
                    {
                        if (msg.message == WM_APP_RESET)
                        {
                            filter.ResetHeld();
                        }
                        else if (msg.message == WM_APP_PROBE)
                        {
                            OnProbeRequested();
                        }
                        else if (msg.message == WM_TIMER)
                        {
                            OnTimer(msg.wParam.ToInt32());
                        }
                    }

                    KillTimer(IntPtr.Zero, ProbeTimerId);
                    KillTimer(IntPtr.Zero, AckTimerId);

                    IntPtr owned = Interlocked.CompareExchange(ref hookId, IntPtr.Zero, h);
                    if (owned == h)
                        UnhookWindowsHookEx(h);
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
                        ready.WaitOne();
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
        lock (startStopLock)
        {
            if (thread != null && IsRunning)
            {
                PostThreadMessage(threadId, WM_APP_RESET, IntPtr.Zero, IntPtr.Zero);
                PostThreadMessage(threadId, WM_APP_PROBE, IntPtr.Zero, IntPtr.Zero);
            }
        }
    }

    /// <summary>
    /// 保持当前锁定状态并重新安装低层键盘钩子（用于睡眠恢复或会话切换后确保钩子有效）。
    /// 残留的"按住"状态由新钩子线程启动时自行清理，这里不跨线程碰 filter。
    /// </summary>
    public static bool Reinstall(out int win32Error)
    {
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
        lock (startStopLock)
        {
            Interlocked.Exchange(ref lockedFlag, 0);
            StopThreadLocked();
        }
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
        lock (startStopLock)
        {
            if (thread != null && IsRunning)
                PostThreadMessage(threadId, WM_APP_PROBE, IntPtr.Zero, IntPtr.Zero);
        }
    }

    /// <summary>只允许钩子线程调用：锁定状态变化后立即自检，未锁定时重置 60s 计数。</summary>
    private static void OnProbeRequested()
    {
        probeTicksSinceSend = 0;
        if (IsSecureDesktopActive())
            return;
        SendProbe();
    }

    private static void OnTimer(int timerId)
    {
        if (timerId == ProbeTimerId)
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

        if (timerId != AckTimerId)
            return;

        KillTimer(IntPtr.Zero, AckTimerId);
        if (!watchdog.Evaluate(Environment.TickCount))
            return;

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

        SendInput(1, ref down, InputSize);
        SendInput(1, ref up, InputSize);

        SetTimer(IntPtr.Zero, AckTimerId, ProbeWatchdog.AckTimeoutMs, IntPtr.Zero);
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
            StringBuilder name = new StringBuilder(128);
            int needed;
            if (!GetUserObjectInformationW(desktop, 2 /* UOI_NAME */, name, 256, out needed))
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

    private static IntPtr HookCallback(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode != HC_ACTION)
            return CallNextHookEx(IntPtr.Zero, nCode, wParam, lParam);

        // KBDLLHOOKSTRUCT: vkCode @0, scanCode @4, flags @8, time @12, dwExtraInfo @16。逐字段读取，不分配。
        int action;
        try
        {
            int vk = Marshal.ReadInt32(lParam);
            int scanCode = Marshal.ReadInt32(lParam, 4);
            int flags = Marshal.ReadInt32(lParam, 8);
            uint time = unchecked((uint)Marshal.ReadInt32(lParam, 12));
            IntPtr extraInfo = Marshal.ReadIntPtr(lParam, ExtendedInfoOffset);

            // 闭环探针：无论锁定与否，刷新回执并彻底吞掉，绝不泄漏给前台软件或污染口令状态。
            if (IsProbePacket(vk, extraInfo))
            {
                watchdog.OnProbeAck();
                return (IntPtr)1;
            }

            action = filter.Process(
                vk,
                scanCode,
                (flags & LLKHF_UP) != 0,
                time,
                IsLocked,
                LockPolicy.RawKeyboardKind.Unknown,
                CurrentScope);
        }
        catch
        {
            // 异常绝不能穿出回调（会终止进程）；出错时宁可放行这一个键。
            action = KeyFilter.Pass;
        }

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
}
