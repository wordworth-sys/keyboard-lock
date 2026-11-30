using System;
using System.Drawing;

namespace KeyboardLock.Alu
{
    /// <summary>
    /// 面板配色：早年 Apple Unibody 铝合金 × iOS 6 拟物玻璃的设计 Token。
    /// 集中放在一处，方便和 UI_DESIGN_SPEC.md 逐项比对；绘制代码里不散落硬编码颜色。
    ///
    /// 所有颜色与渐变 stops 都是进程生命周期内只解析一次的静态只读值：
    /// 绘制代码每帧直接引用，不再动态解析十六进制字符串，也不再分配数组。
    /// </summary>
    internal static class AluPalette
    {
        // ---- 机身（CNC 阳极氧化铝合金）----
        public static readonly Color ChassisTop = Html("#F4F6F9");
        public static readonly Color ChassisUpper = Html("#E6EBF1");
        public static readonly Color ChassisMid = Html("#D7DDE6");
        public static readonly Color ChassisLower = Html("#C6CDD8");
        public static readonly Color ChassisBottom = Html("#B4BCC9");
        public static readonly Color ChassisBorder = Html("#747C88");
        public static readonly Color ChassisBottomRidge = Html("#98A1AE");

        public static readonly Color ChassisEdgeShadeLeft = Alpha("#19202A", 0.09);
        public static readonly Color ChassisEdgeShadeRight = Alpha("#19202A", 0.11);
        public static readonly Color ChassisEdgeLight = Alpha("#FFFFFF", 0.26);
        public static readonly Color ChassisEdgeFade = Alpha("#FFFFFF", 0.00);
        public static readonly Color ChassisBevelTop = Alpha("#FFFFFF", 0.92);
        public static readonly Color ChassisBevelSide = Alpha("#FFFFFF", 0.70);
        public static readonly Color ChassisBevelBottomLine = Alpha("#FFFFFF", 0.42);

        public static readonly Color BrushedGrainLight = Alpha("#FFFFFF", 0.045);
        public static readonly Color BrushedGrainDark = Alpha("#1C232D", 0.032);

        public static readonly Color[] ChassisStops = { ChassisTop, ChassisUpper, ChassisMid, ChassisLower, ChassisBottom };
        public static readonly float[] ChassisPositions = { 0f, 0.22f, 0.52f, 0.82f, 1f };
        public static readonly Color[] ChassisEdgeStops = { ChassisEdgeShadeLeft, ChassisEdgeLight, ChassisEdgeFade, ChassisEdgeFade, ChassisEdgeLight, ChassisEdgeShadeRight };
        public static readonly float[] ChassisEdgePositions = { 0f, 0.06f, 0.18f, 0.82f, 0.94f, 1f };

        // ---- 标题栏 ----
        public static readonly Color TitleBarTop = Alpha("#FFFFFF", 0.70);
        public static readonly Color TitleBarMiddle = Alpha("#DCE2EA", 0.42);
        public static readonly Color TitleBarBottom = Alpha("#B4BCC8", 0.34);
        public static readonly Color TitleBarBorder = Html("#8A929E");
        public static readonly Color TitleBarBevel = Alpha("#FFFFFF", 0.95);
        public static readonly Color TitleBarUnderline = Alpha("#FFFFFF", 0.80);
        public static readonly Color TitleText = Html("#242A32");
        public static readonly Color TitleTextShadow = Alpha("#FFFFFF", 0.90);

        public static readonly Color[] TitleBarStops = { TitleBarTop, TitleBarMiddle, TitleBarBottom };
        public static readonly float[] TitleBarPositions = { 0f, 0.55f, 1f };

        // ---- 窗口控制键（最小化 / 关闭）----
        public static readonly Color WinSlotTop = Html("#7A8492");
        public static readonly Color WinSlotBottom = Html("#9AA4B2");
        public static readonly Color WinSlotBorderTop = Html("#5A626E");
        public static readonly Color WinSlotBorderBottom = Alpha("#FFFFFF", 0.90);
        public static readonly Color WinSlotInnerShadow = Alpha("#000000", 0.45);
        public static readonly Color WinKeyTop = Html("#FBFCFE");
        public static readonly Color WinKeyMid = Html("#E3E8EF");
        public static readonly Color WinKeyBottom = Html("#C9D0DA");
        public static readonly Color WinKeyBorder = Html("#4A525E");
        public static readonly Color WinKeyInset = Html("#AAB3C0");
        public static readonly Color WinKeyTopLight = Alpha("#FFFFFF", 0.95);
        public static readonly Color WinGlyph = Html("#343B45");
        public static readonly Color WinKeyHoverTop = Html("#FFFFFF");
        public static readonly Color WinKeyHoverMid = Html("#F2F5F9");
        public static readonly Color WinKeyHoverBottom = Html("#DCE2EA");

