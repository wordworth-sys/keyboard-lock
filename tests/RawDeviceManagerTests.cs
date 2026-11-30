// RawDeviceManager 设备分类 / 拓扑策略 / Raw Input 环形队列测试。
// 纯函数 + 内存队列，不枚举真实设备、不安装任何钩子。
using System;
using System.Collections.Generic;

internal static class RawDeviceManagerTests
{
    private static int failures;

    private static void Main(string[] args)
    {
        if (args != null && args.Length > 0 && args[0] == "--live")
        {
            DumpLiveTopology();
            return;
        }

        var tests = new List<KeyValuePair<string, Action>>
        {
            Case("R1 PS/2 笔记本键盘 ACPI\\PNP0303 归类 BuiltIn", TestPs2Acpi),
            Case("R2 i8042prt 驱动与 PNP03xx 变体归类 BuiltIn", TestI8042AndPnp03Variants),
            Case("R3 现代 I2C HID（MSFT0001 + ACPI 祖先）归类 BuiltIn", TestI2cMsft),
            Case("R4 HID\\INT / HID\\ITE / HID\\SYNA 内置键盘归类 BuiltIn", TestVendorBuiltInHid),
            Case("R5 标准 USB 机械键盘（USB 祖先优先于 ACPI 根桥）归类 External", TestUsbMechanical),
            Case("R6 复合多媒体 USB 键盘 MI_00 / MI_01 归类 External", TestUsbComposite),
            Case("R7 传统蓝牙 BTHENUM 键盘归类 External", TestBluetoothClassic),
            Case("R8 低功耗蓝牙 BTHLEDEVICE 键盘归类 External", TestBluetoothLe),
            Case("R9 远程桌面 ROOT\\RDP_KBD 归类 Virtual", TestRemoteDesktop),
            Case("R10 VID_0000 虚拟键盘归类 Virtual", TestVirtualVid0000),
            Case("R11 异常路径/空祖先链不崩溃，未知设备安全回退 Unknown", TestUnknownFallback),
            Case("R12 接口路径规范化为 Device Instance ID", TestNormalizePath),
            Case("R13 Auto：仅内置 -> AllKeyboards；内置+外接 -> BuiltInOnly；仅外接 -> AllKeyboards", TestAutoScope),
            Case("R14 显式模式 BuiltInOnly / AllKeyboards / ExternalOnly 解析正确", TestExplicitScope),
            Case("R15 分流判定：BuiltInOnly 放行外接/虚拟/未知，ExternalOnly 反之", TestShouldBlockMatrix),
            Case("R16 外接键盘热插拔改变 Auto 生效范围（插上→仅锁内置，拔掉→全锁）", TestHotplugAutoTransition),
            Case("R17 环形队列 40ms 窗口内精确匹配，窗口外不匹配", TestRingWindow),
            Case("R18 环形队列区分 KEYDOWN / KEYUP", TestRingUpDown),
            Case("R19 同一扫描码多条记录时返回最新一条", TestRingNewestWins),
            Case("R20 IME 改写 vk 为 0xE5 时退化为扫描码匹配", TestRingImeFallback),
            Case("R21 环形队列容量 32，旧事件被覆盖后不再命中", TestRingCapacity),
            Case("R22 49.7 天时间戳回绕下 40ms 匹配仍正确", TestRingTickWrap),
            Case("R23 Clear 后队列为空", TestRingClear),
            Case("R24 Raw Input 时间戳比 now 晚 1~20ms 仍能匹配", TestRingNegativeSkew),
            Case("R25 49.7 天回绕下正负偏移 ±40ms 边界", TestRingSignedWrap),
        };

        foreach (var t in tests)
        {
            int before = failures;
            t.Value();
            Console.WriteLine((failures == before ? "  ok   " : "  FAIL ") + t.Key);
        }

        Console.WriteLine(failures == 0
            ? "\nAll " + tests.Count + " raw-device tests passed."
            : "\n" + failures + " raw-device assertion(s) failed.");
        Environment.Exit(failures == 0 ? 0 : 1);
    }

    private static void TestPs2Acpi()
    {
        LockPolicy.RawKeyboardKind kind = Classify(
            @"\\?\ACPI#PNP0303#4&1a2b3c&0#{884b96c3-26f0-4cf0-9a3b-1e2d3c4b5a69}",
            @"ACPI\PNP0303\4&1a2b3c&0");
        Check(kind == LockPolicy.RawKeyboardKind.BuiltIn, "PS/2 ACPI keyboard should be BuiltIn, got " + kind);
    }

