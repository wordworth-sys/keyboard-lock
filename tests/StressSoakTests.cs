// KeyboardLock v3.0 暴力混沌测试与 7 天等效加速稳定性压测。
//
// 安全边界：不安装全局钩子、不发送真实按键、不触碰真实桌面输入。
// 全部在 KeyFilter 状态机、RawEventRing、离屏 GDI+ 位图与隐藏分层窗口上完成。
//
// 用法：
//   StressSoakTests.exe --chaos      100 万次按键混沌
//   StressSoakTests.exe --ui         UI / 120fps 动画暴力折腾
//   StressSoakTests.exe --soak-7d    7 天（168h）等效加速压测 1 轮
//   StressSoakTests.exe --all        以上全部（最终全量回归）
using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using KeyboardLock.Alu;

internal static class StressSoakTests
{
    private const uint GR_GDIOBJECTS = 0;
    private const uint GR_USEROBJECTS = 1;
    private const int GWL_EXSTYLE = -20;
    private const int WS_EX_LAYERED = 0x00080000;
    private const int WS_EX_TOOLWINDOW = 0x00000080;
    private const int WS_EX_NOACTIVATE = 0x08000000;

    private const int ChaosEvents = 1000000;
    private const int UiSwitchCycles = 5000;
    private const int UiFrames = 10000;
    private const int UiHideShowCycles = 500;

    private const int SoakProbesPerDay = 2880;
    private const int SoakLockCyclesPerDay = 200;
    private const int SoakOsdPerDay = 200;
    private const int SoakSleepHotplugPerDay = 30;
    private const int SoakTrayPerDay = 30;
    private const int SoakFramesPerDay = 14286;

    [DllImport("user32.dll")]
    private static extern uint GetGuiResources(IntPtr hProcess, uint uiFlags);