        public static readonly Color CloseHoverTop = Html("#E0523B");
        public static readonly Color CloseHoverMid = Html("#C83A24");
        public static readonly Color CloseHoverBottom = Html("#AB2A16");
        public static readonly Color CloseHoverBorder = Html("#3D0F07");
        public static readonly Color CloseHoverInset = Html("#7A190A");
        public static readonly Color CloseHoverTopLight = Alpha("#FFFFFF", 0.70);
        public static readonly Color CloseHoverGlyph = Html("#FFFFFF");

        public static readonly Color[] WinSlotStops = { WinSlotTop, WinSlotBottom };
        public static readonly Color[] WinKeyStops = { WinKeyTop, WinKeyMid, WinKeyBottom };
        public static readonly Color[] WinKeyHoverStops = { WinKeyHoverTop, WinKeyHoverMid, WinKeyHoverBottom };
        public static readonly Color[] CloseHoverStops = { CloseHoverTop, CloseHoverMid, CloseHoverBottom };
        public static readonly float[] WinKeyPositions = { 0f, 0.60f, 1f };

        // ---- 凹槽模块（滑块槽 + 状态窗的共同外框）----
        public static readonly Color ModuleTop = Html("#1A1D22");
        public static readonly Color ModuleBottom = Html("#282D35");
        public static readonly Color ModuleBorderTop = Html("#0B0C0E");
        public static readonly Color ModuleBorderBottom = Alpha("#FFFFFF", 0.88);

        public static readonly Color[] ModuleStops = { ModuleTop, ModuleBottom };

        // ---- 机械滑块导轨 ----
        public static readonly Color RailTop = Html("#0D0F12");
        public static readonly Color RailBottom = Html("#1A1D22");
        public static readonly Color RailStripeLight = Alpha("#FFFFFF", 0.016);
        public static readonly Color RailStripeDark = Alpha("#000000", 0.075);
        public static readonly Color RailInnerShadow = Alpha("#000000", 0.92);
        public static readonly Color RailLabel = Html("#5C6470");

        public static readonly Color ThumbTop = Html("#FCFDFE");
        public static readonly Color ThumbMid = Html("#E8EDF3");
        public static readonly Color ThumbBottom = Html("#CFD6E0");
        public static readonly Color ThumbBorder = Html("#0B0D10");
        public static readonly Color ThumbInset = Html("#9AA3B0");
        public static readonly Color ThumbShadow = Alpha("#000000", 0.80);
        public static readonly Color ThumbTopLight = Alpha("#FFFFFF", 0.95);
        public static readonly Color ThumbText = Html("#2C333D");
        public static readonly Color ThumbTextShadow = Alpha("#FFFFFF", 0.95);
        public static readonly Color GripRidge = Html("#8D96A5");
        public static readonly Color GripRidgeHighlight = Alpha("#FFFFFF", 0.95);

        public static readonly Color[] RailStops = { RailTop, RailBottom };
        public static readonly Color[] ThumbStops = { ThumbTop, ThumbMid, ThumbBottom };
        public static readonly float[] ThumbPositions = { 0f, 0.56f, 1f };

        // ---- 状态显示窗（黑曜石玻璃）----
        public static readonly Color StatusTop = Html("#101419");
        public static readonly Color StatusBottom = Html("#181E26");
        public static readonly Color StatusBorder = Html("#090A0C");
        public static readonly Color StatusText = Html("#F4F7FA");
        public static readonly Color StatusSubUnlocked = Html("#86EFAC");
        public static readonly Color StatusSubLocked = Html("#FCA5A5");
        public static readonly Color StatusSubWarn = Html("#FCD34D");

        public static readonly Color[] StatusStops = { StatusTop, StatusBottom };
        public static readonly Color StatusGlassSpecular = Alpha("#FFFFFF", 0.10);
        public static readonly Color StatusGlassSpecularEnd = Alpha("#FFFFFF", 0.00);