    private static void TestI8042AndPnp03Variants()
    {
        Check(Classify(@"\\?\ACPI#PNP0303#1#{x}", @"ACPI\PNP0303\1") == LockPolicy.RawKeyboardKind.BuiltIn, "PNP0303");
        Check(Classify(@"\\?\ACPI#PNP0300#1#{x}", @"ACPI\PNP0300\1") == LockPolicy.RawKeyboardKind.BuiltIn, "PNP0300");
        Check(Classify(@"ACPI\PNP0303\i8042prt", new string[0]) == LockPolicy.RawKeyboardKind.BuiltIn, "i8042prt");
    }

    private static void TestI2cMsft()
    {
        LockPolicy.RawKeyboardKind kind = Classify(
            @"\\?\HID#MSFT0001#1&2&3&0#{884b96c3-26f0-4cf0-9a3b-1e2d3c4b5a69}",
            @"ACPI\PNP0C09\1", @"ACPI\PNP0A08\0");
        Check(kind == LockPolicy.RawKeyboardKind.BuiltIn, "MSFT0001 I2C keyboard should be BuiltIn, got " + kind);
    }

    private static void TestVendorBuiltInHid()
    {
        Check(Classify(@"HID\INT33D5\1", new[] { @"ACPI\INT33D5\1" }) == LockPolicy.RawKeyboardKind.BuiltIn, "INT33D5");
        Check(Classify(@"HID\ITE8853\1", new[] { @"ACPI\PNP0C09\1" }) == LockPolicy.RawKeyboardKind.BuiltIn, "ITE8853");
        Check(Classify(@"HID\SYNA2393\1", new[] { @"ACPI\PNP0C09\1" }) == LockPolicy.RawKeyboardKind.BuiltIn, "SYNA2393");
        Check(Classify(@"HID\ELAN0001\1", new[] { @"ACPI\ELAN0001\1" }) == LockPolicy.RawKeyboardKind.BuiltIn, "ELAN");
    }

    private static void TestUsbMechanical()
    {
        LockPolicy.RawKeyboardKind kind = Classify(
            @"\\?\HID#VID_046D&PID_C332&MI_00#7&1f2e3d4c&0&0000#{884b96c3-26f0-4cf0-9a3b-1e2d3c4b5a69}",
            @"USB\VID_046D&PID_C332\5&2a3b", @"PCI\VEN_8086&DEV_A36D\3&11583639&0&E0", @"ACPI\PNP0A08\0");
        Check(kind == LockPolicy.RawKeyboardKind.External, "USB keyboard must not be fooled by ACPI ancestor, got " + kind);
    }

    private static void TestUsbComposite()
    {
        Check(Classify(@"HID\VID_046D&PID_C332&MI_00\7&1", new[] { @"USB\VID_046D&PID_C332\5&2" }) == LockPolicy.RawKeyboardKind.External, "MI_00");
        Check(Classify(@"HID\VID_046D&PID_C332&MI_01\7&1", new[] { @"USB\VID_046D&PID_C332\5&2" }) == LockPolicy.RawKeyboardKind.External, "MI_01");
    }

    private static void TestBluetoothClassic()
    {
        Check(Classify(@"HID\VID_045E&PID_0001\1", new[] { @"BTHENUM\{00001124-0000-1000-8000-00805F9B34FB}_VID&0002045E\8" })
            == LockPolicy.RawKeyboardKind.External, "BTHENUM keyboard");
    }

    private static void TestBluetoothLe()
    {
        Check(Classify(@"HID\VID_05AC&PID_0220\1", new[] { @"BTHLEDEVICE\{00001812-0000-1000-8000-00805F9B34FB}\8" })
            == LockPolicy.RawKeyboardKind.External, "BTHLEDEVICE keyboard");
    }

    private static void TestRemoteDesktop()
    {
        Check(Classify(@"ROOT\RDP_KBD\0000", new[] { @"ROOT\RDP_KBD\0000" }) == LockPolicy.RawKeyboardKind.Virtual, "RDP keyboard");
    }

    private static void TestVirtualVid0000()
    {
        Check(Classify(@"HID\VID_0000&PID_0000\1", new string[0]) == LockPolicy.RawKeyboardKind.Virtual, "VID_0000");
    }

    private static void TestUnknownFallback()
    {
        Check(Classify(null, null) == LockPolicy.RawKeyboardKind.Unknown, "null input");
        Check(Classify(string.Empty, new string[0]) == LockPolicy.RawKeyboardKind.Unknown, "empty input");
        Check(Classify(@"SOMEBUS\FOO\BAR", new[] { null, string.Empty }) == LockPolicy.RawKeyboardKind.Unknown, "garbage path");
        Check(Classify(@"HID\VID_1234&PID_5678\1", null) == LockPolicy.RawKeyboardKind.External, "bare HID VID fallback -> External");
    }

