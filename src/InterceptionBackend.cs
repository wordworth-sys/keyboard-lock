using System;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

/// <summary>
/// Interception 内核过滤驱动后端：在 Windows 输入管线更底层做真实设备分流。
///
/// 为什么需要它：物理按键先经过内核键盘类驱动，再同步回调 <c>WH_KEYBOARD_LL</c>，最后才投递
/// <c>WM_INPUT</c>。用户态钩子看到的永远只是「某个按键」，拿不到可靠的来源设备；只有内核过滤驱动
/// 能在事件进入系统之前按设备 ID 决定放行或吞掉。
///
/// 绿色单文件约束：驱动与 <c>interception.dll</c> 都是可选的。本类只用
/// <c>LoadLibraryW / GetProcAddress</c> 动态探测，绝不静态依赖 DLL；任何一步失败都干净释放并返回
/// <c>false</c>，由 <see cref="KeyboardHook"/> 无缝退回免驱动低级钩子。
///
/// 线程模型：专用 Highest 优先级后台线程，<c>interception_wait_with_timeout(context, 50)</c> 轮询，
/// 因此停止/退出最多等待 50ms，绝不会卡住窗口关闭。热路径零堆分配：硬件 ID 缓冲、设备类别缓存
/// 全部在启动时一次性分配。
/// </summary>
internal static class InterceptionBackend
{
    internal const int MaxKeyboards = 10;
    internal const ushort FilterKeyAll = 0xFFFF;
    internal const ushort KeyUp = 0x01;
    internal const ushort KeyE0 = 0x02;
    internal const ushort KeyE1 = 0x04;

    internal const int VkPause = 0x13;
    internal const int VkDelete = 0x2E;
    internal const int VkLControl = 0xA2;
    internal const int VkRControl = 0xA3;
    internal const int VkLMenu = 0xA4;
    internal const int VkRMenu = 0xA5;
    internal const int VkLWin = 0x5B;
    internal const int VkRWin = 0x5C;
    internal const int VkApps = 0x5D;
    internal const int VkReturn = 0x0D;
    internal const int VkDivide = 0x6F;

    private const uint MapVkScanToVkEx = 3;
    private const int HardwareIdBufferBytes = 1024;
    private const int SecureDesktopCacheMs = 250;

    /// <summary>interception.h 键盘按键包：8 字节（x64 严格 ABI）。</summary>
    [StructLayout(LayoutKind.Sequential)]
    internal struct InterceptionKeyStroke
    {
        public ushort Code;       // Scan code (MakeCode)
        public ushort State;      // Flags: UP=0x01, E0=0x02, E1=0x04
        public uint Information;  // ExtraInformation
    }

    /// <summary>interception.h 鼠标包：20 字节；本程序只过滤键盘，保留结构只为严格对齐 ABI。</summary>
    [StructLayout(LayoutKind.Sequential)]
    internal struct InterceptionMouseStroke
    {
        public ushort State;
        public ushort Flags;
        public short Rolling;
        public int X;
        public int Y;
        public uint Information;
    }

    /// <summary>interception.h 的联合体：x64 下固定 20 字节。</summary>
    [StructLayout(LayoutKind.Explicit)]
    internal struct InterceptionStroke
    {
        [FieldOffset(0)] public InterceptionKeyStroke Key;
        [FieldOffset(0)] public InterceptionMouseStroke Mouse;
    }

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate IntPtr CreateContextProc();

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void DestroyContextProc(IntPtr context);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void SetFilterProc(IntPtr context, IntPtr predicate, ushort filter);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int WaitWithTimeoutProc(IntPtr context, uint milliseconds);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int ReceiveProc(IntPtr context, int device, ref InterceptionStroke stroke, uint nstroke);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int SendProc(IntPtr context, int device, ref InterceptionStroke stroke, uint nstroke);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate uint GetHardwareIdProc(IntPtr context, int device, IntPtr hardwareIdBuffer, uint bufferSizeBytes);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int PredicateProc(int device);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr LoadLibraryW(string lpFileName);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool FreeLibrary(IntPtr hModule);