    [DllImport("user32.dll")]
    private static extern int GetWindowLong(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll")]
    private static extern int SetWindowLong(IntPtr hWnd, int nIndex, int dwNewLong);

    private static int failures;
    private static Process heldProcess;

    private sealed class Metrics
    {
        public string Name;
        public uint Gdi;
        public uint User;
        public int Handles;
        public double HeapMb;
        public double PrivateMb;
    }

    private static void Main(string[] args)
    {
        heldProcess = Process.GetCurrentProcess();
        string mode = args != null && args.Length > 0 ? args[0] : "--all";

        try
        {
            if (mode == "--chaos" || mode == "--all")
                RunChaosKeyStorm();

            if (mode == "--ui" || mode == "--all")
                RunUiChaos();

            if (mode == "--soak-7d" || mode == "--all")
                RunSoak7Days();
        }
        catch (Exception ex)
        {
            failures++;
            Console.WriteLine("  FAIL: unexpected " + ex.GetType().Name + ": " + ex.Message);
        }

        Console.WriteLine(failures == 0
            ? "\nAll stress/soak gates passed."
            : "\n" + failures + " stress/soak gate(s) failed.");
        Environment.Exit(failures == 0 ? 0 : 1);
    }

    // ---------------------------------------------------------------------
    // 第一层：100 万次按键混沌
    // ---------------------------------------------------------------------
    private static void RunChaosKeyStorm()
    {
        Console.WriteLine("[chaos] 1,000,000 key events (dual-device, wrap, UAC drops, passphrase, F24)");

        KeyFilter filter = new KeyFilter();
        bool locked = true;
        uint time = 1000;
        uint random = 0x51ED270B;
        long events = 0;
        int toggleCount = 0;
        int leaks = 0;

        int[] pool = new int[]
        {
            0x41, 0x42, 0x43, 0x44, 0x45, 0x46, 0x47, 0x48, 0x49, 0x4A, 0x4B, 0x4C, 0x4D,
            0x4E, 0x4F, 0x50, 0x51, 0x52, 0x53, 0x54, 0x55, 0x56, 0x57, 0x58, 0x59, 0x5A,
            0x30, 0x31, 0x32, 0x33, 0x34, 0x35, 0x36, 0x37, 0x38, 0x39,
            0xA0, 0xA1, 0xA2, 0xA3, 0xA4, 0xA5, 0x5B, 0x5C,
            0x0D, 0x20, 0x09, 0x25, 0x26, 0x27, 0x28, 0x87
        };

        long heapBefore = GC.GetTotalMemory(false);
        Stopwatch watch = Stopwatch.StartNew();

        while (events < ChaosEvents)
        {
            random = unchecked(random * 1664525u + 1013904223u);

            int kind = (int)(random % 4u);
            LockPolicy.LockScope scope = (LockPolicy.LockScope)((random >> 3) % 3u);
            int vk = pool[(int)((random >> 8) % (uint)pool.Length)];
            bool isUp = ((random >> 16) & 1u) != 0;

            time = unchecked(time + 1u + ((random >> 20) % 40u));
            if (events % 100000 == 99990)
                time = uint.MaxValue - 30u; // 周期性跨越 49.7 天回绕

            int action = filter.Process(vk, 0, isUp, time, locked,
                (LockPolicy.RawKeyboardKind)kind, scope);

            if (action == KeyFilter.ToggleLock)
            {
                locked = !locked;
                toggleCount++;
            }
            else if (action == KeyFilter.Pass && !isUp && locked
                && LockPolicy.ShouldBlock((LockPolicy.RawKeyboardKind)kind, scope))
            {
                leaks++;
            }

            events++;

            // 周期性强制 Ctrl+Alt+U（两块键盘交叉：Ctrl/Alt 外接、U 内置）。
            if (events % 5000 == 0)
            {
                locked = ForceHotkey(filter, locked, ref time, ref toggleCount);
                events += 6;
            }

            // 锁定时周期性完整输入 unlock 盲打口令。
            if (events % 12000 == 0)
            {
                locked = ForcePassphrase(filter, locked, ref time, ref toggleCount);
                events += 12;
            }

            // 周期性穿插 VK_F24 心跳探针。
            if (events % 20000 == 0)
            {
                filter.Process(0x87, 0, false, unchecked(time += 5), locked,
                    LockPolicy.RawKeyboardKind.BuiltIn, LockPolicy.LockScope.AllKeyboards);
                filter.Process(0x87, 0, true, unchecked(time += 5), locked,
                    LockPolicy.RawKeyboardKind.BuiltIn, LockPolicy.LockScope.AllKeyboards);
                events += 2;
            }
        }

        watch.Stop();
        long heapAfter = GC.GetTotalMemory(false);

        // 收尾：对 4 条设备通道的所有虚拟键各发一次 KEYUP，清空所有在途配对记录。
        for (int lane = 0; lane < 4; lane++)
        {
            LockPolicy.RawKeyboardKind kind = (LockPolicy.RawKeyboardKind)lane;
            for (int vk = 0; vk < 256; vk++)
            {
                time = unchecked(time + 5u);
                filter.Process(vk, 0, true, time, locked, kind, LockPolicy.LockScope.AllKeyboards);
            }
        }

        double nsPerEvent = watch.Elapsed.TotalMilliseconds * 1000000.0 / ChaosEvents;
        Console.WriteLine("  events=" + events
            + " toggles=" + toggleCount
            + " ns/event=" + nsPerEvent.ToString("0.0")
            + " heap_delta_kb=" + ((heapAfter - heapBefore) / 1024));
        Console.WriteLine("  residual held/passed/swallowed=" + filter.HeldCount + "/"
            + filter.PassedCount + "/" + filter.SwallowedCount);

        Check(leaks == 0, "locked target channel leaked " + leaks + " KEYDOWN(s)");
        Check(filter.HeldCount == 0, "held bits must be 0 after releasing all keys");
        Check(filter.PassedCount == 0, "passed bits must be 0 after releasing all keys");
        Check(filter.SwallowedCount == 0, "swallowed bits must be 0 after releasing all keys");
        Check(toggleCount > 1000, "hotkey/passphrase should toggle many times, got " + toggleCount);
        Check(nsPerEvent < 1000.0, "average event cost must be < 1us, got " + nsPerEvent.ToString("0.0") + "ns");
        Check(heapAfter - heapBefore < 1024 * 1024, "1M-event storm must not grow managed heap by 1MB");
    }

    private static bool ForceHotkey(KeyFilter filter, bool locked, ref uint time, ref int toggleCount)
    {
        filter.ResetHeld();
        LockPolicy.RawKeyboardKind external = LockPolicy.RawKeyboardKind.External;
        LockPolicy.RawKeyboardKind builtIn = LockPolicy.RawKeyboardKind.BuiltIn;
        LockPolicy.LockScope scope = LockPolicy.LockScope.BuiltInOnly;

        time = unchecked(time + 10u);
        filter.Process(0xA2, 0, false, time, locked, external, scope); // LCtrl @ external
        time = unchecked(time + 10u);
        filter.Process(0xA4, 0, false, time, locked, external, scope); // LAlt @ external
        time = unchecked(time + 10u);
        int action = filter.Process(0x55, 0, false, time, locked, builtIn, scope); // U @ built-in
        time = unchecked(time + 10u);
        filter.Process(0x55, 0, true, time, locked, builtIn, scope);
        time = unchecked(time + 10u);
        filter.Process(0xA4, 0, true, time, locked, external, scope);
        time = unchecked(time + 10u);
        filter.Process(0xA2, 0, true, time, locked, external, scope);

        if (action == KeyFilter.ToggleLock)
        {
            toggleCount++;
            return !locked;
        }
        return locked;
    }

    private static bool ForcePassphrase(KeyFilter filter, bool locked, ref uint time, ref int toggleCount)
    {
        if (!locked)
            return locked;

        filter.ResetHeld();
        int[] keys = { 0x55, 0x4E, 0x4C, 0x4F, 0x43, 0x4B }; // u n l o c k
        bool unlocked = false;
        for (int i = 0; i < keys.Length; i++)
        {
            time = unchecked(time + 20u);
            int action = filter.Process(keys[i], 0, false, time, true,
                LockPolicy.RawKeyboardKind.BuiltIn, LockPolicy.LockScope.AllKeyboards);
            time = unchecked(time + 20u);
            filter.Process(keys[i], 0, true, time, true,
                LockPolicy.RawKeyboardKind.BuiltIn, LockPolicy.LockScope.AllKeyboards);

            if (action == KeyFilter.ToggleLock && i == keys.Length - 1)
            {
                unlocked = true;
                toggleCount++;
            }
        }
        return unlocked ? false : true;
    }

    // ---------------------------------------------------------------------
    // 第二层：UI / 120fps 动画暴力折腾
    // ---------------------------------------------------------------------
    private static void RunUiChaos()
    {
        Console.WriteLine("[ui] 5,000 switches + 10,000 frames + 500 hide/show & DPI jumps");

        Form host;
        IntPtr hwnd;
        AluOsdFonts fonts;
        CreateLayeredHost(out host, out hwnd, out fonts);

        Size panelSize = new Size(400, 264);
        AluPanelRenderer renderer = new AluPanelRenderer();
        Bitmap bitmap = new Bitmap(800, 528, PixelFormat.Format32bppPArgb);
        Graphics graphics = Graphics.FromImage(bitmap);
        AluLayeredSurface surface = new AluLayeredSurface();
        double[] samples = new double[UiFrames];
        AluOsdModel osdModel = new AluOsdModel();
        osdModel.Locked = true;
        osdModel.HookAvailable = true;
        osdModel.ScopeLabel = "仅锁内置";

        try
        {
            graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            renderer.State = AluPanelState.Unlocked;

            for (int i = 0; i < UiSwitchCycles; i++)
            {
                renderer.State = (AluPanelState)(i % 3);
                renderer.SliderPosition = (i % 100) / 99f;
                renderer.HoverMain = (i % 20) / 19f;
                renderer.PressMain = (i % 10) / 9f;
                renderer.Draw(graphics, panelSize, new Rectangle(Point.Empty, panelSize));
            }

            Stopwatch frameWatch = Stopwatch.StartNew();
            for (int i = 0; i < UiFrames; i++)
            {
                renderer.State = (i % 1000) < 500 ? AluPanelState.Locked : AluPanelState.Unlocked;
                renderer.Scope = (i % 2) == 0 ? LockPolicy.LockScope.BuiltInOnly : LockPolicy.LockScope.AllKeyboards;
                renderer.SliderPosition = (i % 120) / 119f;
                renderer.HoverMain = (i % 40) / 39f;
                renderer.PressMain = (i % 15) / 14f;
                renderer.LedBreath = (i % 100) / 99f;

                frameWatch.Restart();
                renderer.Draw(graphics, panelSize, new Rectangle(Point.Empty, panelSize));
                frameWatch.Stop();
                samples[i] = frameWatch.Elapsed.TotalMilliseconds;
            }

            Size[] sizes = { new Size(400, 264), new Size(500, 330), new Size(600, 396), new Size(800, 528) };
            for (int i = 0; i < UiHideShowCycles; i++)
            {
                Size size = sizes[i % sizes.Length];
                renderer.ReleaseStaticCache(); // 模拟隐藏入托盘释放静态底图
                renderer.Draw(graphics, size, new Rectangle(Point.Empty, size));
            }

            Size osdSize = AluOsdPainter.BitmapSize(true, 1f);
            Check(surface.EnsureSize(osdSize.Width, osdSize.Height), "OSD layered surface EnsureSize failed");
            for (int i = 0; i < 500; i++)
            {
                surface.Clear();
                osdModel.LedBreath = (i % 100) / 99f;
                AluOsdPainter.Draw(surface.Graphics, true, osdModel, 1f, fonts);
                surface.Update(hwnd, 0, 0, 220);
            }

            double avg, p95, p99, max;
            Stats(samples, out avg, out p95, out p99, out max);
            Console.WriteLine("  frames avg=" + avg.ToString("0.000") + "ms p95=" + p95.ToString("0.000")
                + "ms p99=" + p99.ToString("0.000") + "ms max=" + max.ToString("0.000") + "ms");
            Check(p95 <= 4.0, "UI chaos p95 must be <= 4.0ms, got " + p95.ToString("0.000") + "ms");
        }
        finally
        {
            renderer.Dispose();
            graphics.Dispose();
            bitmap.Dispose();
            surface.Dispose();
            fonts.Dispose();
            host.Dispose();
        }
    }

    // ---------------------------------------------------------------------
    // 第三层：7 天等效加速长稳压测
    // ---------------------------------------------------------------------
    private static void RunSoak7Days()
    {
        Console.WriteLine("[soak] 7-day accelerated soak (168h equivalent)");

        Form host;
        IntPtr hwnd;
        AluOsdFonts fonts;
        CreateLayeredHost(out host, out hwnd, out fonts);

        Size panelSize = new Size(400, 264);
        AluPanelRenderer renderer = new AluPanelRenderer();
        Bitmap bitmap = new Bitmap(panelSize.Width, panelSize.Height, PixelFormat.Format32bppPArgb);
        Graphics graphics = Graphics.FromImage(bitmap);
        AluLayeredSurface surface = new AluLayeredSurface();
        AluOsdModel osdModel = new AluOsdModel();
        osdModel.Locked = true;
        osdModel.HookAvailable = true;
        osdModel.ScopeLabel = "仅锁内置";
        Size osdSize = AluOsdPainter.BitmapSize(false, 1f);

        double[] frameSamples = new double[SoakFramesPerDay * 7];
        int frameIndex = 0;
        KeyFilter lockFilter = new KeyFilter();
        bool locked = false;
        uint time = 1000;
        int lockToggles = 0;
        int probeFaults = 0;
        int probes = 0;
        ProbeWatchdog watchdog = new ProbeWatchdog();
        int probeNow = 1000;

        Metrics baseline;
        Metrics[] days = new Metrics[7];

        try
        {
            Check(surface.EnsureSize(osdSize.Width, osdSize.Height), "soak OSD surface EnsureSize failed");

            // 预热：让 JIT、GDI+ 字体/画刷缓存、设备枚举与静态缓存先分配完毕。
            renderer.State = AluPanelState.Locked;
            renderer.Draw(graphics, panelSize, new Rectangle(Point.Empty, panelSize));
            surface.Clear();
            AluOsdPainter.Draw(surface.Graphics, false, osdModel, 1f, fonts);
            surface.Update(hwnd, 0, 0, 220);
            RawDeviceManager.Refresh();
            baseline = Sample("Baseline");

            Stopwatch total = Stopwatch.StartNew();
            Stopwatch frameWatch = Stopwatch.StartNew();

            for (int day = 0; day < 7; day++)
            {
                // 20,160 次 VK_F24 自检（含 1/40 模拟钩子被摘除→自愈判定）
                for (int i = 0; i < SoakProbesPerDay; i++)
                {
                    probeNow += 50;
                    if (!watchdog.OnProbeSent(probeNow))
                    {
                        failures++;
                        Console.WriteLine("  FAIL: probe watchdog refused send at " + probeNow);
                    }
                    probes++;

                    if (i % 40 == 0)
                    {
                        if (watchdog.Evaluate(probeNow + ProbeWatchdog.AckTimeoutMs))
                            probeFaults++;
                    }
                    else
                    {
                        watchdog.OnProbeAck();
                    }
                }

                // 1,400 次锁/解切换（跨设备热键）+ 对应面板 UI 状态切换
                for (int i = 0; i < SoakLockCyclesPerDay; i++)
                {
                    locked = ForceHotkey(lockFilter, locked, ref time, ref lockToggles);
                    renderer.State = locked ? AluPanelState.Locked : AluPanelState.Unlocked;
                    renderer.SliderPosition = locked ? 1f : 0f;
                    renderer.Draw(graphics, panelSize, new Rectangle(Point.Empty, panelSize));
                }

                // 1,400 次 OSD 分层窗口 DIB 创建 / UpdateLayeredWindow 全链路（迷你/展开交替重建表面）
                for (int i = 0; i < SoakOsdPerDay; i++)
                {
                    bool miniCycle = (i & 3) == 0;
                    Size cycleSize = AluOsdPainter.BitmapSize(miniCycle, 1f);
                    if (!surface.EnsureSize(cycleSize.Width, cycleSize.Height))
                    {
                        failures++;
                        Console.WriteLine("  FAIL: OSD surface resize failed");
                    }
                    surface.Clear();
                    osdModel.HoverButton = (i & 1) == 0;
                    osdModel.LedBreath = (i % 100) / 99f;
                    AluOsdPainter.Draw(surface.Graphics, miniCycle, osdModel, 1f, fonts);
                    surface.Update(hwnd, i & 7, i & 3, 220);
                }

                // 210 次睡眠唤醒 / 锁屏清理 / 热插拔设备刷新
                for (int i = 0; i < SoakSleepHotplugPerDay; i++)
                {
                    lockFilter.ResetHeld();
                    RawDeviceManager.Refresh();
                }

                // 210 次托盘隐身释放静态缓存 + 首帧重建
                for (int i = 0; i < SoakTrayPerDay; i++)
                {
                    renderer.ReleaseStaticCache();
                    renderer.State = (i & 1) == 0 ? AluPanelState.Locked : AluPanelState.Unlocked;
                    renderer.SliderPosition = (i & 1) == 0 ? 1f : 0f;
                    renderer.Draw(graphics, panelSize, new Rectangle(Point.Empty, panelSize));
                }

                // 100,000+ 帧间歇 120fps 绘制
                int framesThisDay = day == 6
                    ? SoakFramesPerDay - 2
                    : SoakFramesPerDay;
                for (int i = 0; i < framesThisDay; i++)
                {
                    if ((i & 511) == 0)
                        renderer.State = (i & 512) == 0 ? AluPanelState.Locked : AluPanelState.Unlocked;
                    renderer.Scope = (i & 1) == 0 ? LockPolicy.LockScope.BuiltInOnly : LockPolicy.LockScope.AllKeyboards;
                    renderer.SliderPosition = (i % 120) / 119f;
                    renderer.HoverMain = (i % 40) / 39f;
                    renderer.PressMain = (i % 15) / 14f;
                    renderer.LedBreath = (i % 100) / 99f;

                    frameWatch.Restart();
                    renderer.Draw(graphics, panelSize, new Rectangle(Point.Empty, panelSize));
                    frameWatch.Stop();
                    if (frameIndex < frameSamples.Length)
                        frameSamples[frameIndex++] = frameWatch.Elapsed.TotalMilliseconds;
                }

                days[day] = Sample("Day " + (day + 1));
                Console.WriteLine("  Day " + (day + 1) + ": gdi=" + days[day].Gdi
                    + " user=" + days[day].User
                    + " handles=" + days[day].Handles
                    + " heap=" + days[day].HeapMb.ToString("0.00")
                    + "MB private=" + days[day].PrivateMb.ToString("0.00") + "MB");
            }

            total.Stop();

            double avg, p95, p99, max;
            Stats(frameSamples, out avg, out p95, out p99, out max);

            int gdiDelta = unchecked((int)(days[6].Gdi - baseline.Gdi));
            int userDelta = unchecked((int)(days[6].User - baseline.User));
            double heapGrowth = PercentGrowth(days[0].HeapMb, days[6].HeapMb);
            double privateDrift = PercentGrowth(days[0].PrivateMb, days[6].PrivateMb);

            Console.WriteLine("  workload: probes=" + probes + " faults=" + probeFaults
                + " lock_toggles=" + lockToggles + " frames=" + frameIndex
                + " elapsed=" + total.Elapsed.TotalSeconds.ToString("0.0") + "s");
            Console.WriteLine("  frame avg=" + avg.ToString("0.000") + "ms p95=" + p95.ToString("0.000")
                + "ms p99=" + p99.ToString("0.000") + "ms max=" + max.ToString("0.000") + "ms");
            Console.WriteLine("  gates: gdi_delta=" + gdiDelta + " user_delta=" + userDelta
                + " heap_growth=" + heapGrowth.ToString("0.00") + "%"
                + " private_drift=" + privateDrift.ToString("0.00") + "%");

            Check(probes == 20160, "soak must run 20,160 probes, got " + probes);
            Check(probeFaults == 504, "soak must detect 504 simulated hook losses, got " + probeFaults);
            Check(lockToggles == 1400, "soak must run 1,400 lock toggles, got " + lockToggles);
            Check(frameIndex >= 100000, "soak must render >=100,000 frames, got " + frameIndex);
            Check(gdiDelta == 0, "GDI net growth must be 0, got " + gdiDelta);
            Check(userDelta == 0, "USER net growth must be 0, got " + userDelta);
            Check(heapGrowth < 2.0, "managed heap growth Day1->Day7 must be < 2%, got " + heapGrowth.ToString("0.00") + "%");
            Check(privateDrift < 5.0, "private memory drift Day1->Day7 must be < 5%, got " + privateDrift.ToString("0.00") + "%");
            Check(p95 <= 4.0, "soak frame p95 must be <= 4.0ms, got " + p95.ToString("0.000") + "ms");
        }
        finally
        {
            renderer.Dispose();
            graphics.Dispose();
            bitmap.Dispose();
            surface.Dispose();
            fonts.Dispose();
            host.Dispose();
        }
    }

    // ---------------------------------------------------------------------
    // 工具
    // ---------------------------------------------------------------------
    private static void CreateLayeredHost(out Form host, out IntPtr hwnd, out AluOsdFonts fonts)
    {
        host = new Form();
        host.FormBorderStyle = FormBorderStyle.None;
        host.ShowInTaskbar = false;
        hwnd = host.Handle;
        SetWindowLong(hwnd, GWL_EXSTYLE,
            GetWindowLong(hwnd, GWL_EXSTYLE) | WS_EX_LAYERED | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE);
        fonts = new AluOsdFonts(1f);
    }

    private static Metrics Sample(string name)
    {
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();

        heldProcess.Refresh();
        Metrics sample = new Metrics();
        sample.Name = name;
        sample.Gdi = GetGuiResources(heldProcess.Handle, GR_GDIOBJECTS);
        sample.User = GetGuiResources(heldProcess.Handle, GR_USEROBJECTS);
        sample.Handles = heldProcess.HandleCount;
        sample.HeapMb = GC.GetTotalMemory(true) / 1048576.0;
        sample.PrivateMb = heldProcess.PrivateMemorySize64 / 1048576.0;
        return sample;
    }

    private static double PercentGrowth(double from, double to)
    {
        if (from <= 0.0)
            return 0.0;
        return (to - from) / from * 100.0;
    }

    private static void Stats(double[] samples, out double avg, out double p95, out double p99, out double max)
    {
        double sum = 0;
        max = 0;
        for (int i = 0; i < samples.Length; i++)
        {
            sum += samples[i];
            if (samples[i] > max)
                max = samples[i];
        }
        avg = sum / samples.Length;

        double[] sorted = (double[])samples.Clone();
        Array.Sort(sorted);
        p95 = sorted[Math.Min(sorted.Length - 1, (int)(sorted.Length * 0.95))];
        p99 = sorted[Math.Min(sorted.Length - 1, (int)(sorted.Length * 0.99))];
    }

    private static void Check(bool ok, string message)
    {
        if (!ok)
        {
            failures++;
            Console.WriteLine("  FAIL: " + message);
        }
    }
}