    private static void TestNormalizePath()
    {
        string id = RawDeviceManager.NormalizeDevicePath(
            @"\\?\ACPI#PNP0303#4&1a2b3c&0#{884b96c3-26f0-4cf0-9a3b-1e2d3c4b5a69}");
        Check(id == @"ACPI\PNP0303\4&1a2b3c&0", "normalized id, got '" + id + "'");

        string usb = RawDeviceManager.NormalizeDevicePath(
            @"\\?\HID#VID_046D&PID_C332&MI_00#7&1234&0&0000#{884b96c3-26f0-4cf0-9a3b-1e2d3c4b5a69}");
        Check(usb == @"HID\VID_046D&PID_C332&MI_00\7&1234&0&0000", "normalized usb id, got '" + usb + "'");

        Check(RawDeviceManager.NormalizeDevicePath(@"ROOT\RDP_KBD\0000") == @"ROOT\RDP_KBD\0000", "already normalized");
        Check(RawDeviceManager.NormalizeDevicePath(null) == string.Empty, "null -> empty");
    }

    private static void TestAutoScope()
    {
        Check(LockPolicy.ResolveScope(LockPolicy.LockMode.Auto, true, false) == LockPolicy.LockScope.AllKeyboards, "builtin only -> all");
        Check(LockPolicy.ResolveScope(LockPolicy.LockMode.Auto, true, true) == LockPolicy.LockScope.BuiltInOnly, "builtin+external -> builtin only");
        Check(LockPolicy.ResolveScope(LockPolicy.LockMode.Auto, false, true) == LockPolicy.LockScope.AllKeyboards, "external only -> all");
        Check(LockPolicy.ResolveScope(LockPolicy.LockMode.Auto, false, false) == LockPolicy.LockScope.AllKeyboards, "none -> all (safe)");
    }

    private static void TestExplicitScope()
    {
        Check(LockPolicy.ResolveScope(LockPolicy.LockMode.BuiltInOnly, false, true) == LockPolicy.LockScope.BuiltInOnly, "explicit builtin");
        Check(LockPolicy.ResolveScope(LockPolicy.LockMode.AllKeyboards, true, true) == LockPolicy.LockScope.AllKeyboards, "explicit all");
        Check(LockPolicy.ResolveScope(LockPolicy.LockMode.ExternalOnly, true, false) == LockPolicy.LockScope.ExternalOnly, "explicit external");
    }

    private static void TestShouldBlockMatrix()
    {
        Check(LockPolicy.ShouldBlock(LockPolicy.RawKeyboardKind.BuiltIn, LockPolicy.LockScope.BuiltInOnly), "builtin blocked");
        Check(!LockPolicy.ShouldBlock(LockPolicy.RawKeyboardKind.External, LockPolicy.LockScope.BuiltInOnly), "external passed");
        Check(!LockPolicy.ShouldBlock(LockPolicy.RawKeyboardKind.Virtual, LockPolicy.LockScope.BuiltInOnly), "virtual passed");
        Check(!LockPolicy.ShouldBlock(LockPolicy.RawKeyboardKind.Unknown, LockPolicy.LockScope.BuiltInOnly), "unknown passed");

        Check(!LockPolicy.ShouldBlock(LockPolicy.RawKeyboardKind.BuiltIn, LockPolicy.LockScope.ExternalOnly), "builtin passed");
        Check(LockPolicy.ShouldBlock(LockPolicy.RawKeyboardKind.External, LockPolicy.LockScope.ExternalOnly), "external blocked");
        Check(LockPolicy.ShouldBlock(LockPolicy.RawKeyboardKind.Virtual, LockPolicy.LockScope.ExternalOnly), "virtual blocked");
        Check(LockPolicy.ShouldBlock(LockPolicy.RawKeyboardKind.Unknown, LockPolicy.LockScope.ExternalOnly), "unknown blocked");

        Check(LockPolicy.ShouldBlock(LockPolicy.RawKeyboardKind.BuiltIn, LockPolicy.LockScope.AllKeyboards), "all blocks builtin");
        Check(LockPolicy.ShouldBlock(LockPolicy.RawKeyboardKind.External, LockPolicy.LockScope.AllKeyboards), "all blocks external");
        Check(LockPolicy.ShouldBlock(LockPolicy.RawKeyboardKind.Unknown, LockPolicy.LockScope.AllKeyboards), "all blocks unknown");
    }

