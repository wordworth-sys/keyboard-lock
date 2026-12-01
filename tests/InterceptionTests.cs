// InterceptionBackend 纯逻辑测试：x64 ABI、扫描码映射、Ctrl+Alt+Del 直通、无驱动回退。
// 不加载真实驱动、不发送任何按键；动态库探测在无驱动机器上应干净返回 false。
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using KeyboardLock.Alu;

internal static class InterceptionTests
{
    private static int failures;
    private static uint lastMapCode = uint.MaxValue;

    private static void Main()
    {
        var tests = new List<KeyValuePair<string, Action>>
        {
            Case("X1 x64 ABI：KeyStroke 8B / MouseStroke 20B / Stroke 20B 与字段偏移", TestStructLayout),
            Case("X2 扩展键映射：右 Ctrl/Alt/Win/Apps/Delete/Enter/小键盘除号", TestExtendedMapping),
            Case("X3 Pause/Break E1 1D 不误判为 Ctrl", TestPauseNotControl),
            Case("X4 A-Z / 0-9 / U 按当前布局映射，盲打口令字母可用", TestLayoutLetters),
            Case("X5 E0/E1 之外的键严格透传扫描码给布局表", TestScanPassThrough),
            Case("X6 Ctrl+Alt+Del 强制直通判定（含小键盘 0x53）", TestCtrlAltDeletePassthrough),
            Case("X7 Ctrl/Alt 本身始终视为安全修饰键", TestControlAltSafety),
            Case("X8 无驱动/无 DLL 时 TryStart 返回 false 且不残留线程与上下文", TestNoDriverFallback),
            Case("X9 免驱动后端强制 AllKeyboards，绝不按偏好假装分流", TestScopeForcedToAll),
            Case("X10 ShouldRequestGuide：免驱动时内置/外接点击转引导", TestScopeGuideDecision),
            Case("X11 锁定键盘的 Ctrl/Alt 不得无条件漏放，物理与放行态独立记录", TestLockedModifiersBlockedAndTracked),
            Case("X12 左右 Ctrl/Alt 位掩码：同按同侧/两侧松开其一仍保持按住", TestLeftRightModifierBitmasks),
            Case("X13 Ctrl+Alt+Del 按需补发被锁修饰键并对称释放 KEYUP", TestSasSynthesizedModifiers),
            Case("X14 提前松开修饰键清理孤立补发状态 + 安全桌面 Reset 清零", TestSasOrphanAndSecureReset),
        };

        foreach (var t in tests)
        {
            int before = failures;
            try
            {
                t.Value();
            }
            catch (Exception ex)
            {
                failures++;
                Console.WriteLine("  FAIL: " + ex.GetType().Name + ": " + ex.Message);
            }
            Console.WriteLine((failures == before ? "  ok   " : "  FAIL ") + t.Key);
        }

        Console.WriteLine(failures == 0
            ? "\nAll " + tests.Count + " interception tests passed."
            : "\n" + failures + " interception assertion(s) failed.");
        Environment.Exit(failures == 0 ? 0 : 1);
    }

    private static void TestStructLayout()
    {
        Check(Marshal.SizeOf(typeof(InterceptionBackend.InterceptionKeyStroke)) == 8,
            "InterceptionKeyStroke must be 8 bytes");
        Check(Marshal.SizeOf(typeof(InterceptionBackend.InterceptionMouseStroke)) == 20,
            "InterceptionMouseStroke must be 20 bytes");
        Check(Marshal.SizeOf(typeof(InterceptionBackend.InterceptionStroke)) == 20,
            "InterceptionStroke union must be 20 bytes");

        Check((int)Marshal.OffsetOf(typeof(InterceptionBackend.InterceptionKeyStroke), "Code") == 0, "Code @0");
        Check((int)Marshal.OffsetOf(typeof(InterceptionBackend.InterceptionKeyStroke), "State") == 2, "State @2");
        Check((int)Marshal.OffsetOf(typeof(InterceptionBackend.InterceptionKeyStroke), "Information") == 4,
            "Information @4");

        Check((int)Marshal.OffsetOf(typeof(InterceptionBackend.InterceptionMouseStroke), "State") == 0, "Mouse.State @0");
        Check((int)Marshal.OffsetOf(typeof(InterceptionBackend.InterceptionMouseStroke), "Flags") == 2, "Mouse.Flags @2");
        Check((int)Marshal.OffsetOf(typeof(InterceptionBackend.InterceptionMouseStroke), "Rolling") == 4, "Mouse.Rolling @4");
        Check((int)Marshal.OffsetOf(typeof(InterceptionBackend.InterceptionMouseStroke), "X") == 8, "Mouse.X @8");
        Check((int)Marshal.OffsetOf(typeof(InterceptionBackend.InterceptionMouseStroke), "Y") == 12, "Mouse.Y @12");
        Check((int)Marshal.OffsetOf(typeof(InterceptionBackend.InterceptionMouseStroke), "Information") == 16,
            "Mouse.Information @16");
    }

