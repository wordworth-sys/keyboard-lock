namespace KeyboardLock.Alu
{
    /// <summary>面板的三种状态。</summary>
    public enum AluPanelState
    {
        /// <summary>未锁定。</summary>
        Unlocked,

        /// <summary>已锁定。</summary>
        Locked,

        /// <summary>键盘钩子安装失败，锁定功能不可用。</summary>
        Unavailable
    }

    /// <summary>方案 B 面板上可交互区域的命中结果。</summary>
    public enum AluHitTarget
    {
        None,
        /// <summary>标题栏（拖动窗口）。</summary>
        TitleBar,
        /// <summary>最小化。</summary>
        Minimize,
        /// <summary>关闭到托盘。</summary>
        CloseToTray,
        /// <summary>中央车削电源圆盘（点击切换锁定）。</summary>
        Dial,
        /// <summary>范围药丸：仅锁内置。</summary>
        ScopeBuiltIn,
        /// <summary>范围药丸：锁定全部。</summary>
        ScopeAll,
        /// <summary>范围药丸：仅锁外接。</summary>
        ScopeExternal
    }

    /// <summary>三段药丸的纯交互判定：不依赖 GDI+，面板与测试共用同一套规则。</summary>
    internal static class AluScopePolicy
    {
        /// <summary>免驱动模式只有「全部键盘」可直选；内置/外接点击应弹出驱动引导。</summary>
        public static bool ShouldRequestGuide(bool perDeviceSupported, AluHitTarget target)
        {
            if (perDeviceSupported)
                return false;
            return target == AluHitTarget.ScopeBuiltIn || target == AluHitTarget.ScopeExternal;
        }
    }
}