    [DllImport("kernel32.dll", CharSet = CharSet.Ansi, SetLastError = true, ExactSpelling = true)]
    private static extern IntPtr GetProcAddress(IntPtr hModule, string lpProcName);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern uint SearchPathW(string lpPath, string lpFileName, string lpExtension,
        uint nBufferLength, StringBuilder lpBuffer, IntPtr lpFilePart);

    [DllImport("user32.dll")]
    private static extern uint MapVirtualKeyExW(uint uCode, uint uMapType, IntPtr dwhkl);

    [DllImport("user32.dll")]
    private static extern IntPtr GetKeyboardLayout(uint idThread);

    private static readonly object startStopLock = new object();
    private static readonly PredicateProc predicateProc = KeyboardPredicate;

    // 已解析的原生入口；仅在库加载成功且线程停止后非空。
    private static IntPtr library;
    private static CreateContextProc createContext;
    private static DestroyContextProc destroyContext;
    private static SetFilterProc setFilter;
    private static WaitWithTimeoutProc waitWithTimeout;
    private static ReceiveProc receive;
    private static SendProc send;

    private static Thread thread;
    private static IntPtr context;
    private static int contextAlive;   // 1 = 由驱动线程负责销毁
    private static int running;
    private static int stopRequested;
    private static int resetHeldRequested;
    private static int invalidateKindsRequested;
    private static int secureCheckTick;
    private static bool secureDesktopActive;

    // 设备 ID 1..10 的类别缓存：热路径只做一次数组索引。
    private static readonly LockPolicy.RawKeyboardKind[] deviceKinds = new LockPolicy.RawKeyboardKind[MaxKeyboards + 1];
    private static readonly bool[] deviceKindKnown = new bool[MaxKeyboards + 1];

    // 驱动线程独占：按键状态机与硬件 ID 预分配缓冲，热路径零堆分配。
    private static readonly KeyFilter filter = new KeyFilter();
    private static readonly InterceptionSasTracker sasTracker = new InterceptionSasTracker();
    private static IntPtr hardwareIdBuffer;

    // 仅驱动线程读写：检测从普通桌面进入安全桌面的瞬间，以清理残留状态。
    private static bool hasSecureCheck;
    private static bool wasSecureDesktop;

    internal static bool IsRunning
    {
        get { return Volatile.Read(ref running) != 0; }
    }

    /// <summary>当前驱动线程是否已经取得 context 的所有权（测试与诊断用）。</summary>
    internal static bool HasContext
    {
        get { return Volatile.Read(ref contextAlive) != 0; }
    }

