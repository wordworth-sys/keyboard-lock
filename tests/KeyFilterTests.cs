// KeyFilter 状态机单元测试。运行：.\tests\run-tests.ps1
using System;
using System.Collections.Generic;

internal static class KeyFilterTests
{
    const int P = KeyFilter.Pass, B = KeyFilter.Block, T = KeyFilter.ToggleLock;
    const int LCTRL = 0xA2, RCTRL = 0xA3, LALT = 0xA4, RALT = 0xA5, U = 0x55, A = 0x41, LSHIFT = 0xA0;
    const int N = 0x4E, L = 0x4C, O = 0x4F, C = 0x43, K = 0x4B, X = 0x58;
    const int F24 = 0x87, NUM1 = 0x61, NUM2 = 0x62;
    const int SC_LCTRL = 0x1D, SC_FAKE_LCTRL = 0x21D;

    static int failures;

    /// <summary>模拟钩子：维护锁定状态与时间，逐个喂事件并核对结果。</summary>
    sealed class Rig
    {
        readonly KeyFilter f = new KeyFilter();
        public bool Locked;
        public uint Now;
        public LockPolicy.RawKeyboardKind Kind = LockPolicy.RawKeyboardKind.Unknown;
        public LockPolicy.LockScope Scope = LockPolicy.LockScope.AllKeyboards;
        readonly string name;
        public Rig(string name, bool locked, uint start = 1000) { this.name = name; Locked = locked; Now = start; }

        public Rig Configure(LockPolicy.RawKeyboardKind kind, LockPolicy.LockScope scope)
        {
            Kind = kind;
            Scope = scope;
            return this;
        }

        public Rig Passphrase(string value)
        {
            f.SetPassphrase(value);
            return this;
        }

        public Rig Down(int vk, int expect, uint dt = 30, int scan = 0) { return Feed(vk, scan, false, expect, dt); }
        public Rig Up(int vk, int expect, uint dt = 30, int scan = 0) { return Feed(vk, scan, true, expect, dt); }
        public Rig Repeat(int vk, int times, int expect, uint dt = 33)
        {
            for (int i = 0; i < times; i++) Feed(vk, 0, false, expect, dt);
            return this;
        }

        public Rig Type(char c, int expect, uint dt = 30)
        {
            int vk = char.IsDigit(c) ? (int)c : (int)char.ToUpperInvariant(c);
            Down(vk, expect, dt);
            // 口令最后一个键的 KEYDOWN 返回 ToggleLock，其 KEYUP 仍必须按 swallowed 吞掉。
            Up(vk, expect == T ? B : expect);
            return this;
        }

        Rig Feed(int vk, int scan, bool up, int expect, uint dt)
        {
            Now = unchecked(Now + dt);
            int got = f.Process(vk, scan, up, Now, Locked, Kind, Scope);
            if (got == T) Locked = !Locked;
            if (got != expect)
            {
                failures++;
                Console.WriteLine("  FAIL [" + name + "] vk=0x" + vk.ToString("X2") + (up ? " up" : " down")
                    + " expected " + N(expect) + " got " + N(got));
            }
            return this;
        }

        public Rig AssertLocked(bool expect)
        {
            if (Locked != expect) { failures++; Console.WriteLine("  FAIL [" + name + "] locked=" + Locked + " expected " + expect); }
            return this;
        }

        static string N(int a) { return a == P ? "Pass" : a == B ? "Block" : "Toggle"; }
    }