    private static void TestHotplugAutoTransition()
    {
        LockPolicy.LockMode mode = LockPolicy.LockMode.Auto;
        Check(LockPolicy.ResolveScope(mode, true, false) == LockPolicy.LockScope.AllKeyboards, "laptop alone -> all");
        Check(LockPolicy.ResolveScope(mode, true, true) == LockPolicy.LockScope.BuiltInOnly, "external plugged -> builtin only");
        Check(LockPolicy.ResolveScope(mode, true, false) == LockPolicy.LockScope.AllKeyboards, "external unplugged -> all");
    }

    private static void TestRingWindow()
    {
        RawEventRing ring = new RawEventRing();
        ring.Push(0x41, 0x1E, false, LockPolicy.RawKeyboardKind.BuiltIn, 1000);

        Check(ring.Find(0x41, 0x1E, false, 1000, 40) == LockPolicy.RawKeyboardKind.BuiltIn, "same tick");
        Check(ring.Find(0x41, 0x1E, false, 1040, 40) == LockPolicy.RawKeyboardKind.BuiltIn, "40ms boundary");
        Check(ring.Find(0x41, 0x1E, false, 1041, 40) == LockPolicy.RawKeyboardKind.Unknown, "41ms outside window");
        Check(ring.Find(0x42, 0x1E, false, 1000, 40) == LockPolicy.RawKeyboardKind.Unknown, "vk mismatch");
        Check(ring.Find(0x41, 0x1F, false, 1000, 40) == LockPolicy.RawKeyboardKind.Unknown, "scan mismatch");
    }

    private static void TestRingUpDown()
    {
        RawEventRing ring = new RawEventRing();
        ring.Push(0x41, 0x1E, false, LockPolicy.RawKeyboardKind.BuiltIn, 500);
        Check(ring.Find(0x41, 0x1E, true, 500, 40) == LockPolicy.RawKeyboardKind.Unknown, "down must not match up");
        ring.Push(0x41, 0x1E, true, LockPolicy.RawKeyboardKind.External, 510);
        Check(ring.Find(0x41, 0x1E, true, 510, 40) == LockPolicy.RawKeyboardKind.External, "up matches up");
    }

    private static void TestRingNewestWins()
    {
        RawEventRing ring = new RawEventRing();
        ring.Push(0x41, 0x1E, false, LockPolicy.RawKeyboardKind.BuiltIn, 1000);
        ring.Push(0x41, 0x1E, false, LockPolicy.RawKeyboardKind.External, 1010);
        Check(ring.Find(0x41, 0x1E, false, 1010, 40) == LockPolicy.RawKeyboardKind.External, "newest wins");
    }

    private static void TestRingImeFallback()
    {
        RawEventRing ring = new RawEventRing();
        ring.Push(0x41, 0x1E, false, LockPolicy.RawKeyboardKind.BuiltIn, 1000);
        Check(ring.Find(0xE5, 0x1E, false, 1000, 40) == LockPolicy.RawKeyboardKind.BuiltIn, "VK_PROCESSKEY scan fallback");
    }

    private static void TestRingCapacity()
    {
        RawEventRing ring = new RawEventRing();
        for (int i = 0; i < RawEventRing.Capacity; i++)
            ring.Push(0x41 + i, 0x10 + i, false, LockPolicy.RawKeyboardKind.BuiltIn, 1000);

        Check(ring.Find(0x41, 0x10, false, 1000, 40) == LockPolicy.RawKeyboardKind.BuiltIn, "first retained");

        ring.Push(0x60, 0x20, false, LockPolicy.RawKeyboardKind.External, 1000);
        Check(ring.Find(0x41, 0x10, false, 1000, 40) == LockPolicy.RawKeyboardKind.Unknown, "oldest evicted at capacity+1");
        Check(ring.Find(0x60, 0x20, false, 1000, 40) == LockPolicy.RawKeyboardKind.External, "newest retained");
    }

    private static void TestRingTickWrap()
    {
        RawEventRing ring = new RawEventRing();
        ring.Push(0x41, 0x1E, false, LockPolicy.RawKeyboardKind.External, uint.MaxValue - 10);
        Check(ring.Find(0x41, 0x1E, false, 20, 40) == LockPolicy.RawKeyboardKind.External, "wrap age = 31ms");
        Check(ring.Find(0x41, 0x1E, false, 40, 40) == LockPolicy.RawKeyboardKind.Unknown, "wrap age = 51ms");
    }