    /// <summary>
    /// 尝试加载 x64 interception.dll 并启动内核分流线程。
    /// 任一步失败（无 DLL / 非 x64 / 缺符号 / 驱动未安装）都返回 false 且不留下任何资源。
    /// </summary>
    internal static bool TryStart(out int win32Error)
    {
        lock (startStopLock)
        {
            win32Error = 0;

            if (Volatile.Read(ref running) != 0)
                return true;

            if (thread != null)
            {
                if (thread.IsAlive)
                    return false;
                thread = null;
            }

            if (!LoadApi(out win32Error))
                return false;

            IntPtr created = IntPtr.Zero;
            try
            {
                created = createContext();
            }
            catch (Exception)
            {
                created = IntPtr.Zero;
            }

            if (created == IntPtr.Zero)
            {
                UnloadApi();
                win32Error = 2; // ERROR_FILE_NOT_FOUND：驱动尚未安装或尚未重启生效
                return false;
            }

            try
            {
                setFilter(created, Marshal.GetFunctionPointerForDelegate(predicateProc), FilterKeyAll);
            }
            catch (Exception)
            {
                SafeDestroy(created);
                UnloadApi();
                win32Error = 87; // ERROR_INVALID_PARAMETER
                return false;
            }

            context = created;
            Interlocked.Exchange(ref contextAlive, 1);
            Interlocked.Exchange(ref stopRequested, 0);
            Interlocked.Exchange(ref resetHeldRequested, 0);
            Interlocked.Exchange(ref invalidateKindsRequested, 0);
            secureCheckTick = 0;
            secureDesktopActive = false;
            hasSecureCheck = false;
            wasSecureDesktop = false;
            sasTracker.Reset();
            Array.Clear(deviceKindKnown, 0, deviceKindKnown.Length);
            filter.ResetHeld();

            using (ManualResetEvent ready = new ManualResetEvent(false))
            {
                Thread worker = new Thread(delegate()
                {
                    RunLoop(created, ready);
                });
                worker.Name = "KeyboardLock.Interception";
                worker.IsBackground = true;
                worker.Priority = ThreadPriority.Highest;

                try
                {
                    worker.Start();
                }
                catch (Exception)
                {
                    if (Interlocked.Exchange(ref contextAlive, 0) == 1)
                        SafeDestroy(created);
                    context = IntPtr.Zero;
                    UnloadApi();
                    win32Error = 8; // ERROR_NOT_ENOUGH_MEMORY
                    return false;
                }

                if (!ready.WaitOne(3000))
                {
                    Interlocked.Exchange(ref stopRequested, 1);
                    if (worker.Join(1000) && Interlocked.Exchange(ref contextAlive, 0) == 1)
                        SafeDestroy(created);
                    if (!worker.IsAlive)
                    {
                        context = IntPtr.Zero;
                        UnloadApi();
                    }
                    else
                    {
                        thread = worker;
                    }
                    win32Error = 1460; // ERROR_TIMEOUT
                    return false;
                }

                // 极罕见：线程已上报 ready 却在进入循环前异常退出。不要让上层误以为分流可用。
                if (Volatile.Read(ref running) == 0)
                {
                    Interlocked.Exchange(ref stopRequested, 1);
                    worker.Join(500);
                    if (!worker.IsAlive)
                    {
                        context = IntPtr.Zero;
                        UnloadApi();
                    }
                    else
                    {
                        thread = worker;
                    }
                    win32Error = 31; // ERROR_GEN_FAILURE
                    return false;
                }

                thread = worker;
            }

            return true;
        }
    }

    /// <summary>停止驱动线程并卸载 DLL；最多等待约 1.5 秒，正常路径在 50ms 内返回。</summary>
    internal static void Stop()
    {
        lock (startStopLock)
        {
            Interlocked.Exchange(ref stopRequested, 1);

            Thread worker = thread;
            bool joined = true;
            if (worker != null)
            {
                joined = worker.Join(1500);
                if (joined)
                    thread = null;
            }

            if (joined)
            {
                if (Interlocked.Exchange(ref contextAlive, 0) == 1)
                    SafeDestroy(context);
                context = IntPtr.Zero;
                if (hardwareIdBuffer != IntPtr.Zero)
                {
                    Marshal.FreeHGlobal(hardwareIdBuffer);
                    hardwareIdBuffer = IntPtr.Zero;
                }
                UnloadApi();
            }

            Volatile.Write(ref running, 0);
            hasSecureCheck = false;
            wasSecureDesktop = false;
            sasTracker.Reset();
        }
    }

    /// <summary>清空物理按住状态（会话解锁、睡眠唤醒、重装钩子时调用）。在驱动线程上执行。</summary>
    internal static void ResetHeld()
    {
        Interlocked.Exchange(ref resetHeldRequested, 1);
    }

    /// <summary>设备拓扑变化后让下次按键重新查询硬件 ID（避免缓存跨热插拔失效）。</summary>
    internal static void InvalidateDeviceKinds()
    {
        Interlocked.Exchange(ref invalidateKindsRequested, 1);
    }

    internal static void SetPassphrase(string passphrase)
    {
        filter.SetPassphrase(passphrase);
    }