        // ---- LED ----
        public static readonly Color LedBezelTop = Html("#9BA4B2");
        public static readonly Color LedBezelBottom = Html("#2C323B");
        public static readonly Color LedBezelHighlight = Alpha("#FFFFFF", 0.30);
        public static readonly Color LedBezelInnerShadow = Alpha("#000000", 0.90);
        public static readonly Color LedLensGreenCore = Html("#D1FAE5");
        public static readonly Color LedLensGreenMid = Html("#10B981");
        public static readonly Color LedLensGreenEdge = Html("#064E3B");
        public static readonly Color LedLensRedCore = Html("#FEE2E2");
        public static readonly Color LedLensRedMid = Html("#EF4444");
        public static readonly Color LedLensRedEdge = Html("#7F1D1D");
        public static readonly Color LedLensAmberCore = Html("#FEF3C7");
        public static readonly Color LedLensAmberMid = Html("#F59E0B");
        public static readonly Color LedLensAmberEdge = Html("#78350F");
        public static readonly Color LedHighlight = Alpha("#FFFFFF", 0.92);

        public static readonly Color[] LedBezelStops = { LedBezelTop, LedBezelBottom };
        public static readonly Color[] LedGreenStops = { LedLensGreenCore, LedLensGreenMid, LedLensGreenEdge };
        public static readonly Color[] LedRedStops = { LedLensRedCore, LedLensRedMid, LedLensRedEdge };
        public static readonly Color[] LedAmberStops = { LedLensAmberCore, LedLensAmberMid, LedLensAmberEdge };
        public static readonly float[] LedLensPositions = { 0f, 0.45f, 1f };

        // ---- 主操作键 ----
        public static readonly Color MainSlotTop = Html("#6E7784");
        public static readonly Color MainSlotBottom = Html("#99A3B1");
        public static readonly Color MainSlotBorderTop = Html("#525965");
        public static readonly Color MainSlotBorderBottom = Alpha("#FFFFFF", 0.92);

        public static readonly Color MainKeyTop = Html("#FDFEFF");
        public static readonly Color MainKeyMid = Html("#EEF2F7");
        public static readonly Color MainKeyBottom = Html("#DAE1EB");
        public static readonly Color MainKeyBorder = Html("#454C56");
        public static readonly Color MainKeyInset = Html("#B0B9C6");
        public static readonly Color MainKeyTopLight = Alpha("#FFFFFF", 0.95);
        public static readonly Color MainKeyText = Html("#262C34");
        public static readonly Color MainKeyTextShadow = Alpha("#FFFFFF", 0.92);
        public static readonly Color MainKeyDisabledText = Html("#7A828D");
        public static readonly Color MainKeyHoverTint = Alpha("#FFFFFF", 0.30);

        public static readonly Color MainKeyLockedTop = Html("#E6533C");
        public static readonly Color MainKeyLockedMid = Html("#CD3922");
        public static readonly Color MainKeyLockedBottom = Html("#A82612");
        public static readonly Color MainKeyLockedBorder = Html("#3D0F07");
        public static readonly Color MainKeyLockedInset = Html("#7A190A");
        public static readonly Color MainKeyLockedGlow = Alpha("#FFE0DA", 0.65);
        public static readonly Color MainKeyLockedTopLight = Alpha("#FFE0DA", 0.65);
        public static readonly Color MainKeyLockedTextShadow = Alpha("#5A0F05", 0.82);

        public static readonly Color[] MainSlotStops = { MainSlotTop, MainSlotBottom };
        public static readonly Color[] MainKeyStops = { MainKeyTop, MainKeyMid, MainKeyBottom };
        public static readonly float[] MainKeyPositions = { 0f, 0.55f, 1f };
        public static readonly Color[] MainKeyLockedStops = { MainKeyLockedTop, MainKeyLockedMid, MainKeyLockedBottom };
        public static readonly float[] MainKeyLockedPositions = { 0f, 0.58f, 1f };

        // ---- 页脚键帽 ----
        public static readonly Color KeyWellFill = Html("#6D7785");
        public static readonly Color KeyWellBorderTop = Html("#555D69");
        public static readonly Color KeyWellBorderBottom = Alpha("#FFFFFF", 0.90);
        public static readonly Color KeyWellInnerShadow = Alpha("#000000", 0.48);
        public static readonly Color KeycapTop = Html("#F9FAFC");
        public static readonly Color KeycapMid = Html("#E1E7EF");
        public static readonly Color KeycapBottom = Html("#C6CFDC");
        public static readonly Color KeycapBorder = Html("#48505C");
        public static readonly Color KeycapShadow = Alpha("#000000", 0.30);
        public static readonly Color KeycapTopLight = Alpha("#FFFFFF", 0.95);
        public static readonly Color KeycapFaceTop = Html("#E1E7EF");
        public static readonly Color KeycapFaceBottom = Html("#F9FAFC");
        public static readonly Color KeycapFaceShadow = Alpha("#0F172A", 0.14);
        public static readonly Color KeycapFaceEdge = Alpha("#FFFFFF", 0.95);
        public static readonly Color KeycapText = Html("#2B323C");
        public static readonly Color KeycapTextShadow = Alpha("#FFFFFF", 0.95);
        public static readonly Color PlusSign = Html("#4F5864");
        public static readonly Color PlusSignShadow = Alpha("#FFFFFF", 0.88);
        public static readonly Color EngravedNote = Html("#4B535F");
        public static readonly Color EngravedNoteShadow = Alpha("#FFFFFF", 0.90);