    private static void TestExtendedMapping()
    {
        lastMapCode = uint.MaxValue;

        Check(Map(0x1D, InterceptionBackend.KeyE0) == InterceptionBackend.VkRControl, "E0 1D -> RCONTROL");
        Check(Map(0x38, InterceptionBackend.KeyE0) == InterceptionBackend.VkRMenu, "E0 38 -> RMENU");
        Check(Map(0x5B, InterceptionBackend.KeyE0) == InterceptionBackend.VkLWin, "E0 5B -> LWIN");
        Check(Map(0x5C, InterceptionBackend.KeyE0) == InterceptionBackend.VkRWin, "E0 5C -> RWIN");
        Check(Map(0x5D, InterceptionBackend.KeyE0) == InterceptionBackend.VkApps, "E0 5D -> APPS");
        Check(Map(0x53, InterceptionBackend.KeyE0) == InterceptionBackend.VkDelete, "E0 53 -> DELETE");
        Check(Map(0x1C, InterceptionBackend.KeyE0) == InterceptionBackend.VkReturn, "E0 1C -> RETURN");
        Check(Map(0x35, InterceptionBackend.KeyE0) == InterceptionBackend.VkDivide, "E0 35 -> DIVIDE");

        Check(lastMapCode == uint.MaxValue, "special E0 keys must not call the layout table");
    }

    private static void TestPauseNotControl()
    {
        lastMapCode = uint.MaxValue;
        int vk = Map(0x1D, InterceptionBackend.KeyE1);
        Check(vk == InterceptionBackend.VkPause, "E1 1D must map to VK_PAUSE, got 0x" + vk.ToString("X"));
        Check(vk != 0xA2 && vk != 0xA3, "Pause must never be treated as Ctrl");
        Check(lastMapCode == uint.MaxValue, "E1 Pause must not call the layout table");
    }

    private static void TestLayoutLetters()
    {
        int a = InterceptionBackend.MapScanToVkDefault(0x1E, 0);
        int u = InterceptionBackend.MapScanToVkDefault(0x16, 0);
        int digit1 = InterceptionBackend.MapScanToVkDefault(0x02, 0);
        int digit0 = InterceptionBackend.MapScanToVkDefault(0x0B, 0);
        int letterB = InterceptionBackend.MapScanToVkDefault(0x30, 0);

        Check(a == 0x41, "scan 0x1E must map to 'A', got 0x" + a.ToString("X"));
        Check(letterB == 0x42, "scan 0x30 must map to 'B', got 0x" + letterB.ToString("X"));
        Check(u == 0x55, "scan 0x16 must map to 'U' (Ctrl+Alt+U), got 0x" + u.ToString("X"));
        Check(digit1 == 0x31, "scan 0x02 must map to '1', got 0x" + digit1.ToString("X"));
        Check(digit0 == 0x30, "scan 0x0B must map to '0', got 0x" + digit0.ToString("X"));

        int lctrl = InterceptionBackend.MapScanToVkDefault(0x1D, 0);
        int lalt = InterceptionBackend.MapScanToVkDefault(0x38, 0);
        int lshift = InterceptionBackend.MapScanToVkDefault(0x2A, 0);
        int rshift = InterceptionBackend.MapScanToVkDefault(0x36, 0);
        Check(lctrl == InterceptionBackend.VkLControl, "left Ctrl");
        Check(lalt == InterceptionBackend.VkLMenu, "left Alt");
        Check(lshift == 0xA0 && rshift == 0xA1, "left/right Shift");
    }

