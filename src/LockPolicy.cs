using System;

/// <summary>
/// 锁定策略的纯函数层：配置模式 → 实际生效范围，以及「某类键盘在当前范围下是否应被吞掉」。
/// 不依赖 Win32、不持有状态，钩子热路径与单元测试共用同一套判定，避免两处逻辑漂移。
/// </summary>
internal static class LockPolicy
{
    /// <summary>配置里的锁定模式（托盘菜单可切换）。</summary>
    public enum LockMode
    {
        /// <summary>智能自动：内置 + 外接同时存在时仅锁内置，否则锁全部。</summary>
        Auto = 0,
        BuiltInOnly = 1,
        AllKeyboards = 2,
        ExternalOnly = 3
    }

    /// <summary>当前实际生效的锁定范围（由 <see cref="ResolveScope"/> 从模式与设备拓扑算出）。</summary>
    public enum LockScope
    {
        AllKeyboards = 0,
        BuiltInOnly = 1,
        ExternalOnly = 2
    }

    /// <summary>顶部悬浮胶囊的显示模式。</summary>
    public enum OsdMode
    {
        AutoHide = 0,
        PinnedWhileLocked = 1
    }

    /// <summary>
    /// 设备分类。Unknown 仅在设备树完全无法解析时出现；出于「不把用户唯一的外接主键盘锁死」的
    /// 安全回退，Unknown 在分流策略中按 External 对待。
    /// </summary>
    public enum RawKeyboardKind
    {
        BuiltIn = 0,
        External = 1,
        Virtual = 2,
        Unknown = 3
    }

    /// <summary>
    /// 计算实际生效范围。
    /// Auto：内置与外接同时存在 → 仅锁内置（保证外接键盘可继续操作）；
    /// 只有内置（笔记本合盖外接、或纯内置）→ 锁全部；台式机只有外接 → 锁全部。
    /// </summary>
    public static LockScope ResolveScope(LockMode mode, bool hasBuiltIn, bool hasExternal)
    {
        if (mode == LockMode.BuiltInOnly)
            return LockScope.BuiltInOnly;
        if (mode == LockMode.AllKeyboards)
            return LockScope.AllKeyboards;
        if (mode == LockMode.ExternalOnly)
            return LockScope.ExternalOnly;

        return (hasBuiltIn && hasExternal) ? LockScope.BuiltInOnly : LockScope.AllKeyboards;
    }

    /// <summary>
    /// 结合输入后端能力解析实际生效范围。免驱动低级钩子无法区分物理键盘来源，
    /// 只能锁全部；此时绝不按配置模式假装只锁内置/外接。
    /// </summary>
    public static LockScope ResolveEffectiveScope(LockMode mode, bool hasBuiltIn, bool hasExternal,
        bool perDeviceRoutingAvailable)
    {
        if (!perDeviceRoutingAvailable)
            return LockScope.AllKeyboards;
        return ResolveScope(mode, hasBuiltIn, hasExternal);
    }

    /// <summary>当前范围下，这类键盘的按键是否应被吞掉。</summary>
    public static bool ShouldBlock(RawKeyboardKind kind, LockScope scope)
    {
        bool isExternal = kind == RawKeyboardKind.External
            || kind == RawKeyboardKind.Virtual
            || kind == RawKeyboardKind.Unknown;

        if (scope == LockScope.AllKeyboards)
            return true;
        if (scope == LockScope.BuiltInOnly)
            return !isExternal;
        return isExternal; // ExternalOnly
    }

    /// <summary>托盘/OSD 用的中文范围标签。</summary>
    public static string ScopeLabel(LockScope scope)
    {
        if (scope == LockScope.BuiltInOnly)
            return "仅锁内置";
        if (scope == LockScope.ExternalOnly)
            return "仅锁外接";
        return "全部键盘";
    }

    /// <summary>托盘菜单用的模式标签。</summary>
    public static string ModeLabel(LockMode mode)
    {
        if (mode == LockMode.BuiltInOnly)
            return "仅锁内置键盘";
        if (mode == LockMode.AllKeyboards)
            return "锁定全部键盘";
        if (mode == LockMode.ExternalOnly)
            return "仅锁外接键盘";
        return "智能自动";
    }
}
