// RawDeviceManager 设备分类 / 硬件 ID 归属 / 拓扑策略测试。
// 纯函数 + 内存快照，不枚举真实设备、不安装任何钩子。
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
            Case("R9 裸蓝牙 LE GATT 服务路径 HID\\{00001812-... 归类 External", TestBareBleGatt),
            Case("R10 远程桌面 ROOT\\RDP_KBD 归类 Virtual", TestRemoteDesktop),
            Case("R11 VID_0000 虚拟键盘归类 Virtual", TestVirtualVid0000),
            Case("R12 异常路径/空祖先链不崩溃，未知设备安全回退 Unknown", TestUnknownFallback),
            Case("R13 接口路径规范化为 Device Instance ID", TestNormalizePath),
            Case("R14 Auto：仅内置 -> AllKeyboards；内置+外接 -> BuiltInOnly；仅外接 -> AllKeyboards", TestAutoScope),
            Case("R15 显式模式 BuiltInOnly / AllKeyboards / ExternalOnly 解析正确", TestExplicitScope),
            Case("R16 分流判定：BuiltInOnly 放行外接/虚拟/未知，ExternalOnly 反之", TestShouldBlockMatrix),
            Case("R17 外接键盘热插拔改变 Auto 生效范围（插上→仅锁内置，拔掉→全锁）", TestHotplugAutoTransition),
            Case("R18 真机样本 ACPI\\HPQ8002 硬件 ID 通过快照前缀继承 BuiltIn", TestHardwareIdAcpiPrefix),
            Case("R19 复合 USB 硬件 ID 通过 VID/PID + MI 继承快照 External", TestHardwareIdUsbComposite),
            Case("R20 蓝牙 LE 硬件 ID 通过 GATT 服务 + VID/PID 继承快照 External", TestHardwareIdBle),
            Case("R21 无快照时硬件 ID 按纯字符串规则回退分类", TestHardwareIdFallback),
            Case("R22 内置厂商前缀不得被同 VID/PID 的外部硬件 ID 误继承", TestHardwareIdBuiltInGuard),
            Case("R23 免驱动后端强制 AllKeyboards；驱动就绪才按偏好分流", TestBackendAwareScope),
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

    private static void TestBareBleGatt()
    {
        Check(Classify(@"\\?\HID#{00001812-0000-1000-8000-00805F9B34FB}_Dev_VID&02045E_PID&4002_REV&0110&Col01#9&2f1a2b3c&0&0000#{884b96c3-26f0-4cf0-9a3b-1e2d3c4b5a69}", null)
            == LockPolicy.RawKeyboardKind.External, "bare BLE GATT path without ancestors must be External");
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

    private static void TestHardwareIdAcpiPrefix()
    {
        RawDeviceManager.DeviceInfo[] snapshot = new[]
        {
            Device(@"ACPI\HPQ8002\4&263F72BB&0", LockPolicy.RawKeyboardKind.BuiltIn)
        };

        Check(RawDeviceManager.ClassifyHardwareId(@"ACPI\HPQ8002", snapshot) == LockPolicy.RawKeyboardKind.BuiltIn,
            "driver hardware id must inherit BuiltIn from the matching ACPI instance");
        Check(RawDeviceManager.ClassifyHardwareId(@"\\?\ACPI#HPQ8002#4&263F72BB&0#{x}", snapshot)
            == LockPolicy.RawKeyboardKind.BuiltIn, "raw interface path hardware id must also match");
        Check(RawDeviceManager.ClassifyHardwareId(@"ACPI\PNP0303", snapshot) == LockPolicy.RawKeyboardKind.BuiltIn,
            "unmatched ACPI keyboard still classifies as BuiltIn by string rule");
    }

    private static void TestHardwareIdUsbComposite()
    {
        RawDeviceManager.DeviceInfo[] snapshot = new[]
        {
            Device(@"HID\VID_046D&PID_C332&MI_00\7&1f2e3d4c&0&0000", LockPolicy.RawKeyboardKind.External)
        };

        Check(RawDeviceManager.ClassifyHardwareId(@"HID\VID_046D&PID_C332&REV_2401&MI_00", snapshot)
            == LockPolicy.RawKeyboardKind.External, "composite USB hardware id must inherit External");
        Check(RawDeviceManager.ClassifyHardwareId(@"HID\VID_046D&PID_C332&REV_2401&MI_01", snapshot)
            == LockPolicy.RawKeyboardKind.External, "same VID/PID with different MI may still inherit External");
    }

    private static void TestHardwareIdBle()
    {
        RawDeviceManager.DeviceInfo[] snapshot = new[]
        {
            Device(@"HID\{00001812-0000-1000-8000-00805F9B34FB}_Dev_VID&02045E_PID&4002_REV&0110&Col01\9&2f1a2b3c&0&0000",
                LockPolicy.RawKeyboardKind.External)
        };

        Check(RawDeviceManager.ClassifyHardwareId(
                @"HID\{00001812-0000-1000-8000-00805F9B34FB}_Dev_VID&02045E_PID&4002_REV&0110", snapshot)
            == LockPolicy.RawKeyboardKind.External, "BLE GATT hardware id must inherit External");
        Check(RawDeviceManager.ClassifyHardwareId(
                @"HID\{00001812-0000-1000-8000-00805F9B34FB}_Dev_VID&02045E_PID&4002_REV&0110",
                new RawDeviceManager.DeviceInfo[0]) == LockPolicy.RawKeyboardKind.External,
            "BLE GATT id must classify External even without a snapshot");
    }

    private static void TestHardwareIdFallback()
    {
        Check(RawDeviceManager.ClassifyHardwareId(@"ACPI\HPQ8002", null) == LockPolicy.RawKeyboardKind.BuiltIn,
            "no snapshot: ACPI laptop keyboard -> BuiltIn");
        Check(RawDeviceManager.ClassifyHardwareId(@"ACPI\PNP0303", null) == LockPolicy.RawKeyboardKind.BuiltIn,
            "no snapshot: PNP0303 -> BuiltIn");
        Check(RawDeviceManager.ClassifyHardwareId(@"USB\VID_046D&PID_C31C", null) == LockPolicy.RawKeyboardKind.External,
            "no snapshot: USB keyboard -> External");
        Check(RawDeviceManager.ClassifyHardwareId(@"HID\VID_046D&PID_C31C&MI_00", null) == LockPolicy.RawKeyboardKind.External,
            "no snapshot: HID VID keyboard -> External");
        Check(RawDeviceManager.ClassifyHardwareId(@"HID\{00001812-0000-1000-8000-00805F9B34FB}_Dev_VID&02045E_PID&4002", null)
            == LockPolicy.RawKeyboardKind.External, "no snapshot: BLE GATT -> External");
        Check(RawDeviceManager.ClassifyHardwareId(@"SOMEBUS\FOO", null) == LockPolicy.RawKeyboardKind.Unknown,
            "no snapshot: unknown hardware -> Unknown");
        Check(RawDeviceManager.ClassifyHardwareId(null, null) == LockPolicy.RawKeyboardKind.Unknown,
            "null hardware id -> Unknown");
        Check(RawDeviceManager.ClassifyHardwareId("   ", null) == LockPolicy.RawKeyboardKind.Unknown,
            "blank hardware id -> Unknown");
    }

    private static void TestHardwareIdBuiltInGuard()
    {
        RawDeviceManager.DeviceInfo[] snapshot = new[]
        {
            Device(@"HID\MSFT0001&VID_046D&PID_C332\1", LockPolicy.RawKeyboardKind.BuiltIn)
        };

        Check(RawDeviceManager.ClassifyHardwareId(@"HID\VID_046D&PID_C332&MI_00", snapshot)
            == LockPolicy.RawKeyboardKind.External,
            "built-in vendor prefix must not inherit across to an external hardware id");
    }

    private static void TestBackendAwareScope()
    {
        Check(LockPolicy.ResolveEffectiveScope(LockPolicy.LockMode.BuiltInOnly, true, true, false)
            == LockPolicy.LockScope.AllKeyboards, "no-driver scope must be forced to AllKeyboards");
        Check(LockPolicy.ResolveEffectiveScope(LockPolicy.LockMode.BuiltInOnly, true, true, true)
            == LockPolicy.LockScope.BuiltInOnly, "driver scope must honour the preference");
    }

    private static RawDeviceManager.DeviceInfo Device(string instanceId, LockPolicy.RawKeyboardKind kind)
    {
        return new RawDeviceManager.DeviceInfo(IntPtr.Zero, instanceId, instanceId, kind, 1, 1);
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
        Console.WriteLine("Scope(Auto, driver ready)= "
            + RawDeviceManager.ResolveEffectiveScope(LockPolicy.LockMode.Auto, true));
        Console.WriteLine("Scope(Auto, no driver)= "
            + RawDeviceManager.ResolveEffectiveScope(LockPolicy.LockMode.Auto, false));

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
