using System;

/// <summary>
/// 锁键盘的按键决策状态机：输入一次低层按键事件，输出 放行 / 吞掉 / 切换锁定并吞掉。
/// 纯托管，不调用任何 Win32 API，热路径零分配，可以脱离钩子单独做单元测试（见 tests/）。
///
/// 核心规则——系统看到的每个键永远是成对的 按下/抬起：
///   · KEYDOWN 放行过的键，它的 KEYUP 一定放行：锁定瞬间正按着的 Ctrl/Alt 松开时能送达，不会卡键
///     （否则滚轮会变成 Ctrl+滚轮，点击变成 Ctrl+点击）；
///   · KEYDOWN 被吞掉的键，它的自动重复和 KEYUP 也一律吞掉：解锁时按住 Ctrl+Alt+U 不放，
///     不会漏出 "uuu"，也不会漏出孤立的 Alt 抬起去激活前台程序的菜单栏；
///   · 从未见过 KEYDOWN 的键（钩子装上前就按着），未锁定时放行它的 KEYUP：否则系统会一直认为它按着。
///
/// 双层输入分流：每个事件都带设备类别与当前生效范围，只有落到「被锁目标设备」上的按键才会被吞。
/// Ctrl+Alt+U 在任意物理键盘上都能触发，避免锁了外接却把自己的快捷键也屏蔽掉；
/// 盲打口令只在被锁定的目标键盘上生效（放行键盘上的字符绝不吞、也不参与口令匹配）。
/// </summary>
internal sealed class KeyFilter
{
    public const int Pass = 0;
    public const int Block = 1;
    public const int ToggleLock = 2;

    private const int VK_SHIFT = 0x10;
    private const int VK_CONTROL = 0x11;
    private const int VK_MENU = 0x12;
    private const int VK_LWIN = 0x5B;
    private const int VK_RWIN = 0x5C;
    private const int VK_LSHIFT = 0xA0;
    private const int VK_LCONTROL = 0xA2;
    private const int VK_RCONTROL = 0xA3;
    private const int VK_LMENU = 0xA4;
    private const int VK_RMENU = 0xA5;
    private const int VK_U = 0x55;
    private const int VK_F24 = 0x87;
    private const int VK_NUMPAD0 = 0x60;
    private const int VK_NUMPAD9 = 0x69;

    // AltGr 布局下系统会在右 Alt 前伪造一个左 Ctrl，其扫描码带 0x200 标记（0x21D）。
    // 它单独记在一个未被任何虚拟键使用的槽位里，照常成对放行/吞掉，但不算作“按住了 Ctrl”。
    private const int AltGrFakeCtrlScanFlag = 0x200;
    private const int SlotAltGrFakeCtrl = 0x07;

    // 正常按住任何键时，硬件自动重复每 30~1000ms 就会产生一次事件；
    // 即便关闭了自动重复或慢速按组合键，5 秒窗口也足以覆盖正常的 Ctrl+Alt+U 操作。
    // 若连续超过 5 秒没有任何按键事件，说明此前记录的“按住”状态很可能已在 UAC / Ctrl+Alt+Del /
    // 管理员窗口里松开（普通权限钩子收不到那里的 KEYUP），应视为已抬起，避免之后单按 U 误触发。
    private const uint StaleHoldResetMs = 5000;

    // 盲打口令两键之间的最大间隔：超过就当作一次新的输入，避免用户很久以前打了一半的
    // 口令残留下来，和之后的正常按键意外拼成完整口令。
    private const uint PassphraseTimeoutMs = 1500;

    private const string DefaultPassphrase = "unlock";

    /// <summary>不可变口令序列：KMP 匹配表与虚拟键序列一起发布，热路径只读。</summary>
    private sealed class PassSequence
    {
        public readonly int[] Keys;
        public readonly int[] Fail;

        public PassSequence(int[] keys)
        {
            Keys = keys;
            Fail = BuildFail(keys);
        }