    static void Main()
    {
        var tests = new List<KeyValuePair<string, Action>>
        {
            Case("B1 解锁时按住 Ctrl+Alt+U 不放：重复与抬起全部吞掉", () =>
                new Rig("B1", locked: true)
                    .Down(LCTRL, B).Down(LALT, B).Down(U, T, 30)
                    .Repeat(U, 20, B)
                    .Up(U, B).Up(LALT, B).Up(LCTRL, B)
                    .AssertLocked(false)),

            Case("加锁：Ctrl/Alt 按下已放行，其抬起也必须放行（不卡键）", () =>
                new Rig("lock", locked: false)
                    .Down(LCTRL, P).Down(LALT, P).Down(U, T)
                    .Repeat(U, 20, B)
                    .Up(U, B).Up(LALT, P).Up(LCTRL, P)
                    .AssertLocked(true)),

            Case("鼠标点锁定时正按着 Ctrl：重复吞掉，抬起放行", () =>
            {
                var r = new Rig("mouse-lock", locked: false).Down(LCTRL, P);
                r.Locked = true;
                r.Repeat(LCTRL, 5, B).Up(LCTRL, P);
            }),

            Case("鼠标点解锁时正按着 A：之后的重复与抬起都不漏给前台", () =>
            {
                var r = new Rig("mouse-unlock", locked: true).Down(A, B);
                r.Locked = false;
                r.Repeat(A, 5, B).Up(A, B).Down(A, P).Up(A, P);
            }),

            Case("B3 左右 Ctrl 同按、松开其一，组合键依然有效", () =>
                new Rig("B3", locked: false)
                    .Down(LCTRL, P).Down(RCTRL, P).Up(LCTRL, P)
                    .Down(LALT, P).Down(U, T)
                    .AssertLocked(true)),

            Case("右 Ctrl + 右 Alt + U 同样有效", () =>
                new Rig("right", locked: true).Down(RCTRL, B).Down(RALT, B).Down(U, T).AssertLocked(false)),

            Case("B2 AltGr（伪造左 Ctrl + 右 Alt）+ U 不触发锁定", () =>
                new Rig("B2", locked: false)
                    .Down(LCTRL, P, scan: SC_FAKE_LCTRL).Down(RALT, P).Down(U, P)
                    .Up(U, P).Up(RALT, P).Up(LCTRL, P, scan: SC_FAKE_LCTRL)
                    .AssertLocked(false)),

            Case("真实左 Ctrl（扫描码 0x1D）不受 AltGr 过滤影响", () =>
                new Rig("real-lctrl", locked: false).Down(LCTRL, P, scan: SC_LCTRL).Down(LALT, P).Down(U, T)),

            Case("抬起事件丢失（UAC / Ctrl+Alt+Del）后，单按 U 不会误解锁", () =>
                new Rig("stale-locked", locked: true)
                    .Down(LCTRL, B).Down(LALT, B).Down(0x2E /*Del*/, B)
                    .Down(U, B, dt: 8000).Up(U, B)
                    .AssertLocked(true)),

            Case("抬起事件丢失（管理员窗口）后，未锁定时 Ctrl+U 不会误锁", () =>
                new Rig("stale-unlocked", locked: false)
                    .Down(LALT, P).Down(0x09 /*Tab*/, P)
                    .Down(LCTRL, P, dt: 9000).Down(U, P).Up(U, P).Up(LCTRL, P)
                    .AssertLocked(false)),

            Case("长按 Ctrl（持续自动重复）10 秒后再按 Alt+U 仍有效", () =>
                new Rig("long-hold", locked: false)
                    .Down(LCTRL, P).Repeat(LCTRL, 300, P)
                    .Down(LALT, P).Down(U, T)),

            Case("同时长按 Ctrl+Alt（仅 Alt 自动重复）10 秒后再按 U 仍有效", () =>
                new Rig("long-hold-chord", locked: false)
                    .Down(LCTRL, P).Down(LALT, P).Repeat(LALT, 300, P)
                    .Down(U, T).AssertLocked(true)),

            Case("按住 Ctrl+Alt 连点两次 U：锁 → 解", () =>
                new Rig("double", locked: false)
                    .Down(LCTRL, P).Down(LALT, P)
                    .Down(U, T).Up(U, B).AssertLocked(true)
                    .Down(U, T, 150).Up(U, B).AssertLocked(false)
                    .Up(LALT, P).Up(LCTRL, P)),

            Case("Ctrl+Alt+Shift+U 也能切换（Shift 不影响）", () =>
                new Rig("shift", locked: true).Down(LCTRL, B).Down(LSHIFT, B).Down(LALT, B).Down(U, T)),

            Case("未锁定时普通打字全部放行，单独 U 不触发", () =>
                new Rig("typing", locked: false)
                    .Down(A, P).Up(A, P).Down(U, P).Repeat(U, 5, P).Up(U, P)
                    .Down(LCTRL, P).Down(U, P).Up(U, P).Up(LCTRL, P)),

            Case("锁定时所有按键吞掉，Ctrl+Alt 不带 U 不解锁", () =>
                new Rig("locked-typing", locked: true)
                    .Down(A, B).Up(A, B).Down(0x5B /*LWin*/, B).Up(0x5B, B)
                    .Down(LCTRL, B).Down(LALT, B).Up(LALT, B).Up(LCTRL, B)
                    .AssertLocked(true)),

            Case("时间戳回绕（49.7 天）不影响判定", () =>
                new Rig("wrap", locked: false, start: uint.MaxValue - 40)
                    .Down(LCTRL, P).Down(LALT, P).Down(U, T).Repeat(U, 3, B).Up(U, B)),

            Case("慢速组合键（Ctrl → 2.5s → Alt → 2.0s → U，无自动重复）仍能正常切换", () =>
                new Rig("slow-chord-unlocked", locked: false)
                    .Down(LCTRL, P, dt: 30)
                    .Down(LALT, P, dt: 2500)
                    .Down(U, T, dt: 2000)
                    .Up(U, B).Up(LALT, P).Up(LCTRL, P)
                    .AssertLocked(true)),

            Case("锁定态下按住 Ctrl+Alt 停顿 3.5 秒（无中间重复事件）再按 U 仍能解锁", () =>
                new Rig("slow-chord-locked", locked: true)
                    .Down(LCTRL, B, dt: 30)
                    .Down(LALT, B, dt: 30)
                    .Down(U, T, dt: 3500)
                    .Up(U, B).Up(LALT, B).Up(LCTRL, B)
                    .AssertLocked(false)),

            Case("未锁定时钩子安装前已按下的键（Enter / Shift）：抬起放行，不卡键", () =>
                new Rig("pre-hook-up", locked: false)
                    .Up(0x0D /*Enter*/, P).Up(LSHIFT, P)
                    .Down(A, P).Up(A, P)),

            Case("锁定时钩子安装前已按下的键：修饰键抬起放行防卡键，普通键抬起照常吞掉", () =>
                new Rig("pre-hook-up-locked", locked: true)
                    .Up(0x0D /*Enter*/, B).Up(0x20 /*Space*/, B)
                    .Up(LSHIFT, P).Up(LCTRL, P).Up(LALT, P).Up(0x5B /*LWin*/, P)
                    .AssertLocked(true)),

            Case("锁定时从 UAC / 管理员窗口切回后松开残留按键：修饰键放行，普通键吞掉", () =>
                new Rig("uac-return-up-locked", locked: true)
                    .Up(RALT, P).Up(LCTRL, P, scan: SC_FAKE_LCTRL).Up(RCTRL, P).Up(0xA1 /*RShift*/, P).Up(0x5C /*RWin*/, P)
                    .Up(A, B).Up(0x0D /*Enter*/, B)
                    .AssertLocked(true)),

            Case("5 秒静默清掉 held 后解锁，此前被吞过 KEYDOWN 的键其抬起仍然吞掉（不漏孤立抬起）", () =>
                new Rig("swallowed-survives-stale", locked: true)
                    .Down(A, B)
                    .Down(LCTRL, B, dt: 8000).Down(LALT, B).Down(U, T).Up(U, B)
                    .Up(A, B)
                    .Up(LALT, B).Up(LCTRL, B)
                    .AssertLocked(false)),

            Case("抬起丢失后同一键再次按下：放行记录覆盖旧的吞掉记录", () =>
                new Rig("swallowed-then-pass", locked: true)
                    .Down(A, B)
                    .Down(LCTRL, B, dt: 8000).Down(LALT, B).Down(U, T)
                    .Down(A, P, dt: 8000).Up(A, P)
                    .AssertLocked(false)),

            Case("S1-1 默认口令 unlock 锁定态准确解锁，字符 DOWN/UP 零泄漏", () =>
                new Rig("pass-default", locked: true)
                    .Type('u', B).Type('n', B).Type('l', B)
                    .Type('o', B).Type('c', B)
                    .Type('k', T)
                    .AssertLocked(false)),

            Case("S1-2 未锁定时输入 unlock 全部放行且绝不误锁", () =>
                new Rig("pass-unlocked", locked: false)
                    .Type('u', P).Type('n', P).Type('l', P)
                    .Type('o', P).Type('c', P).Type('k', P)
                    .AssertLocked(false)),

            Case("S1-3 口令间隔超过 1500ms 自动重置，续打剩余字符不解锁", () =>
                new Rig("pass-timeout", locked: true)
                    .Down(U, B).Up(U, B, dt: 10)
                    .Down(N, B).Up(N, B, dt: 10)
                    .Down(L, B, dt: 1600).Up(L, B, dt: 10)
                    .Down(O, B).Down(C, B).Down(K, B)
                    .AssertLocked(true)),

            Case("S1-4 按住口令键的硬件自动重复不推进 KMP，之后仍能完整解锁", () =>
                new Rig("pass-repeat", locked: true)
                    .Down(U, B).Up(U, B)
                    .Down(N, B).Repeat(N, 8, B).Up(N, B)
                    .Down(L, B).Up(L, B)
                    .Down(O, B).Up(O, B)
                    .Down(C, B).Up(C, B)
                    .Down(K, T).Up(K, B)
                    .AssertLocked(false)),

            Case("S1-5 前缀重叠 uunlock：第二个 u 不浪费，保持进度 1", () =>
                new Rig("pass-overlap-u", locked: true)
                    .Type('u', B).Type('u', B).Type('n', B).Type('l', B)
                    .Type('o', B).Type('c', B).Type('k', T)
                    .AssertLocked(false)),

            Case("S1-6 自定义 aabb 输入 aaabb：KMP 前缀回退精确保持进度", () =>
                new Rig("pass-overlap-ab", locked: true).Passphrase("aabb")
                    .Type('a', B).Type('a', B).Type('a', B)
                    .Type('b', B).Type('b', T)
                    .AssertLocked(false)),

            Case("S1-7 错误字符打断后立即重输 unxunlock 成功解锁", () =>
                new Rig("pass-resume", locked: true)
                    .Type('u', B).Type('n', B).Type('x', B)
                    .Type('u', B).Type('n', B).Type('l', B)
                    .Type('o', B).Type('c', B).Type('k', T)
                    .AssertLocked(false)),

            Case("S1-8 自定义数字口令热更新：主键盘 + 小键盘数字等价映射", () =>
                new Rig("pass-custom-digit", locked: true).Passphrase("12ab")
                    .Down(0x31, B).Up(0x31, B)
                    .Down(NUM2, B).Up(NUM2, B)
                    .Type('a', B).Type('b', T)
                    .AssertLocked(false)),

            Case("S1-9 自定义数字口令可只用小键盘输入 1234", () =>
                new Rig("pass-numpad", locked: true).Passphrase("1234")
                    .Down(NUM1, B).Up(NUM1, B)
                    .Down(NUM2, B).Up(NUM2, B)
                    .Down(0x63, B).Up(0x63, B)
                    .Down(0x64, T).Up(0x64, B)
                    .AssertLocked(false)),

            Case("S1-10 49.7 天时间戳回绕后口令间隔仍按 1500ms 正确判定", () =>
                new Rig("pass-wrap-ok", locked: true, start: uint.MaxValue - 50)
                    .Down(U, B, dt: 20).Up(U, B, dt: 10)
                    .Down(N, B, dt: 20).Up(N, B, dt: 10)
                    .Down(L, B, dt: 1030).Up(L, B, dt: 10)
                    .Down(O, B, dt: 1030).Up(O, B, dt: 10)
                    .Down(C, B, dt: 1030).Up(C, B, dt: 10)
                    .Down(K, T, dt: 1030)
                    .AssertLocked(false)),

            Case("S1-11 时间戳回绕跨越 1500ms 超时后进度归零", () =>
                new Rig("pass-wrap-timeout", locked: true, start: uint.MaxValue - 50)
                    .Down(U, B, dt: 20).Up(U, B, dt: 10)
                    .Down(N, B, dt: 1600).Up(N, B, dt: 10)
                    .Down(L, B).Down(O, B).Down(C, B).Down(K, B)
                    .AssertLocked(true)),

            Case("S1-12 VK_F24 自检探针穿插在口令中，不打断进度且被吞掉", () =>
                new Rig("pass-f24", locked: true)
                    .Type('u', B).Type('n', B).Type('l', B)
                    .Down(F24, B).Up(F24, B)
                    .Type('o', B).Type('c', B).Type('k', T)
                    .AssertLocked(false)),

            Case("S1-13 非口令字符（Enter）不打断已输入的口令前缀", () =>
                new Rig("pass-enter", locked: true)
                    .Type('u', B).Type('n', B).Type('l', B)
                    .Down(0x0D, B).Up(0x0D, B)
                    .Type('o', B).Type('c', B).Type('k', T)
                    .AssertLocked(false)),

            Case("S1-14 解锁完成后口令进度清零，单独输入 lock 不会再次解锁", () =>
            {
                var r = new Rig("pass-cleared", locked: true)
                    .Type('u', B).Type('n', B).Type('l', B)
                    .Type('o', B).Type('c', B).Type('k', T)
                    .AssertLocked(false);
                r.Locked = true;
                r.Type('l', B).Type('o', B).Type('c', B).Type('k', B).AssertLocked(true);
            }),

            Case("S1-15 放行键盘（外接）上输入完整口令不会解锁内置锁", () =>
                new Rig("pass-wrong-device", locked: true)
                    .Configure(LockPolicy.RawKeyboardKind.External, LockPolicy.LockScope.BuiltInOnly)
                    .Type('u', P).Type('n', P).Type('l', P)
                    .Type('o', P).Type('c', P).Type('k', P)
                    .AssertLocked(true)),

            Case("S1-16 双层范围分流：仅锁内置/全锁/仅锁外接对同类按键判定正确", () =>
            {
                new Rig("scope-builtin", locked: true)
                    .Configure(LockPolicy.RawKeyboardKind.BuiltIn, LockPolicy.LockScope.BuiltInOnly)
                    .Down(A, B).Up(A, B);
                new Rig("scope-builtin-pass-ext", locked: true)
                    .Configure(LockPolicy.RawKeyboardKind.External, LockPolicy.LockScope.BuiltInOnly)
                    .Down(A, P).Up(A, P);
                new Rig("scope-all", locked: true)
                    .Configure(LockPolicy.RawKeyboardKind.External, LockPolicy.LockScope.AllKeyboards)
                    .Down(A, B).Up(A, B);
                new Rig("scope-ext-only", locked: true)
                    .Configure(LockPolicy.RawKeyboardKind.BuiltIn, LockPolicy.LockScope.ExternalOnly)
                    .Down(A, P).Up(A, P);
                new Rig("scope-ext-only-block", locked: true)
                    .Configure(LockPolicy.RawKeyboardKind.External, LockPolicy.LockScope.ExternalOnly)
                    .Down(A, B).Up(A, B);
            }),

            Case("S2-1 BuiltInOnly：内置键盘全吞，外接键盘全放行且不延迟", () =>
                new Rig("s2-builtin-only", locked: true)
                    .Configure(LockPolicy.RawKeyboardKind.BuiltIn, LockPolicy.LockScope.BuiltInOnly)
                    .Down(A, B).Up(A, B).Down(LCTRL, B).Up(LCTRL, B)
                    .Configure(LockPolicy.RawKeyboardKind.External, LockPolicy.LockScope.BuiltInOnly)
                    .Down(A, P).Up(A, P).Down(LCTRL, P).Up(LCTRL, P)),

            Case("S2-2 ExternalOnly：外接键盘全吞，内置键盘全放行", () =>
                new Rig("s2-external-only", locked: true)
                    .Configure(LockPolicy.RawKeyboardKind.External, LockPolicy.LockScope.ExternalOnly)
                    .Down(A, B).Up(A, B).Down(LCTRL, B).Up(LCTRL, B)
                    .Configure(LockPolicy.RawKeyboardKind.BuiltIn, LockPolicy.LockScope.ExternalOnly)
                    .Down(A, P).Up(A, P).Down(LCTRL, P).Up(LCTRL, P)),

            Case("S2-3 AllKeyboards：内置与外接均吞掉", () =>
            {
                new Rig("s2-all-builtin", locked: true)
                    .Configure(LockPolicy.RawKeyboardKind.BuiltIn, LockPolicy.LockScope.AllKeyboards)
                    .Down(A, B).Up(A, B);
                new Rig("s2-all-external", locked: true)
                    .Configure(LockPolicy.RawKeyboardKind.External, LockPolicy.LockScope.AllKeyboards)
                    .Down(A, B).Up(A, B);
            }),

            Case("S2-4 跨设备修饰键防卡键：外接 Shift 按住、内置 A 被吞，Shift 抬起仍放行", () =>
                new Rig("s2-cross-modifier", locked: true)
                    .Configure(LockPolicy.RawKeyboardKind.External, LockPolicy.LockScope.BuiltInOnly)
                    .Down(LSHIFT, P)
                    .Configure(LockPolicy.RawKeyboardKind.BuiltIn, LockPolicy.LockScope.BuiltInOnly)
                    .Down(A, B).Up(A, B)
                    .Configure(LockPolicy.RawKeyboardKind.External, LockPolicy.LockScope.BuiltInOnly)
                    .Up(LSHIFT, P)),

            Case("S2-5 跨设备快捷键保障：任一范围下 Ctrl+Alt+U 在任意键盘均可切换", () =>
            {
                // 仅锁内置：Ctrl+Alt 落在外接（放行），U 落在内置（被锁）依然触发解锁。
                new Rig("s2-hotkey-builtin-scope", locked: true)
                    .Configure(LockPolicy.RawKeyboardKind.External, LockPolicy.LockScope.BuiltInOnly)
                    .Down(LCTRL, P).Down(LALT, P)
                    .Configure(LockPolicy.RawKeyboardKind.BuiltIn, LockPolicy.LockScope.BuiltInOnly)
                    .Down(U, T)
                    .AssertLocked(false);

                // 仅锁外接：Ctrl+Alt 落在内置（放行），U 落在外接（被锁）依然触发解锁。
                new Rig("s2-hotkey-external-scope", locked: true)
                    .Configure(LockPolicy.RawKeyboardKind.BuiltIn, LockPolicy.LockScope.ExternalOnly)
                    .Down(LCTRL, P).Down(LALT, P)
                    .Configure(LockPolicy.RawKeyboardKind.External, LockPolicy.LockScope.ExternalOnly)
                    .Down(U, T)
                    .AssertLocked(false);
            }),

            Case("S2-7 两块键盘同时按同一个键：设备通道独立配对，不把第二块当成自动重复", () =>
                new Rig("s2-same-vk-two-devices", locked: true)
                    .Configure(LockPolicy.RawKeyboardKind.BuiltIn, LockPolicy.LockScope.BuiltInOnly)
                    .Down(A, B)
                    .Configure(LockPolicy.RawKeyboardKind.External, LockPolicy.LockScope.BuiltInOnly)
                    .Down(A, P).Up(A, P)
                    .Configure(LockPolicy.RawKeyboardKind.BuiltIn, LockPolicy.LockScope.BuiltInOnly)
                    .Up(A, B)),

            Case("S2-8 两块键盘同时按住同一修饰键：各自 KEYUP 独立配对，零卡键", () =>
                new Rig("s2-same-modifier-two-devices", locked: true)
                    .Configure(LockPolicy.RawKeyboardKind.External, LockPolicy.LockScope.BuiltInOnly)
                    .Down(LSHIFT, P)
                    .Configure(LockPolicy.RawKeyboardKind.BuiltIn, LockPolicy.LockScope.BuiltInOnly)
                    .Down(LSHIFT, B)
                    .Configure(LockPolicy.RawKeyboardKind.External, LockPolicy.LockScope.BuiltInOnly)
                    .Up(LSHIFT, P)
                    .Configure(LockPolicy.RawKeyboardKind.BuiltIn, LockPolicy.LockScope.BuiltInOnly)
                    .Up(LSHIFT, B)),

            Case("S2-9 解锁后 1.5s 内重新加锁：旧口令前缀立即作废，不能拼成完整口令", () =>
            {
                var r = new Rig("s2-relock-reset", locked: true)
                    .Type('u', B).Type('n', B).Type('l', B);
                r.Locked = false;
                r.Type('a', P);
                r.Locked = true;
                r.Type('o', B).Type('c', B).Type('k', B).AssertLocked(true);
            }),

            Case("S2-10 KEYDOWN 曾放行但 KEYUP 丢失后，Ctrl+Alt+U 的 KEYUP 仍必须放行（不卡键）", () =>
                new Rig("s2-stale-passed-hotkey", locked: false)
                    .Down(U, P)
                    .Down(LCTRL, P, dt: 8000).Down(LALT, P).Down(U, T)
                    .Up(U, P)
                    .Up(LALT, P).Up(LCTRL, P)
                    .AssertLocked(true)),

            Case("S2-6 模式切换期间在途按键：已放行的 KEYDOWN 切换后 KEYUP 仍放行", () =>
            {
                var r = new Rig("s2-inflight-pass", locked: false)
                    .Configure(LockPolicy.RawKeyboardKind.BuiltIn, LockPolicy.LockScope.BuiltInOnly)
                    .Down(A, P);
                r.Locked = true;
                r.Up(A, P);

                var blocked = new Rig("s2-inflight-block", locked: true)
                    .Configure(LockPolicy.RawKeyboardKind.External, LockPolicy.LockScope.ExternalOnly)
                    .Down(A, B);
                blocked.Locked = false;
                blocked.Up(A, B);
            }),
        };

        foreach (var t in tests)
        {
            int before = failures;
            t.Value();
            Console.WriteLine((failures == before ? "  ok   " : "  FAIL ") + t.Key);
        }

        Console.WriteLine(failures == 0 ? "\nAll " + tests.Count + " tests passed." : "\n" + failures + " assertion(s) failed.");
        Environment.Exit(failures == 0 ? 0 : 1);
    }

    static KeyValuePair<string, Action> Case(string name, Action body) { return new KeyValuePair<string, Action>(name, body); }
}