    private static void TestRingNegativeSkew()
    {
        RawEventRing ring = new RawEventRing();
        ring.Push(0x41, 0x1E, false, LockPolicy.RawKeyboardKind.BuiltIn, 1001);
        Check(ring.Find(0x41, 0x1E, false, 1000, 40) == LockPolicy.RawKeyboardKind.BuiltIn,
            "raw event 1ms later than hook must still match");

        ring.Clear();
        ring.Push(0x41, 0x1E, false, LockPolicy.RawKeyboardKind.BuiltIn, 1005);
        Check(ring.Find(0x41, 0x1E, false, 1000, 40) == LockPolicy.RawKeyboardKind.BuiltIn,
            "raw event 5ms later than hook must still match");

        ring.Clear();
        ring.Push(0x41, 0x1E, false, LockPolicy.RawKeyboardKind.External, 1020);
        Check(ring.Find(0x41, 0x1E, false, 1000, 40) == LockPolicy.RawKeyboardKind.External,
            "raw event 20ms later than hook must still match");

        ring.Clear();
        ring.Push(0x41, 0x1E, false, LockPolicy.RawKeyboardKind.External, 1041);
        Check(ring.Find(0x41, 0x1E, false, 1000, 40) == LockPolicy.RawKeyboardKind.Unknown,
            "raw event 41ms later must be outside the window");
    }

    private static void TestRingSignedWrap()
    {
        RawEventRing ring = new RawEventRing();
        ring.Push(0x41, 0x1E, false, LockPolicy.RawKeyboardKind.BuiltIn, 10);
        Check(ring.Find(0x41, 0x1E, false, uint.MaxValue - 5, 40) == LockPolicy.RawKeyboardKind.BuiltIn,
            "wrap: event 16ms in the future must match");

        ring.Clear();
        ring.Push(0x41, 0x1E, false, LockPolicy.RawKeyboardKind.BuiltIn, uint.MaxValue - 10);
        Check(ring.Find(0x41, 0x1E, false, 20, 40) == LockPolicy.RawKeyboardKind.BuiltIn,
            "wrap: event 31ms in the past must match");

        ring.Clear();
        ring.Push(0x41, 0x1E, false, LockPolicy.RawKeyboardKind.External, 100);
        Check(ring.Find(0x41, 0x1E, false, 60, 40) == LockPolicy.RawKeyboardKind.External,
            "negative 40ms boundary must match");
        Check(ring.Find(0x41, 0x1E, false, 59, 40) == LockPolicy.RawKeyboardKind.Unknown,
            "negative 41ms must be outside the window");
    }

    private static void TestRingClear()
    {
        RawEventRing ring = new RawEventRing();
        ring.Push(0x41, 0x1E, false, LockPolicy.RawKeyboardKind.BuiltIn, 1000);
        ring.Clear();
        Check(ring.Find(0x41, 0x1E, false, 1000, 40) == LockPolicy.RawKeyboardKind.Unknown, "cleared ring must be empty");
    }

    private static LockPolicy.RawKeyboardKind Classify(string raw, params string[] ancestors)
    {
        return RawDeviceManager.ClassifyDevice(raw, ancestors, 1, 1);
    }

    /// <summary>诊断入口：枚举本机真实键盘拓扑（只读查询，不装钩子、不拦截任何按键）。</summary>
    private static void DumpLiveTopology()
    {
        bool ok = RawDeviceManager.Refresh();
        Console.WriteLine("Refresh: " + ok);
        Console.WriteLine("BuiltIn=" + RawDeviceManager.BuiltInCount
            + " External=" + RawDeviceManager.ExternalCount
            + " Virtual=" + RawDeviceManager.VirtualCount
            + " Unknown=" + RawDeviceManager.UnknownCount);
        Console.WriteLine("Scope(Auto)=" + RawDeviceManager.ResolveEffectiveScope(LockPolicy.LockMode.Auto));

        RawDeviceManager.DeviceInfo[] devices = RawDeviceManager.GetSnapshot();
        for (int i = 0; i < devices.Length; i++)
        {
            Console.WriteLine("  [" + devices[i].Kind + "] " + devices[i].InstanceId
                + "  raw='" + devices[i].RawName + "'");
        }
    }

    private static void Check(bool ok, string message)
    {
        if (!ok)
        {
            failures++;
            Console.WriteLine("  FAIL: " + message);
        }
    }

    private static KeyValuePair<string, Action> Case(string name, Action body)
    {
        return new KeyValuePair<string, Action>(name, body);
    }
}
