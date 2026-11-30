// 真实钩子生命周期与 VK_F24 闭环心跳集成测试。
// 只注入一对带专属魔数的 F24 探针并由钩子立即吞掉；不锁键盘、不影响任何前台输入。
using System;
using System.Threading;

internal static class HookIntegrationTests
{
    private static int failures;
    private static bool skipped;

    private static void Main()
    {
        try
        {
            TestHookLifecycleAndLoopback();
        }
        catch (Exception ex)
        {
            failures++;
            Console.WriteLine("  FAIL: unexpected exception " + ex.GetType().Name + ": " + ex.Message);
            Console.WriteLine(ex.StackTrace);
        }

        if (skipped && failures == 0)
        {
            Console.WriteLine(Environment.NewLine + "Hook integration SKIPPED (headless/UIPI) — no assertions failed.");
        }
        else
        {
            Console.WriteLine(failures == 0
                ? Environment.NewLine + "All hook integration assertions passed."
                : Environment.NewLine + failures + " hook integration assertion(s) failed.");
        }
        Environment.Exit(failures == 0 ? 0 : 1);
    }

    private static void TestHookLifecycleAndLoopback()
    {
        int error;
        bool started = KeyboardHook.Start(out error);
        if (!started)
        {
            skipped = true;
            Console.WriteLine("  SKIPPED (headless/UIPI): hook unavailable in this session (Win32 error " + error + ")");
            return;
        }

        try
        {
            Thread.Sleep(120);
            Check(KeyboardHook.IsRunning, "hook must report running");
            Check(KeyboardHook.ActiveBackend == InputBackendKind.LowLevelHook
                || KeyboardHook.ActiveBackend == InputBackendKind.Interception,
                "an input backend must be active");

            if (KeyboardHook.ActiveBackend == InputBackendKind.Interception)
            {
                // 驱动后端没有 VK_F24 探针：由内核循环自身负责，不再叠加低级钩子。
                Check(!KeyboardHook.HasProbeTimer, "Interception backend must not arm a probe timer");
                Check(KeyboardHook.IsPerDeviceRoutingAvailable, "Interception backend must expose per-device routing");
                KeyboardHook.Stop();
                Check(!KeyboardHook.IsRunning, "Stop must stop the Interception backend");
                Check(!InterceptionBackend.HasContext, "Stop must release the driver context");
                return;
            }

            Check(!KeyboardHook.IsPerDeviceRoutingAvailable, "low-level hook must report no per-device routing");
            Check(KeyboardHook.HasProbeTimer, "hook thread must own a generated probe timer id");

            int sentBefore = KeyboardHook.ProbeSentCount;
            int ackBefore = KeyboardHook.ProbeAckCount;

            // 投递一次立即自检：钩子线程 SendInput 一对 F24，自己的钩子回调收到后刷新回执并吞掉。
            KeyboardHook.RequestProbeForTest();

            bool acked = false;
            for (int i = 0; i < 100; i++)
            {
                Thread.Sleep(20);
                if (KeyboardHook.ProbeAckCount > ackBefore)
                {
                    acked = true;
                    break;
                }
            }

            if (KeyboardHook.ProbeSentCount <= sentBefore)
            {
                skipped = true;
                Console.WriteLine("  SKIPPED (headless/UIPI): SendInput could not inject in this session");
                return;
            }

            Check(acked, "loopback probe must be acknowledged within 2s (sentBefore=" + sentBefore
                + " ackBefore=" + ackBefore + " nowSent=" + KeyboardHook.ProbeSentCount
                + " nowAck=" + KeyboardHook.ProbeAckCount + ")");
            Check(KeyboardHook.ProbeFaultCount == 0, "healthy loopback must not report a fault");

            bool reinstalled = KeyboardHook.Reinstall(out error);
            Check(reinstalled, "Reinstall must succeed, error=" + error);
            Thread.Sleep(120);
            Check(KeyboardHook.IsRunning, "hook must still run after reinstall");
            Check(KeyboardHook.HasProbeTimer, "reinstalled hook must own a fresh probe timer");

            KeyboardHook.Stop();
            Check(!KeyboardHook.IsRunning, "Stop must uninstall the hook");
            Check(!KeyboardHook.HasProbeTimer, "Stop must kill the probe timer");
        }
        finally
        {
            KeyboardHook.Stop();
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
}
