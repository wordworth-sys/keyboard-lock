using System;

/// <summary>
/// 顶部悬浮胶囊等显示策略枚举。
/// </summary>
internal static class LockPolicy
{
    /// <summary>顶部悬浮胶囊的显示模式。</summary>
    public enum OsdMode
    {
        AutoHide = 0,
        PinnedWhileLocked = 1
    }
}