    /// <summary>
    /// 扫描码 → 虚拟键。扩展键必须按 E0/E1 前缀单独判定，否则右 Ctrl、右 Alt、Delete、方向键
    /// 以及 Pause/Break 都会被 <c>MapVirtualKeyEx</c> 压成通用码或错的键。
    /// </summary>
    internal static int MapScanToVk(ushort code, ushort state, Func<uint, IntPtr, uint> mapVsc)
    {
        if (mapVsc == null)
            mapVsc = DefaultMapVsc;

        if ((state & KeyE1) != 0)
        {
            // Pause/Break 的 E1 1D 绝不能被当成 Ctrl。
            if (code == 0x1D)
                return VkPause;

            uint e1 = mapVsc(0xE100u | code, GetKeyboardLayout(0));
            return e1 == 0 ? 0 : (int)e1;
        }

        if ((state & KeyE0) != 0)
        {
            switch (code)
            {
                case 0x1D: return VkRControl;
                case 0x38: return VkRMenu;
                case 0x5B: return VkLWin;
                case 0x5C: return VkRWin;
                case 0x5D: return VkApps;
                case 0x53: return VkDelete;
                case 0x1C: return VkReturn;
                case 0x35: return VkDivide;
            }

            uint extended = mapVsc(0xE000u | code, GetKeyboardLayout(0));
            return extended == 0 ? 0 : (int)extended;
        }

        switch (code)
        {
            case 0x1D: return VkLControl;
            case 0x38: return VkLMenu;
            case 0x2A: return 0xA0; // VK_LSHIFT
            case 0x36: return 0xA1; // VK_RSHIFT
        }

        uint mapped = mapVsc(code, GetKeyboardLayout(0));
        return mapped == 0 ? 0 : (int)mapped;
    }

    /// <summary>默认映射：交给系统布局表，保证 A-Z / 0-9 / 小键盘数字与当前键盘布局一致。</summary>
    internal static uint DefaultMapVsc(uint code, IntPtr layout)
    {
        return MapVirtualKeyExW(code, MapVkScanToVkEx, layout);
    }

    /// <summary>测试与诊断入口：用当前线程布局把扫描码映射成虚拟键。</summary>
    internal static int MapScanToVkDefault(ushort code, ushort state)
    {
        return MapScanToVk(code, state, DefaultMapVsc);
    }

    /// <summary>本次按键是否是 Delete（导航区 E0 0x53 或小键盘 0x53）。</summary>
    internal static bool IsSasDeleteScan(ushort code)
    {
        return (code & 0xFF) == 0x53;
    }

    /// <summary>
    /// 安全铁律：Ctrl + Alt 按住时的 Delete 必须无条件放行。
    /// 内核过滤层位于 Winlogon SAS 之前，吞掉它会让用户无法进入安全桌面。
    /// </summary>
    internal static bool MustForceSasPassthrough(ushort code, bool ctrlDown, bool altDown)
    {
        return ctrlDown && altDown && IsSasDeleteScan(code);
    }

    /// <summary>Ctrl / Alt 本身必须始终送达系统，否则放行 Delete 也拼不出 Ctrl+Alt+Del。</summary>
    internal static bool IsControlOrAlt(int vk)
    {
        return vk == VkLControl || vk == VkRControl || vk == VkLMenu || vk == VkRMenu
            || vk == 0x11 /* VK_CONTROL */ || vk == 0x12 /* VK_MENU */;
    }

    private static int KeyboardPredicate(int device)
    {
        return device >= 1 && device <= MaxKeyboards ? 1 : 0;
    }