        public static readonly Color[] KeycapStops = { KeycapTop, KeycapMid, KeycapBottom };
        public static readonly float[] KeycapPositions = { 0f, 0.70f, 1f };
        public static readonly Color[] KeycapFaceStops = { KeycapFaceTop, KeycapFaceBottom };

        // ---- 方案 B：同心圆电源拨盘 ----
        public static readonly Color DialGrooveTop = Html("#20252C");
        public static readonly Color DialGrooveBottom = Html("#3A414B");
        public static readonly Color DialGrooveInnerShadow = Alpha("#000000", 0.85);
        public static readonly Color DialGrooveLip = Alpha("#FFFFFF", 0.42);

        public static readonly Color RingGreenGroove = Html("#0A4A33");
        public static readonly Color RingGreen = Html("#10B981");
        public static readonly Color RingGreenInner = Html("#A7F3D0");
        public static readonly Color RingRedGroove = Html("#5E1212");
        public static readonly Color RingRed = Html("#EF4444");
        public static readonly Color RingRedInner = Html("#FECACA");
        public static readonly Color RingAmberGroove = Html("#5A2A05");
        public static readonly Color RingAmber = Html("#F59E0B");
        public static readonly Color RingAmberInner = Html("#FEF3C7");

        public static readonly Color DialMetalTop = Html("#EEF2F6");
        public static readonly Color DialMetalUpper = Html("#E1E6EE");
        public static readonly Color DialMetalMid = Html("#CFD6E1");
        public static readonly Color DialMetalBottom = Html("#BDC6D3");
        public static readonly Color DialMetalEdge = Html("#737C88");
        public static readonly Color DialMetalHighlight = Alpha("#FFFFFF", 0.92);
        public static readonly Color DialMetalShadow = Alpha("#000000", 0.36);

        public static readonly Color DialText = Html("#38414E");
        public static readonly Color DialTextShadow = Alpha("#FFFFFF", 0.72);
        public static readonly Color DialLockedText = Html("#C42018");
        public static readonly Color DialLockedTextShadow = Alpha("#FFFFFF", 0.42);
        public static readonly Color DialDisabledText = Html("#6B7280");
        public static readonly Color DialIcon = Html("#343C48");
        public static readonly Color DialLockedIcon = Html("#4B1416");
        public static readonly Color DialKeyhole = Html("#EF4444");
        public static readonly Color DialWarmEdge = Alpha("#FF8E7A", 0.38);

        // ---- 方案 B：三段药丸范围拨钮 ----
        public static readonly Color ScopeShellTop = Html("#8C95A2");
        public static readonly Color ScopeShellBottom = Html("#C8CFD9");
        public static readonly Color ScopeShellBorder = Html("#5B636F");
        public static readonly Color ScopeShellLip = Alpha("#FFFFFF", 0.88);
        public static readonly Color ScopeSelectedTop = Html("#AEB9C8");
        public static readonly Color ScopeSelectedBottom = Html("#D6DEE8");
        public static readonly Color ScopeSelectedInnerShadow = Alpha("#0F172A", 0.34);
        public static readonly Color ScopeUnselectedTop = Html("#F6F8FB");
        public static readonly Color ScopeUnselectedMid = Html("#E1E7EF");
        public static readonly Color ScopeUnselectedBottom = Html("#CBD3DE");
        public static readonly Color ScopeUnselectedBorder = Html("#6A727E");
        public static readonly Color ScopeTextSelected = Html("#1D232B");
        public static readonly Color ScopeTextUnselected = Html("#4B5563");
        public static readonly Color ScopeDisabledTop = Html("#D2D7DE");
        public static readonly Color ScopeDisabledMid = Html("#C6CCD4");
        public static readonly Color ScopeDisabledBottom = Html("#B7BFC9");
        public static readonly Color ScopeTextDisabled = Html("#8A93A0");
        public static readonly Color ScopeDisabledShadow = Alpha("#FFFFFF", 0.40);
        public static readonly Color ScopeDisabledGlyph = Alpha("#6F7887", 0.85);
        public static readonly Color ScopeDotGreen = Html("#10B981");
        public static readonly Color ScopeDotRed = Html("#EF4444");
        public static readonly Color ScopeHoverTint = Alpha("#FFFFFF", 0.30);
        public static readonly Color ScopeHoverTintDisabled = Alpha("#FFFFFF", 0.06);