    private static void TestScanPassThrough()
    {
        lastMapCode = uint.MaxValue;
        int vk = Map(0x1E, 0);
        Check(lastMapCode == 0x1E, "plain scan must be forwarded unchanged, got 0x" + lastMapCode.ToString("X"));
        Check(vk == 0x4E, "fake layout result must propagate, got 0x" + vk.ToString("X"));

        lastMapCode = uint.MaxValue;
        int arrow = Map(0x48, InterceptionBackend.KeyE0);
        Check(lastMapCode == 0xE048, "extended fallback must OR 0xE000, got 0x" + lastMapCode.ToString("X"));
        Check(arrow == 0xE078, "extended mapping result must propagate");
    }

    private static void TestCtrlAltDeletePassthrough()
    {
        Check(InterceptionBackend.MustForceSasPassthrough(0x53, true, true), "E0 Del with Ctrl+Alt must pass");
        Check(InterceptionBackend.MustForceSasPassthrough(0x53, true, true), "numpad 0x53 with Ctrl+Alt must pass");
        Check(!InterceptionBackend.MustForceSasPassthrough(0x53, true, false), "Ctrl alone must not force");
        Check(!InterceptionBackend.MustForceSasPassthrough(0x53, false, true), "Alt alone must not force");
        Check(!InterceptionBackend.MustForceSasPassthrough(0x1E, true, true), "letters must not be force-passed");

        Check(InterceptionBackend.IsSasDeleteScan(0x53), "0x53 is Delete scan");
        Check(!InterceptionBackend.IsSasDeleteScan(0x1C), "0x1C is Enter, not Delete");
    }

    private static void TestControlAltSafety()
    {
        Check(InterceptionBackend.IsControlOrAlt(InterceptionBackend.VkLControl), "left Ctrl");
        Check(InterceptionBackend.IsControlOrAlt(InterceptionBackend.VkRControl), "right Ctrl");
        Check(InterceptionBackend.IsControlOrAlt(InterceptionBackend.VkLMenu), "left Alt");
        Check(InterceptionBackend.IsControlOrAlt(InterceptionBackend.VkRMenu), "right Alt");
        Check(!InterceptionBackend.IsControlOrAlt(0x5B), "Win is not a SAS modifier");
        Check(!InterceptionBackend.IsControlOrAlt(0x41), "letters are not modifiers");
    }

    private static void TestNoDriverFallback()
    {
        // 本机未安装 Interception 驱动时：TryStart 必须干净返回 false，且不留下线程/上下文。
        int error;
        bool started = InterceptionBackend.TryStart(out error);
        if (started)
        {
            Console.WriteLine("  note: Interception driver present — skipping no-driver assertion");
            InterceptionBackend.Stop();
            Check(!InterceptionBackend.IsRunning, "Stop must leave the backend stopped");
            Check(!InterceptionBackend.HasContext, "Stop must release the driver context");
            return;
        }

        Check(!InterceptionBackend.IsRunning, "failed start must not report running");
        Check(!InterceptionBackend.HasContext, "failed start must not keep a context");
        Check(error != 0, "failed start must report a Win32 error");

        int secondError;
        Check(!InterceptionBackend.TryStart(out secondError), "second attempt must also fail cleanly");
        Check(!InterceptionBackend.IsRunning && !InterceptionBackend.HasContext,
            "repeated failed starts must not leak resources");
    }