        private static int[] BuildFail(int[] keys)
        {
            int n = keys.Length;
            int[] fail = new int[n];
            int j = 0;
            for (int i = 1; i < n; i++)
            {
                while (j > 0 && keys[i] != keys[j])
                    j = fail[j - 1];
                if (keys[i] == keys[j])
                    j++;
                fail[i] = j;
            }
            return fail;
        }
    }

    // 4 条设备通道 × 256 个虚拟键位。内置/外接/虚拟/未知各占一条通道：
    // 两块键盘同时按同一个键时，各自的 DOWN/UP 必须独立配对，不能把第二块键盘当成自动重复。
    private const int DeviceLanes = 4;
    private const int BitsPerLane = 256;
    private const int BitWords = DeviceLanes * BitsPerLane / 32;

    private readonly uint[] held = new uint[BitWords];      // 物理上按着的键（按设备通道），只用于判断组合键
    private readonly uint[] passed = new uint[BitWords];    // KEYDOWN 已放行给系统、尚未放行 KEYUP 的键
    private readonly uint[] swallowed = new uint[BitWords]; // KEYDOWN 被吞掉、其 KEYUP 也必须吞掉的键
    private uint lastEventTime;
    private bool hasEvent;
    private bool hasLockState;
    private bool lastLockState;

    // 口令序列由 UI 线程发布、钩子线程读取；引用赋值是原子的，兑现后只读。
    // activeSequence 只在钩子线程上访问，用于发现热更新后重置 KMP 进度，避免跨线程写 passIndex。
    private volatile PassSequence sequence;
    private PassSequence activeSequence;
    private int passIndex;
    private uint lastPassTime;
    private bool hasPassTime;

    public KeyFilter()
    {
        sequence = BuildSequence(DefaultPassphrase);
    }

    /// <summary>
    /// 热更新盲打口令。调用方负责先做 4~16 位 ASCII 字母/数字校验；
    /// 这里再做一次防御性归一化，非法输入回退默认口令，绝不留下空序列。
    /// 新序列在下一次按键时被钩子线程接管，并自动把未完成的前缀进度归零。
    /// </summary>
    public void SetPassphrase(string passphrase)
    {
        sequence = BuildSequence(Normalize(passphrase));
    }

    /// <summary>
    /// 清空当前记录的物理按住状态（用于会话切换、锁屏恢复或重装钩子时消除残留）。
    /// 只清 held 与口令进度：passed / swallowed 记录的是"欠系统一个配对的 KEYUP"，
    /// 必须保留到对应抬起真正到来。
    /// </summary>
    public void ResetHeld()
    {
        Array.Clear(held, 0, held.Length);
        hasEvent = false;
        hasLockState = false;
        passIndex = 0;
        hasPassTime = false;
    }

    /// <summary>诊断：当前仍记录为"物理按住"的键位数（压测收尾必须为 0）。</summary>
    internal int HeldCount
    {
        get { return CountBits(held); }
    }

    /// <summary>诊断：仍欠系统一个配对 KEYUP 的放行键数（压测收尾必须为 0）。</summary>
    internal int PassedCount
    {
        get { return CountBits(passed); }
    }

    /// <summary>诊断：仍欠系统一个配对 KEYUP 的吞掉键数（压测收尾必须为 0）。</summary>
    internal int SwallowedCount
    {
        get { return CountBits(swallowed); }
    }

    /// <summary>处理一次按键事件（单层/未知设备，等价于全部键盘都受锁）。</summary>
    public int Process(int vk, int scanCode, bool isUp, uint time, bool locked)
    {
        return Process(vk, scanCode, isUp, time, locked,
            LockPolicy.RawKeyboardKind.Unknown, LockPolicy.LockScope.AllKeyboards);
    }

