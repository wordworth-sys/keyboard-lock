// 闭环心跳看门狗与 INPUT 联合体布局测试（纯逻辑，不安装钩子、不发送真实按键）。
using System;
using System.Collections.Generic;

internal static class ProbeWatchdogTests
{
    private static int failures;

    private static void Main()
    {
        var tests = new List<KeyValuePair<string, Action>>
        {
            Case("H1 没有在途探针时永不判故障", TestNoPendingNoFault),
            Case("H2 发出后 299ms 不判、300ms 准点判故障", TestAckTimeoutBoundary),
            Case("H3 回执在超时前到达则判定健康", TestAckBeforeTimeout),
            Case("H4 回执早于发送（时钟回绕/跳变）视为无效，仍会判故障", TestStaleAckDoesNotMaskFault),
            Case("H5 时间戳 49.7 天回绕后超时窗口计算正确", TestTickWrapAround),
            Case("H6 在途探针未结算时重复发送被忽略", TestPendingSendIgnored),
            Case("H7 发送/回执/失联计数准确", TestCounters),
            Case("H8 INPUT 结构尺寸与进程位数匹配（x64=40 / x86=28）", TestInputLayout),
            Case("H9 仅 VK_F24 + 专属魔数才被识别为探针", TestProbePacketDetection),
            Case("H10 一次失联只计一次，结算后不会重复判故障", TestFaultSettlesOnce),
            Case("H11 SendInput 未插入时取消在途探针，不计失联，且可立即重发", TestCancelPending),
            Case("H12 LLKHF_INJECTED 软件注入键归为 Virtual，不走物理扫描码兜底", TestInjectedClassification),
        };

        foreach (var t in tests)
        {
            int before = failures;
            t.Value();
            Console.WriteLine((failures == before ? "  ok   " : "  FAIL ") + t.Key);
        }

        Console.WriteLine(failures == 0
            ? "\nAll " + tests.Count + " heartbeat tests passed."
            : "\n" + failures + " heartbeat assertion(s) failed.");
        Environment.Exit(failures == 0 ? 0 : 1);
    }

    private static void TestNoPendingNoFault()
    {
        ProbeWatchdog w = new ProbeWatchdog();
        Check(!w.Evaluate(100000), "no probe sent -> no fault");
        Check(!w.IsPending, "no probe pending");
    }

    private static void TestAckTimeoutBoundary()
    {
        ProbeWatchdog w = new ProbeWatchdog();
        Check(w.OnProbeSent(1000), "send accepted");
        Check(!w.Evaluate(1299), "299ms must not fault");
        Check(w.IsPending, "probe still pending at 299ms");
        Check(w.Evaluate(1300), "300ms exactly must fault");
        Check(!w.IsPending, "fault settles pending");
    }

    private static void TestAckBeforeTimeout()
    {
        ProbeWatchdog w = new ProbeWatchdog();
        w.OnProbeSent(1000);
        w.OnProbeAck();
        Check(!w.Evaluate(2000), "acked probe must not fault even when evaluated later");
        Check(w.AckCount == 1, "ack counted");
    }

    private static void TestStaleAckDoesNotMaskFault()
    {
        ProbeWatchdog w = new ProbeWatchdog();
        w.OnProbeAck();
        w.OnProbeSent(1000);
        Check(w.Evaluate(1400), "ack older than send must not mask a fault");
    }

    private static void TestTickWrapAround()
    {
        ProbeWatchdog w = new ProbeWatchdog();
        int sent = int.MaxValue - 100;
        Check(w.OnProbeSent(sent), "send before wrap");
        Check(w.Evaluate(unchecked(sent + 300)), "300ms across wrap must fault");
        Check(w.FaultCount == 1, "fault across wrap counted");

        ProbeWatchdog acked = new ProbeWatchdog();
        acked.OnProbeSent(sent);
        acked.OnProbeAck();
        Check(!acked.Evaluate(unchecked(sent + 350)), "ack after send across wrap keeps healthy");
    }

    private static void TestPendingSendIgnored()
    {
        ProbeWatchdog w = new ProbeWatchdog();
        Check(w.OnProbeSent(1000), "first send");
        Check(!w.OnProbeSent(1200), "second send while pending must be ignored");
        Check(w.SentCount == 1, "only one send counted");
    }

    private static void TestCounters()
    {
        ProbeWatchdog w = new ProbeWatchdog();
        w.OnProbeSent(1000);
        w.OnProbeAck();
        w.OnProbeSent(2000);
        w.Evaluate(2400);
        Check(w.SentCount == 2, "sent count");
        Check(w.AckCount == 1, "ack count");
        Check(w.FaultCount == 1, "fault count");
    }

    private static void TestInputLayout()
    {
        int expected = IntPtr.Size == 8 ? 40 : 28;
        Check(KeyboardHook.ProbeInputSize == expected,
            "INPUT size must be " + expected + " on this platform, got " + KeyboardHook.ProbeInputSize);
    }

    private static void TestProbePacketDetection()
    {
        IntPtr magic = new IntPtr(unchecked((int)0x4B4C5F50));
        Check(KeyboardHook.IsProbePacket(0x87, magic), "VK_F24 + magic must be a probe");
        Check(!KeyboardHook.IsProbePacket(0x87, IntPtr.Zero), "VK_F24 without magic is a real key");
        Check(!KeyboardHook.IsProbePacket(0x41, magic), "other vk with magic is not a probe");
    }

    private static void TestCancelPending()
    {
        ProbeWatchdog w = new ProbeWatchdog();
        w.OnProbeSent(1000);
        w.CancelPending();
        Check(!w.IsPending, "cancel must clear pending");
        Check(!w.Evaluate(2000), "cancelled probe must not fault");
        Check(w.FaultCount == 0, "cancel must not count a fault");
        Check(w.OnProbeSent(2100), "a new probe must be accepted after cancel");
    }

    private static void TestInjectedClassification()
    {
        KeyboardHook.ClearScanFallbackForTest();
        try
        {
            KeyboardHook.SeedScanFallbackForTest(0x1E, LockPolicy.RawKeyboardKind.BuiltIn);
            Check(KeyboardHook.ResolveEventKind(0x00, 0x41, 0x1E, false) == LockPolicy.RawKeyboardKind.BuiltIn,
                "seeded physical scan fallback must resolve to BuiltIn for non-injected key");
            Check(KeyboardHook.ResolveEventKind(0x10, 0x41, 0x1E, false) == LockPolicy.RawKeyboardKind.Virtual,
                "injected keydown must bypass physical scan fallback and be Virtual");
            Check(KeyboardHook.ResolveEventKind(0x10 | 0x80, 0x41, 0x1E, true) == LockPolicy.RawKeyboardKind.Virtual,
                "injected keyup must bypass physical scan fallback and be Virtual");
        }
        finally
        {
            KeyboardHook.ClearScanFallbackForTest();
        }

        Check(KeyboardHook.ResolveEventKind(0x00, 0x41, 0x1E, false) == LockPolicy.RawKeyboardKind.Unknown,
            "non-injected key without raw event must stay Unknown");
    }

    private static void TestFaultSettlesOnce()
    {
        ProbeWatchdog w = new ProbeWatchdog();
        w.OnProbeSent(1000);
        Check(w.Evaluate(1400), "first evaluate faults");
        Check(!w.Evaluate(1500), "second evaluate must not fault again");
        Check(w.FaultCount == 1, "fault counted once");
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