        public static readonly Color[] ScopeSelectedStops = { ScopeSelectedTop, ScopeSelectedBottom };
        public static readonly Color[] ScopeUnselectedStops = { ScopeUnselectedTop, ScopeUnselectedMid, ScopeUnselectedBottom };
        public static readonly Color[] ScopeDisabledStops = { ScopeDisabledTop, ScopeDisabledMid, ScopeDisabledBottom };

        // ---- 顶部悬浮胶囊 OSD ----
        public static readonly Color OsdShellTop = Alpha("#F6F8FB", 0.94);
        public static readonly Color OsdShellBottom = Alpha("#DCE2EB", 0.92);
        public static readonly Color OsdShellEdge = Alpha("#5C6470", 0.55);
        public static readonly Color OsdInnerEdge = Alpha("#FFFFFF", 0.85);
        public static readonly Color OsdText = Html("#242A32");
        public static readonly Color OsdSubText = Html("#5A6370");
        public static readonly Color OsdTagFill = Alpha("#000000", 0.07);
        public static readonly Color OsdDivider = Alpha("#0F172A", 0.12);

        public static readonly Color OsdButtonTop = Html("#FDFEFF");
        public static readonly Color OsdButtonMid = Html("#EEF2F7");
        public static readonly Color OsdButtonBottom = Html("#DDE3EB");
        public static readonly Color OsdButtonHoverTop = Html("#FFFFFF");
        public static readonly Color OsdButtonHoverMid = Html("#F5F8FC");
        public static readonly Color OsdButtonHoverBottom = Html("#E6EBF2");
        public static readonly Color OsdButtonBorder = Html("#7A8390");
        public static readonly Color OsdButtonText = Html("#2B323C");
        public static readonly Color OsdUnlockText = Html("#B3261E");

        public static readonly Color OsdMiniTop = Alpha("#2E343C", 0.92);
        public static readonly Color OsdMiniBottom = Alpha("#1B2027", 0.94);
        public static readonly Color OsdMiniEdge = Alpha("#FFFFFF", 0.16);
        public static readonly Color OsdMiniText = Html("#F3F5F8");
        public static readonly Color OsdMiniSub = Html("#A9B1BD");
        public static readonly Color OsdMiniButtonHover = Alpha("#FFFFFF", 0.16);
        public static readonly Color OsdMiniButtonPressed = Alpha("#FFFFFF", 0.24);
        public static readonly Color OsdTagLocked = Html("#9F2D20");
        public static readonly Color OsdTagUnlocked = Html("#287A55");
        public static readonly Color OsdTagWarn = Html("#8A5A00");

        public static readonly Color[] OsdShellStops = { OsdShellTop, OsdShellBottom };
        public static readonly Color[] OsdButtonStops = { OsdButtonTop, OsdButtonMid, OsdButtonBottom };
        public static readonly Color[] OsdButtonHoverStops = { OsdButtonHoverTop, OsdButtonHoverMid, OsdButtonHoverBottom };
        public static readonly Color[] OsdMiniStops = { OsdMiniTop, OsdMiniBottom };

        // ---- 通用 ----
        public static readonly Color ShadowStrong = Alpha("#000000", 0.88);
        public static readonly Color ShadowMedium = Alpha("#000000", 0.52);
        public static readonly Color ShadowSoft = Alpha("#000000", 0.36);
        public static readonly Color ShadowWeak = Alpha("#000000", 0.28);

        /// <summary>两段渐变最常用的位置表：首尾。</summary>
        public static readonly float[] TwoStopPositions = { 0f, 1f };

        /// <summary>三段渐变（金属键帽）的常用位置表。</summary>
        public static readonly float[] ThreeStopPositions = { 0f, 0.55f, 1f };

        /// <summary>CSS 十六进制色（含 #）→ Color。</summary>
        public static Color Html(string hex)
        {
            return ColorTranslator.FromHtml(hex);
        }

        /// <summary>给 CSS 十六进制色附加透明度（alpha 取 0~1）。</summary>
        public static Color Alpha(string hex, double alpha)
        {
            Color c = ColorTranslator.FromHtml(hex);
            int a = (int)Math.Round(Math.Max(0.0, Math.Min(1.0, alpha)) * 255.0);
            return Color.FromArgb(a, c.R, c.G, c.B);
        }
    }
}