    private static void TestScopeForcedToAll()
    {
        Check(LockPolicy.ResolveEffectiveScope(LockPolicy.LockMode.BuiltInOnly, true, true, false)
            == LockPolicy.LockScope.AllKeyboards, "no-driver BuiltInOnly must force AllKeyboards");
        Check(LockPolicy.ResolveEffectiveScope(LockPolicy.LockMode.ExternalOnly, true, true, false)
            == LockPolicy.LockScope.AllKeyboards, "no-driver ExternalOnly must force AllKeyboards");
        Check(LockPolicy.ResolveEffectiveScope(LockPolicy.LockMode.Auto, true, true, false)
            == LockPolicy.LockScope.AllKeyboards, "no-driver Auto must force AllKeyboards");

        Check(LockPolicy.ResolveEffectiveScope(LockPolicy.LockMode.BuiltInOnly, true, true, true)
            == LockPolicy.LockScope.BuiltInOnly, "driver BuiltInOnly must be honoured");
        Check(LockPolicy.ResolveEffectiveScope(LockPolicy.LockMode.Auto, true, true, true)
            == LockPolicy.LockScope.BuiltInOnly, "driver Auto with both keyboards -> BuiltInOnly");
        Check(LockPolicy.ResolveEffectiveScope(LockPolicy.LockMode.AllKeyboards, false, false, true)
            == LockPolicy.LockScope.AllKeyboards, "driver AllKeyboards stays AllKeyboards");
    }

    private static void TestScopeGuideDecision()
    {
        Check(AluScopePolicy.ShouldRequestGuide(false, AluHitTarget.ScopeBuiltIn), "no-driver built-in click -> guide");
        Check(AluScopePolicy.ShouldRequestGuide(false, AluHitTarget.ScopeExternal), "no-driver external click -> guide");
        Check(!AluScopePolicy.ShouldRequestGuide(false, AluHitTarget.ScopeAll), "no-driver all click -> direct select");
        Check(!AluScopePolicy.ShouldRequestGuide(true, AluHitTarget.ScopeBuiltIn), "driver built-in click -> direct select");
        Check(!AluScopePolicy.ShouldRequestGuide(true, AluHitTarget.ScopeExternal), "driver external click -> direct select");
    }

    private static void TestLockedModifiersBlockedAndTracked()
    {
        KeyFilter filter = new KeyFilter();
        InterceptionSasTracker tracker = new InterceptionSasTracker();

        int ctrlDown = filter.Process(InterceptionBackend.VkLControl, 0x1D, false, 1000, true,
            LockPolicy.RawKeyboardKind.BuiltIn, LockPolicy.LockScope.BuiltInOnly);
        Check(ctrlDown == KeyFilter.Block, "locked built-in LCtrl must be blocked, got " + ctrlDown);
        tracker.RecordPhysical(1, InterceptionBackend.VkLControl, false);

        int altDown = filter.Process(InterceptionBackend.VkLMenu, 0x38, false, 1020, true,
            LockPolicy.RawKeyboardKind.BuiltIn, LockPolicy.LockScope.BuiltInOnly);
        Check(altDown == KeyFilter.Block, "locked built-in LAlt must be blocked, got " + altDown);
        tracker.RecordPhysical(1, InterceptionBackend.VkLMenu, false);

        Check(tracker.IsAnyCtrlHeld() && !tracker.IsAnyCtrlForwarded(), "locked LCtrl held physically, not forwarded");
        Check(tracker.IsAnyAltHeld() && !tracker.IsAnyAltForwarded(), "locked LAlt held physically, not forwarded");

        int extCtrlDown = filter.Process(InterceptionBackend.VkLControl, 0x1D, false, 1040, true,
            LockPolicy.RawKeyboardKind.External, LockPolicy.LockScope.BuiltInOnly);
        Check(extCtrlDown == KeyFilter.Pass, "external LCtrl must pass");
        tracker.RecordPhysical(2, InterceptionBackend.VkLControl, false);
        tracker.RecordForwarded(2, InterceptionBackend.VkLControl, false);
        Check(tracker.IsAnyCtrlForwarded(), "external LCtrl must mark forwarded");

        int extCtrlUp = filter.Process(InterceptionBackend.VkLControl, 0x1D, true, 1060, true,
            LockPolicy.RawKeyboardKind.External, LockPolicy.LockScope.BuiltInOnly);
        Check(extCtrlUp == KeyFilter.Pass, "external LCtrl up must pass");
        tracker.RecordPhysical(2, InterceptionBackend.VkLControl, true);
        tracker.RecordForwarded(2, InterceptionBackend.VkLControl, true);

        int builtInAltUp = filter.Process(InterceptionBackend.VkLMenu, 0x38, true, 1080, true,
            LockPolicy.RawKeyboardKind.BuiltIn, LockPolicy.LockScope.BuiltInOnly);
        Check(builtInAltUp == KeyFilter.Block, "locked LAlt up must stay paired & swallowed");
        tracker.RecordPhysical(1, InterceptionBackend.VkLMenu, true);

        int builtInCtrlUp = filter.Process(InterceptionBackend.VkLControl, 0x1D, true, 1100, true,
            LockPolicy.RawKeyboardKind.BuiltIn, LockPolicy.LockScope.BuiltInOnly);
        Check(builtInCtrlUp == KeyFilter.Block, "locked LCtrl up must stay paired & swallowed");
        tracker.RecordPhysical(1, InterceptionBackend.VkLControl, true);

        Check(!tracker.IsAnyCtrlHeld() && !tracker.IsAnyCtrlForwarded(), "Ctrl tracker must return clean");
        Check(!tracker.IsAnyAltHeld() && !tracker.IsAnyAltForwarded(), "Alt tracker must return clean");
        Check(filter.HeldCount == 0 && filter.PassedCount == 0 && filter.SwallowedCount == 0, "KeyFilter must have 0 leaks");
    }