    private static bool LoadApi(out int win32Error)
    {
        win32Error = 0;

        // 本程序固定 /platform:x64，只能加载 64 位 interception.dll。
        if (IntPtr.Size != 8)
        {
            win32Error = 216; // ERROR_EXE_MACHINE_TYPE_MISMATCH
            return false;
        }

        if (Marshal.SizeOf(typeof(InterceptionKeyStroke)) != 8
            || Marshal.SizeOf(typeof(InterceptionMouseStroke)) != 20
            || Marshal.SizeOf(typeof(InterceptionStroke)) != 20)
        {
            win32Error = 87;
            return false;
        }

        string baseDirectory = AppDomain.CurrentDomain.BaseDirectory;
        string localDirectory = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        // 第三项只查 PATH，不用裸文件名交给 LoadLibrary（Windows 默认会先搜当前目录，
        // 便携程序换目录运行时可能被同名 DLL 劫持）。
        string[] candidates = new string[]
        {
            System.IO.Path.Combine(baseDirectory, "interception.dll"),
            System.IO.Path.Combine(System.IO.Path.Combine(localDirectory, "KeyboardLock"), "interception.dll"),
            FindOnPath("interception.dll")
        };

        IntPtr module = IntPtr.Zero;
        for (int i = 0; i < candidates.Length; i++)
        {
            string candidate = candidates[i];
            if (string.IsNullOrEmpty(candidate))
                continue;
            module = LoadLibraryW(candidate);
            if (module != IntPtr.Zero)
                break;
        }

        if (module == IntPtr.Zero)
        {
            int lastError = Marshal.GetLastWin32Error();
            win32Error = lastError == 0 ? 2 : lastError;
            return false;
        }

        IntPtr pCreate = GetProcAddress(module, "interception_create_context");
        IntPtr pDestroy = GetProcAddress(module, "interception_destroy_context");
        IntPtr pSetFilter = GetProcAddress(module, "interception_set_filter");
        IntPtr pWait = GetProcAddress(module, "interception_wait_with_timeout");
        IntPtr pReceive = GetProcAddress(module, "interception_receive");
        IntPtr pSend = GetProcAddress(module, "interception_send");
        IntPtr pHardwareId = GetProcAddress(module, "interception_get_hardware_id");

        if (pCreate == IntPtr.Zero || pDestroy == IntPtr.Zero || pSetFilter == IntPtr.Zero
            || pWait == IntPtr.Zero || pReceive == IntPtr.Zero || pSend == IntPtr.Zero
            || pHardwareId == IntPtr.Zero)
        {
            FreeLibrary(module);
            win32Error = 127; // ERROR_PROC_NOT_FOUND
            return false;
        }

        createContext = (CreateContextProc)Marshal.GetDelegateForFunctionPointer(pCreate, typeof(CreateContextProc));
        destroyContext = (DestroyContextProc)Marshal.GetDelegateForFunctionPointer(pDestroy, typeof(DestroyContextProc));
        setFilter = (SetFilterProc)Marshal.GetDelegateForFunctionPointer(pSetFilter, typeof(SetFilterProc));
        waitWithTimeout = (WaitWithTimeoutProc)Marshal.GetDelegateForFunctionPointer(pWait, typeof(WaitWithTimeoutProc));
        receive = (ReceiveProc)Marshal.GetDelegateForFunctionPointer(pReceive, typeof(ReceiveProc));
        send = (SendProc)Marshal.GetDelegateForFunctionPointer(pSend, typeof(SendProc));
        getHardwareId = (GetHardwareIdProc)Marshal.GetDelegateForFunctionPointer(pHardwareId, typeof(GetHardwareIdProc));
        library = module;
        return true;
    }

    private static GetHardwareIdProc getHardwareId;

    /// <summary>只在 PATH 环境变量列出的目录里查找 DLL，避免当前目录劫持。</summary>
    private static string FindOnPath(string fileName)
    {
        string pathValue = Environment.GetEnvironmentVariable("PATH");
        if (string.IsNullOrEmpty(pathValue))
            return null;

        StringBuilder buffer = new StringBuilder(1024);
        uint length = SearchPathW(pathValue, fileName, null, (uint)buffer.Capacity, buffer, IntPtr.Zero);
        if (length == 0 || length > (uint)buffer.Capacity)
            return null;
        return buffer.ToString();
    }

    private static void UnloadApi()
    {
        createContext = null;
        destroyContext = null;
        setFilter = null;
        waitWithTimeout = null;
        receive = null;
        send = null;
        getHardwareId = null;

        if (library != IntPtr.Zero)
        {
            FreeLibrary(library);
            library = IntPtr.Zero;
        }
    }

    private static void SafeDestroy(IntPtr target)
    {
        if (target == IntPtr.Zero || destroyContext == null)
            return;
        try
        {
            destroyContext(target);
        }
        catch (Exception)
        {
        }
    }