    /// <summary>
    /// 处理一次按键事件。time 取 KBDLLHOOKSTRUCT.time（毫秒，允许回绕）。
    /// kind 为事件来源键盘类别（同时决定独立配对通道），scope 为当前实际生效的锁定范围。
    /// </summary>
    public int Process(int vk, int scanCode, bool isUp, uint time, bool locked,
        LockPolicy.RawKeyboardKind kind, LockPolicy.LockScope scope)
    {
        if (hasEvent && unchecked(time - lastEventTime) > StaleHoldResetMs)
            Array.Clear(held, 0, held.Length);

        hasEvent = true;
        lastEventTime = time;

        // 锁定状态发生切换时立即作废未完成的口令前缀：否则锁→解→1.5s 内重锁后，
        // 之前的半截口令还能接着拼成完整口令。
        if (hasLockState && locked != lastLockState)
        {
            passIndex = 0;
            hasPassTime = false;
        }
        hasLockState = true;
        lastLockState = locked;

        int slot = (vk == VK_LCONTROL && (scanCode & AltGrFakeCtrlScanFlag) != 0)
            ? SlotAltGrFakeCtrl
            : (vk & 0xFF);
        int lane = ((int)kind) & (DeviceLanes - 1);
        int bit = LaneBit(lane, slot);

        bool blockNow = locked && LockPolicy.ShouldBlock(kind, scope);

        if (isUp)
        {
            Clear(held, bit);

            if (Get(passed, bit))
            {
                Clear(passed, bit);
                Clear(swallowed, bit);
                return Pass;
            }

            if (Get(swallowed, bit))
            {
                Clear(swallowed, bit);
                return Block;
            }

            // 设备归类可能在 DOWN/UP 之间抖动（Raw Input 未命中）：跨通道找回真正欠下的配对记录。
            for (int other = 0; other < DeviceLanes; other++)
            {
                if (other == lane)
                    continue;
                int otherBit = LaneBit(other, slot);
                if (Get(passed, otherBit))
                {
                    Clear(passed, otherBit);
                    Clear(swallowed, otherBit);
                    Clear(held, otherBit);
                    return Pass;
                }
            }

            for (int other = 0; other < DeviceLanes; other++)
            {
                if (other == lane)
                    continue;
                int otherBit = LaneBit(other, slot);
                if (Get(swallowed, otherBit))
                {
                    Clear(swallowed, otherBit);
                    Clear(held, otherBit);
                    return Block;
                }
            }

            // 从未见过这个键的 KEYDOWN（钩子装上前就按着，或在 UAC / 管理员窗口内按下后切回普通窗口松开）：
            // 修饰键的抬起一律放行，防止系统修饰键状态卡死导致鼠标变成 Shift+点击 / Ctrl+滚轮；
            // 普通键仅在未锁定时放行，锁定时照常吞掉，避免孤立的 Enter / Space 抬起触发前台控件动作。
            return (!blockNow || IsModifierSlot(slot)) ? Pass : Block;
        }

        if (Get(held, bit))
            return (!blockNow && Get(passed, bit)) ? Pass : Block;

        Set(held, bit);

        // 快捷键在任何物理键盘上优先判定：即使这块键盘正被锁定、甚至正打到一半口令，
        // Ctrl+Alt+U 也必须可靠生效，否则用户可能把自己彻底锁在外面。
        if (vk == VK_U && IsCtrlHeld() && IsAltHeld())
        {
            Swallow(bit);
            ResetPassphraseProgress();
            return ToggleLock;
        }

        if (blockNow)
        {
            Swallow(bit);

            // 自检探针与其它非口令字符不参与 KMP，避免 F24 心跳打断已输入的口令前缀。
            int passKey = PassphraseKey(vk);
            if (passKey >= 0)
            {
                int result = AdvancePassphrase(passKey, time);
                if (result == ToggleLock)
                {
                    ResetPassphraseProgress();
                    return ToggleLock;
                }
            }

            return Block;
        }

        Clear(swallowed, bit);
        Set(passed, bit);
        return Pass;
    }

    private static int LaneBit(int lane, int slot)
    {
        return lane * BitsPerLane + (slot & 0xFF);
    }