    private static void TestLeftRightModifierBitmasks()
    {
        InterceptionSasTracker tracker = new InterceptionSasTracker();

        tracker.RecordPhysical(1, InterceptionBackend.VkLControl, false);
        tracker.RecordPhysical(1, InterceptionBackend.VkRControl, false);
        tracker.RecordPhysical(1, InterceptionBackend.VkRControl, true);
        Check(tracker.IsAnyCtrlHeld(), "releasing RCtrl while LCtrl held must keep Ctrl active");
        tracker.RecordPhysical(1, InterceptionBackend.VkLControl, true);
        Check(!tracker.IsAnyCtrlHeld(), "releasing both Ctrls must clear physical Ctrl");

        tracker.RecordPhysical(1, InterceptionBackend.VkLMenu, false);
        tracker.RecordPhysical(2, InterceptionBackend.VkRMenu, false);
        tracker.RecordPhysical(2, InterceptionBackend.VkRMenu, true);
        Check(tracker.IsAnyAltHeld(), "releasing RAlt on device 2 must keep device 1 LAlt held");
        tracker.RecordPhysical(1, InterceptionBackend.VkLMenu, true);
        Check(!tracker.IsAnyAltHeld(), "releasing remaining LAlt must clear physical Alt");

        tracker.RecordForwarded(2, InterceptionBackend.VkLControl, false);
        tracker.RecordForwarded(2, InterceptionBackend.VkRControl, false);
        tracker.RecordForwarded(2, InterceptionBackend.VkLControl, true);
        Check(tracker.IsAnyCtrlForwarded(), "forwarded RCtrl stays tracked until up");
        tracker.RecordForwarded(2, InterceptionBackend.VkRControl, true);
        Check(!tracker.IsAnyCtrlForwarded(), "forwarded Ctrl clears when both sides released");
    }