    private static void RunLoop(IntPtr activeContext, ManualResetEvent ready)
    {
        Volatile.Write(ref running, 1);

        try
        {
            hardwareIdBuffer = Marshal.AllocHGlobal(HardwareIdBufferBytes);
        }
        catch (Exception)
        {
            hardwareIdBuffer = IntPtr.Zero;
        }

        try
        {
            ready.Set();
        }
        catch (ObjectDisposedException)
        {
        }

        try
        {
            while (Volatile.Read(ref stopRequested) == 0)
            {
                int device = 0;
                try
                {
                    device = waitWithTimeout(activeContext, 50);
                }
                catch (Exception)
                {
                    device = 0;
                }

                if (device < 1 || device > MaxKeyboards)
                    continue;

                if (Interlocked.Exchange(ref resetHeldRequested, 0) != 0)
                {
                    filter.ResetHeld();
                    sasTracker.Reset();
                }

                if (Interlocked.Exchange(ref invalidateKindsRequested, 0) != 0)
                    Array.Clear(deviceKindKnown, 0, deviceKindKnown.Length);

                InterceptionStroke stroke = new InterceptionStroke();
                int received = 0;
                try
                {
                    received = receive(activeContext, device, ref stroke, 1);
                }
                catch (Exception)
                {
                    received = 0;
                }

                if (received < 1)
                    continue;

                try
                {
                    ProcessStroke(activeContext, device, ref stroke);
                }
                catch (Exception)
                {
                    // 决策逻辑任何意外异常都必须放行这一个键，绝不能让用户卡键。
                    SendStroke(activeContext, device, ref stroke);
                }
            }
        }
        finally
        {
            if (hardwareIdBuffer != IntPtr.Zero)
            {
                Marshal.FreeHGlobal(hardwareIdBuffer);
                hardwareIdBuffer = IntPtr.Zero;
            }

            if (Interlocked.Exchange(ref contextAlive, 0) == 1)
                SafeDestroy(activeContext);

            Volatile.Write(ref running, 0);
        }
    }

    private static void ProcessStroke(IntPtr activeContext, int device, ref InterceptionStroke stroke)
    {
        ushort code = stroke.Key.Code;
        ushort state = stroke.Key.State;
        bool isUp = (state & KeyUp) != 0;
        int vk = MapScanToVk(code, state, DefaultMapVsc);

        if (vk == 0)
        {
            SendStroke(activeContext, device, ref stroke);
            return;
        }

        // 安全桌面（登录 / UAC / 锁屏）：切入瞬间清掉普通桌面残余按住态，并放行一切以免锁死密码框。
        bool secureNow = IsSecureDesktopActive();
        if (secureNow)
        {
            if (!hasSecureCheck || !wasSecureDesktop)
            {
                filter.ResetHeld();
                sasTracker.Reset();
            }
            hasSecureCheck = true;
            wasSecureDesktop = true;
            SendStroke(activeContext, device, ref stroke);
            return;
        }
        hasSecureCheck = true;
        wasSecureDesktop = false;

        sasTracker.RecordPhysical(device, vk, isUp);

        bool synthCtrlDown;
        bool synthAltDown;
        if (sasTracker.TryBeginSas(code, isUp, out synthCtrlDown, out synthAltDown))
        {
            if (synthCtrlDown)
                SendSynthesizedKey(activeContext, device, 0x1D, false);
            if (synthAltDown)
                SendSynthesizedKey(activeContext, device, 0x38, false);
            SendStroke(activeContext, device, ref stroke);
            return;
        }

        bool finishAltUp;
        bool finishCtrlUp;
        if (sasTracker.TryFinishSas(code, isUp, out finishAltUp, out finishCtrlUp))
        {
            SendStroke(activeContext, device, ref stroke);
            if (finishAltUp)
                SendSynthesizedKey(activeContext, device, 0x38, true);
            if (finishCtrlUp)
                SendSynthesizedKey(activeContext, device, 0x1D, true);
            return;
        }

        bool orphanAltUp;
        bool orphanCtrlUp;
        sasTracker.TryReleaseOrphanedSynthesized(isUp, out orphanAltUp, out orphanCtrlUp);
        if (orphanAltUp)
            SendSynthesizedKey(activeContext, device, 0x38, true);
        if (orphanCtrlUp)
            SendSynthesizedKey(activeContext, device, 0x1D, true);

        int scanForFilter = code | (((state & KeyE0) != 0) ? 0x100 : 0);
        LockPolicy.RawKeyboardKind kind = ResolveDeviceKind(activeContext, device);
        int action = filter.Process(
            vk,
            scanForFilter,
            isUp,
            unchecked((uint)Environment.TickCount),
            KeyboardHook.IsLocked,
            kind,
            KeyboardHook.CurrentScope);

        if (action == KeyFilter.ToggleLock)
        {
            KeyboardHook.Toggle();
            KeyboardHook.NotifyHotkeyToggled();
            return; // 热键本身不送给系统，避免前台程序收到孤立按键
        }

        if (action == KeyFilter.Pass)
        {
            sasTracker.RecordForwarded(device, vk, isUp);
            SendStroke(activeContext, device, ref stroke);
        }
    }