    /// <summary>
    /// 把当前键并入 KMP 匹配；只在锁定的目标键盘上调用。
    /// 返回 ToggleLock 表示完整口令刚刚命中，其余返回 Block。
    /// </summary>
    private int AdvancePassphrase(int key, uint time)
    {
        PassSequence seq = sequence;
        if (seq == null || seq.Keys.Length == 0)
            return Block;

        if (seq != activeSequence)
        {
            activeSequence = seq;
            passIndex = 0;
            hasPassTime = false;
        }

        if (hasPassTime && unchecked(time - lastPassTime) > PassphraseTimeoutMs)
        {
            passIndex = 0;
            hasPassTime = false;
        }

        lastPassTime = time;
        hasPassTime = true;

        int[] keys = seq.Keys;
        int[] fail = seq.Fail;
        int j = passIndex;
        while (j > 0 && key != keys[j])
            j = fail[j - 1];
        if (key == keys[j])
            j++;

        if (j == keys.Length)
        {
            passIndex = 0;
            return ToggleLock;
        }

        passIndex = j;
        return Block;
    }

    private void ResetPassphraseProgress()
    {
        passIndex = 0;
        hasPassTime = false;
    }

    /// <summary>按键是否属于口令字母表：A-Z / 0-9（小键盘数字映射为主键盘数字）。</summary>
    private static int PassphraseKey(int vk)
    {
        if (vk >= 0x41 && vk <= 0x5A)
            return vk;
        if (vk >= 0x30 && vk <= 0x39)
            return vk;
        if (vk >= VK_NUMPAD0 && vk <= VK_NUMPAD9)
            return 0x30 + (vk - VK_NUMPAD0);
        return -1;
    }

    private static string Normalize(string passphrase)
    {
        if (passphrase == null)
            return DefaultPassphrase;

        string trimmed = passphrase.Trim();
        if (trimmed.Length < 4 || trimmed.Length > 16)
            return DefaultPassphrase;

        for (int i = 0; i < trimmed.Length; i++)
        {
            char c = trimmed[i];
            if (!((c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9')))
                return DefaultPassphrase;
        }

        return trimmed.ToLowerInvariant();
    }

    private static PassSequence BuildSequence(string passphrase)
    {
        int[] keys = new int[passphrase.Length];
        for (int i = 0; i < passphrase.Length; i++)
        {
            char c = passphrase[i];
            keys[i] = (c >= 'a' && c <= 'z') ? (c - 'a' + 0x41) : (c - '0' + 0x30);
        }
        return new PassSequence(keys);
    }

    private void Swallow(int bit)
    {
        // 不清理 passed：若该键上一次的 KEYDOWN 曾放行而 KEYUP 在 UAC 中丢失，
        // 系统仍认为它按着；再吞掉这次 KEYUP 会造成逻辑卡键。passed 优先放行才是正确配对。
        Set(swallowed, bit);
    }

    private bool IsCtrlHeld()
    {
        for (int lane = 0; lane < DeviceLanes; lane++)
        {
            if (Get(held, LaneBit(lane, VK_LCONTROL))
                || Get(held, LaneBit(lane, VK_RCONTROL))
                || Get(held, LaneBit(lane, VK_CONTROL)))
                return true;
        }
        return false;
    }

    private bool IsAltHeld()
    {
        for (int lane = 0; lane < DeviceLanes; lane++)
        {
            if (Get(held, LaneBit(lane, VK_LMENU))
                || Get(held, LaneBit(lane, VK_RMENU))
                || Get(held, LaneBit(lane, VK_MENU)))
                return true;
        }
        return false;
    }

    private static bool IsModifierSlot(int slot)
    {
        return (slot >= VK_LSHIFT && slot <= VK_RMENU)
            || (slot >= VK_SHIFT && slot <= VK_MENU)
            || slot == VK_LWIN
            || slot == VK_RWIN
            || slot == SlotAltGrFakeCtrl;
    }

    private static int CountBits(uint[] bits)
    {
        int count = 0;
        for (int i = 0; i < bits.Length; i++)
        {
            uint value = bits[i];
            while (value != 0)
            {
                value &= value - 1;
                count++;
            }
        }
        return count;
    }

    private static bool Get(uint[] bits, int i)
    {
        return (bits[i >> 5] & (1u << (i & 31))) != 0;
    }

    private static void Set(uint[] bits, int i)
    {
        bits[i >> 5] |= 1u << (i & 31);
    }

    private static void Clear(uint[] bits, int i)
    {
        bits[i >> 5] &= ~(1u << (i & 31));
    }
}