    private static void TestSasSynthesizedModifiers()
    {
        InterceptionSasTracker tracker = new InterceptionSasTracker();

        // A：内置被锁时按 Ctrl+Alt+Del -> 按需补发 LCtrl/LAlt DOWN，并在 Del UP 对称释放
        tracker.RecordPhysical(1, InterceptionBackend.VkLControl, false);
        tracker.RecordPhysical(1, InterceptionBackend.VkLMenu, false);

        bool synthCtrl, synthAlt;
        Check(tracker.TryBeginSas(0x53, false, out synthCtrl, out synthAlt), "SAS must trigger on Del down");
        Check(synthCtrl && synthAlt, "both blocked modifiers must be synthesized");

        bool repeatCtrl, repeatAlt;
        Check(tracker.TryBeginSas(0x53, false, out repeatCtrl, out repeatAlt), "repeat Del down stays SAS");
        Check(!repeatCtrl && !repeatAlt, "repeat Del down must not re-synthesize modifiers");

        bool relAlt, relCtrl;
        Check(tracker.TryFinishSas(0x53, true, out relAlt, out relCtrl), "Del up finishes SAS");
        Check(relAlt && relCtrl, "Del up must release both synthesized modifiers");
        Check(!tracker.TryFinishSas(0x53, true, out relAlt, out relCtrl), "second Del up must not finish again");

        tracker.Reset();

        // B：混合双键盘，外接已放行 LCtrl，内置被锁仅缺 LAlt -> 只补发并释放 LAlt
        tracker.RecordPhysical(2, InterceptionBackend.VkLControl, false);
        tracker.RecordForwarded(2, InterceptionBackend.VkLControl, false);
        tracker.RecordPhysical(1, InterceptionBackend.VkLMenu, false);

        Check(tracker.TryBeginSas(0x53, false, out synthCtrl, out synthAlt), "hybrid SAS must trigger");
        Check(!synthCtrl && synthAlt, "already forwarded LCtrl must not be synthesized");

        Check(tracker.TryFinishSas(0x53, true, out relAlt, out relCtrl), "hybrid Del up finishes SAS");
        Check(relAlt && !relCtrl, "only synthesized LAlt should be released");
    }

    private static void TestSasOrphanAndSecureReset()
    {
        InterceptionSasTracker tracker = new InterceptionSasTracker();

        tracker.RecordPhysical(1, InterceptionBackend.VkLControl, false);
        tracker.RecordPhysical(1, InterceptionBackend.VkLMenu, false);
        bool synthCtrl, synthAlt;
        Check(tracker.TryBeginSas(0x53, false, out synthCtrl, out synthAlt) && synthCtrl && synthAlt, "begin SAS");

        // 用户先松开 Alt，再松开 Del：Alt UP 触发时立刻清掉孤立的合成 LAlt，Del UP 只剩 LCtrl
        tracker.RecordPhysical(1, InterceptionBackend.VkLMenu, true);
        bool orphanAlt, orphanCtrl;
        tracker.TryReleaseOrphanedSynthesized(true, out orphanAlt, out orphanCtrl);
        Check(orphanAlt && !orphanCtrl, "early LAlt release must clear orphaned synthesized LAlt only");

        bool relAlt, relCtrl;
        Check(tracker.TryFinishSas(0x53, true, out relAlt, out relCtrl), "Del up completes remaining SAS");
        Check(!relAlt && relCtrl, "Del up must release remaining LCtrl without double-releasing LAlt");

        // 切入安全桌面 Reset：所有按住与 SAS 挂起态立即清零
        tracker.RecordPhysical(1, InterceptionBackend.VkLControl, false);
        tracker.RecordPhysical(1, InterceptionBackend.VkLMenu, false);
        tracker.TryBeginSas(0x53, false, out synthCtrl, out synthAlt);
        tracker.Reset();

        Check(!tracker.IsAnyCtrlHeld() && !tracker.IsAnyAltHeld(), "Reset clears physical modifiers");
        Check(!tracker.IsAnyCtrlForwarded() && !tracker.IsAnyAltForwarded(), "Reset clears forwarded modifiers");
        Check(!tracker.TryFinishSas(0x53, true, out relAlt, out relCtrl), "Reset clears pending SAS Delete");
        tracker.TryReleaseOrphanedSynthesized(true, out orphanAlt, out orphanCtrl);
        Check(!orphanAlt && !orphanCtrl, "Reset clears synthesized modifier flags");
    }

    private static int Map(ushort code, ushort state)
    {
        return InterceptionBackend.MapScanToVk(code, state, FakeMap);
    }

    private static uint FakeMap(uint code, IntPtr layout)
    {
        lastMapCode = code;
        return code + 0x30;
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