    private static void SendSynthesizedKey(IntPtr activeContext, int device, ushort code, bool isUp)
    {
        InterceptionStroke synth = new InterceptionStroke();
        synth.Key.Code = code;
        synth.Key.State = isUp ? KeyUp : (ushort)0;
        synth.Key.Information = 0;
        SendStroke(activeContext, device, ref synth);
    }

    private static void SendStroke(IntPtr activeContext, int device, ref InterceptionStroke stroke)
    {
        try
        {
            send(activeContext, device, ref stroke, 1);
        }
        catch (Exception)
        {
        }
    }

    private static LockPolicy.RawKeyboardKind ResolveDeviceKind(IntPtr activeContext, int device)
    {
        if (deviceKindKnown[device])
            return deviceKinds[device];

        LockPolicy.RawKeyboardKind kind = LockPolicy.RawKeyboardKind.Unknown;
        IntPtr buffer = hardwareIdBuffer;
        if (buffer != IntPtr.Zero && getHardwareId != null)
        {
            uint bytes = 0;
            try
            {
                bytes = getHardwareId(activeContext, device, buffer, HardwareIdBufferBytes);
            }
            catch (Exception)
            {
                bytes = 0;
            }

            if (bytes > 0)
            {
                string hardwareId = ReadHardwareId(buffer, bytes);
                if (hardwareId.Length > 0)
                    kind = RawDeviceManager.ClassifyHardwareId(hardwareId, RawDeviceManager.GetSnapshot());
            }
        }

        deviceKinds[device] = kind;
        deviceKindKnown[device] = true;
        return kind;
    }

    private static string ReadHardwareId(IntPtr buffer, uint bytes)
    {
        int chars = (int)(bytes / 2u);
        if (chars <= 0)
            return string.Empty;

        string value = Marshal.PtrToStringUni(buffer, chars);
        if (value == null)
            return string.Empty;

        int terminator = value.IndexOf('\0');
        if (terminator >= 0)
            value = value.Substring(0, terminator);
        return value.Trim();
    }

    private static bool IsSecureDesktopActive()
    {
        int now = Environment.TickCount;
        if (secureCheckTick == 0 || unchecked(now - secureCheckTick) >= SecureDesktopCacheMs)
        {
            secureDesktopActive = KeyboardHook.IsSecureDesktopActive();
            secureCheckTick = now;
        }
        return secureDesktopActive;
    }
}

/// <summary>
/// 纯托管修饰键与 SAS（Ctrl+Alt+Del）状态追踪器：
///   · 按设备 ID 与左右键位掩码独立记录物理按住态与已放行给系统的修饰键态；
///   · 被锁键盘上的 Ctrl / Alt 照常随策略拦截，不再无条件漏放；
///   · 仅当任意物理键盘按出 Ctrl+Alt+Del 时，按需临时补发未被放行的 Ctrl / Alt DOWN 与 Delete，
///     并在 Delete 抬起或修饰键提前松开时补齐对称 KEYUP。
/// </summary>
internal sealed class InterceptionSasTracker
{
    private const int ModLCtrl = 1 << 0;
    private const int ModRCtrl = 1 << 1;
    private const int ModLAlt = 1 << 2;
    private const int ModRAlt = 1 << 3;
    private const int MaskCtrl = ModLCtrl | ModRCtrl;
    private const int MaskAlt = ModLAlt | ModRAlt;

    private readonly byte[] physicalMods = new byte[InterceptionBackend.MaxKeyboards + 1];
    private readonly byte[] forwardedMods = new byte[InterceptionBackend.MaxKeyboards + 1];
    private bool sasDeleteHeld;
    private int sasSynthesizedMods;

    public void Reset()
    {
        Array.Clear(physicalMods, 0, physicalMods.Length);
        Array.Clear(forwardedMods, 0, forwardedMods.Length);
        sasDeleteHeld = false;
        sasSynthesizedMods = 0;
    }

    public void RecordPhysical(int device, int vk, bool isUp)
    {
        UpdateMask(physicalMods, device, vk, isUp);
    }

    public void RecordForwarded(int device, int vk, bool isUp)
    {
        UpdateMask(forwardedMods, device, vk, isUp);
    }

    public bool IsAnyCtrlHeld()
    {
        return HasAnyMask(physicalMods, MaskCtrl);
    }

    public bool IsAnyAltHeld()
    {
        return HasAnyMask(physicalMods, MaskAlt);
    }

    public bool IsAnyCtrlForwarded()
    {
        return HasAnyMask(forwardedMods, MaskCtrl);
    }

    public bool IsAnyAltForwarded()
    {
        return HasAnyMask(forwardedMods, MaskAlt);
    }

    public bool TryBeginSas(ushort code, bool isUp, out bool synthCtrlDown, out bool synthAltDown)
    {
        if (!isUp && InterceptionBackend.MustForceSasPassthrough(code, IsAnyCtrlHeld(), IsAnyAltHeld()))
        {
            sasDeleteHeld = true;
            synthCtrlDown = !IsAnyCtrlForwarded() && (sasSynthesizedMods & ModLCtrl) == 0;
            if (synthCtrlDown)
                sasSynthesizedMods |= ModLCtrl;

            synthAltDown = !IsAnyAltForwarded() && (sasSynthesizedMods & ModLAlt) == 0;
            if (synthAltDown)
                sasSynthesizedMods |= ModLAlt;

            return true;
        }

        synthCtrlDown = false;
        synthAltDown = false;
        return false;
    }

    public bool TryFinishSas(ushort code, bool isUp, out bool releaseAltUp, out bool releaseCtrlUp)
    {
        if (isUp && sasDeleteHeld && InterceptionBackend.IsSasDeleteScan(code))
        {
            sasDeleteHeld = false;
            releaseAltUp = (sasSynthesizedMods & ModLAlt) != 0;
            releaseCtrlUp = (sasSynthesizedMods & ModLCtrl) != 0;
            sasSynthesizedMods = 0;
            return true;
        }

        releaseAltUp = false;
        releaseCtrlUp = false;
        return false;
    }

    public void TryReleaseOrphanedSynthesized(bool isUp, out bool releaseAltUp, out bool releaseCtrlUp)
    {
        releaseAltUp = false;
        releaseCtrlUp = false;

        if (!isUp || sasSynthesizedMods == 0)
            return;

        if ((sasSynthesizedMods & ModLAlt) != 0 && !IsAnyAltHeld())
        {
            releaseAltUp = true;
            sasSynthesizedMods &= ~ModLAlt;
        }

        if ((sasSynthesizedMods & ModLCtrl) != 0 && !IsAnyCtrlHeld())
        {
            releaseCtrlUp = true;
            sasSynthesizedMods &= ~ModLCtrl;
        }
    }

    private static void UpdateMask(byte[] table, int device, int vk, bool isUp)
    {
        if (device < 1 || device >= table.Length)
            return;

        int bit = ModifierBit(vk);
        if (bit == 0)
            return;

        if (isUp)
            table[device] = (byte)(table[device] & ~bit);
        else
            table[device] = (byte)(table[device] | bit);
    }

    private static bool HasAnyMask(byte[] table, int mask)
    {
        for (int i = 1; i < table.Length; i++)
        {
            if ((table[i] & mask) != 0)
                return true;
        }
        return false;
    }

    private static int ModifierBit(int vk)
    {
        if (vk == InterceptionBackend.VkLControl || vk == 0x11)
            return ModLCtrl;
        if (vk == InterceptionBackend.VkRControl)
            return ModRCtrl;
        if (vk == InterceptionBackend.VkLMenu || vk == 0x12)
            return ModLAlt;
        if (vk == InterceptionBackend.VkRMenu)
            return ModRAlt;
        return 0;
    }
}
