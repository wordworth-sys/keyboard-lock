// 方案 B（288×308）渲染、命中、局部重绘与 OSD 离屏测试。
// 纯内存 GDI+，不建窗、不装钩子。运行：.\tests\run-tests.ps1
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using KeyboardLock.Alu;

internal static class AluRenderTests
{
    private static int failures;

    private static void Main(string[] args)
    {
        if (args != null && args.Length > 0 && args[0] == "--export-png")
        {
            string dir = args.Length > 1
                ? args[1]
                : Path.Combine(Environment.CurrentDirectory, "tests", "snapshots");
            ExportAll(dir);
            return;
        }

        var tests = new List<KeyValuePair<string, Action>>
        {
            Case("V1 288×308 几何：圆盘 142/126/114、药丸 248×34、页脚居中", TestMetricsGeometry),
            Case("V2 三态同心光导环主色：绿 / 宝石红 / 琥珀", TestRingColors),
            Case("V3 车削金属圆键：冷银反光、锁定态红字、状态差异", TestDialMetalFace),
            Case("V4 圆形命中与三段药丸分区：圆外四角不误触", TestDialAndScopeHitTesting),
            Case("V5 药丸选中段下沉 + 绿/红状态点，其余段凸起", TestScopeBarSelectedState),
            Case("V6 标题栏/药丸/键帽圆角外零溢出", TestRoundedCornerNoSpill),
            Case("V7 标题栏恒定为「键盘锁」：锁/解标题区逐像素一致", TestTitleConstant),
            Case("V8 局部重绘（圆盘悬停/窗口键/药丸悬停/呼吸）与全量零差异", TestPartialRepaintConsistency),
            Case("V9 100%/150% DPI 等比与命中", TestHighDpiAndHitTesting),
            Case("T1 文字测量正确计入空格宽度", TestTextSpaceMeasurement),
            Case("E1 缓动曲线边界与单调性", TestEasingCurves),
            Case("E2 AluTween 时间戳求值与终点收敛", TestTweenEvaluation),
            Case("E3 AluAnimator 收敛后 IsAnimating == false，零时长立即到位", TestAnimatorSettles),
            Case("E4 SnapToTargets 隐藏收尾：收敛终值、停表", TestAnimatorSnap),
            Case("E5 已处于目标值时再调 AnimateToAt 不启动时钟", TestAnimatorNoOpDoesNotStartClock),
            Case("O1 OSD 展开胶囊 100%：四角透明、边缘半透明、内部不透明", TestOsdExpandedAlpha),
            Case("O2 OSD 迷你胶囊 150%：尺寸等比、四角透明、红色 LED", TestOsdMiniHighDpi),
            Case("O3 OSD 未锁定绿色 LED、按钮命中区在胶囊内", TestOsdUnlockedLedAndHitArea),
            Case("O4 多屏异构 DPI 坐标纯函数（负坐标/150%/滑出偏移）", TestOsdWindowOrigin),
            Case("O5 未锁定/已锁定 OSD 外尺寸与状态药丸矩形严格一致", TestOsdDualStateSymmetry),
            Case("O6 全部 OSD 状态与 100%/150% 下药丸文字不溢出、不碰按钮", TestOsdTagFitsEveryState),
            Case("P1 免驱动模式：内置/外接磨砂禁用态、全部选中、悬停弱反馈", TestPerDeviceDisabledScopeBar),
            Case("P2 免驱动模式：内置/外接点击转驱动引导而非切换范围", TestPerDeviceGuideDecision),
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
            ? "\nAll " + tests.Count + " render tests passed."
            : "\n" + failures + " render assertion(s) failed.");
        Environment.Exit(failures == 0 ? 0 : 1);
    }

    private static void ExportAll(string directory)
    {
        Directory.CreateDirectory(directory);
        Size at100 = new Size(288, 308);
        Size at150 = new Size(432, 462);

        ExportPanel(directory, "panel-100-unlocked", at100, AluPanelState.Unlocked,
            LockPolicy.LockScope.BuiltInOnly, 0f, 0f, 0f, 0f, 0f, 0f, -1);
        ExportPanel(directory, "panel-100-locked", at100, AluPanelState.Locked,
            LockPolicy.LockScope.BuiltInOnly, 0f, 0f, 1f, 0.7f, 0f, 0f, -1);
        ExportPanel(directory, "panel-100-all-locked", at100, AluPanelState.Locked,
            LockPolicy.LockScope.AllKeyboards, 0f, 0f, 1f, 0.3f, 0f, 0f, -1);
        ExportPanel(directory, "panel-100-external-locked", at100, AluPanelState.Locked,
            LockPolicy.LockScope.ExternalOnly, 0f, 0f, 1f, 0.9f, 0f, 0f, -1);
        ExportPanel(directory, "panel-100-unavailable", at100, AluPanelState.Unavailable,
            LockPolicy.LockScope.AllKeyboards, 0f, 0f, 0f, 0f, 0f, 0f, -1);
        ExportPanel(directory, "panel-100-dial-hover", at100, AluPanelState.Unlocked,
            LockPolicy.LockScope.BuiltInOnly, 1f, 0f, 0f, 0f, 0f, 0f, -1);
        ExportPanel(directory, "panel-100-dial-pressed", at100, AluPanelState.Unlocked,
            LockPolicy.LockScope.BuiltInOnly, 1f, 1f, 0f, 0f, 0f, 0f, -1);
        ExportPanel(directory, "panel-100-scope-hover", at100, AluPanelState.Unlocked,
            LockPolicy.LockScope.BuiltInOnly, 0f, 0f, 0f, 0f, 0f, 0f, 2);
        ExportPanelPerDevice(directory, "panel-100-nodriver-unlocked", at100, AluPanelState.Unlocked,
            LockPolicy.LockScope.AllKeyboards, false, -1);
        ExportPanelPerDevice(directory, "panel-100-nodriver-locked", at100, AluPanelState.Locked,
            LockPolicy.LockScope.AllKeyboards, false, 0);

        ExportPanel(directory, "panel-150-unlocked", at150, AluPanelState.Unlocked,
            LockPolicy.LockScope.BuiltInOnly, 0f, 0f, 0f, 0f, 0f, 0f, -1);
        ExportPanel(directory, "panel-150-locked", at150, AluPanelState.Locked,
            LockPolicy.LockScope.BuiltInOnly, 0f, 0f, 1f, 0.7f, 0f, 0f, -1);
        ExportPanel(directory, "panel-150-all-locked", at150, AluPanelState.Locked,
            LockPolicy.LockScope.AllKeyboards, 0f, 0f, 1f, 0.4f, 0f, 0f, -1);
        ExportPanel(directory, "panel-150-unavailable", at150, AluPanelState.Unavailable,
            LockPolicy.LockScope.AllKeyboards, 0f, 0f, 0f, 0f, 0f, 0f, -1);
        ExportPanelPerDevice(directory, "panel-150-nodriver-locked", at150, AluPanelState.Locked,
            LockPolicy.LockScope.AllKeyboards, false, -1);

        ExportOsd(directory, "osd-auto-locked-light", false, 1f, true, true, "仅锁内置", false, 0f, Color.FromArgb(0xF2, 0xF4, 0xF7));
        ExportOsd(directory, "osd-auto-locked-dark", false, 1f, true, true, "仅锁内置", false, 0f, Color.FromArgb(0x1B, 0x1D, 0x21));
        ExportOsd(directory, "osd-auto-unlocked-light", false, 1f, false, true, "全部键盘", true, 0f, Color.FromArgb(0xF2, 0xF4, 0xF7));
        ExportOsd(directory, "osd-mini-locked-dark", true, 1f, true, true, "全部键盘", true, 0.2f, Color.FromArgb(0x1B, 0x1D, 0x21));
        ExportOsd(directory, "osd-mini-locked-150", true, 1.5f, true, true, "仅锁内置", true, 0.6f, Color.FromArgb(0x1B, 0x1D, 0x21));
        ExportOsd(directory, "osd-auto-unlocked-150-light", false, 1.5f, false, true, "全部键盘", false, 0f, Color.FromArgb(0xF2, 0xF4, 0xF7));
        ExportOsd(directory, "osd-auto-locked-150-light", false, 1.5f, true, true, "仅锁内置", false, 0f, Color.FromArgb(0xF2, 0xF4, 0xF7));

        Console.WriteLine("Exported Plan B snapshots to " + directory);
    }

    private static void ExportPanel(string directory, string name, Size size, AluPanelState state,
        LockPolicy.LockScope scope, float hover, float press, float lockProgress, float breath,
        float hoverMin, float hoverClose, int hoverScope)
    {
        using (AluPanelRenderer r = new AluPanelRenderer())
        using (Bitmap bmp = new Bitmap(size.Width, size.Height, PixelFormat.Format32bppArgb))
        {
            r.State = state;
            r.Scope = scope;
            r.DialHover = hover;
            r.DialPress = press;
            r.LockProgress = lockProgress;
            r.LedBreath = breath;
            r.HoverMinimize = hoverMin;
            r.HoverClose = hoverClose;
            r.HoverScopeSegment = hoverScope;

            using (Graphics g = Graphics.FromImage(bmp))
            {
                g.Clear(Color.FromArgb(0xE9, 0xEC, 0xF1));
                r.Draw(g, size, new Rectangle(Point.Empty, size));
            }

            bmp.Save(Path.Combine(directory, name + ".png"), ImageFormat.Png);
        }
    }

    private static void ExportPanelPerDevice(string directory, string name, Size size, AluPanelState state,
        LockPolicy.LockScope scope, bool perDeviceSupported, int hoverScope)
    {
        using (AluPanelRenderer r = new AluPanelRenderer())
        using (Bitmap bmp = new Bitmap(size.Width, size.Height, PixelFormat.Format32bppArgb))
        {
            r.State = state;
            r.Scope = scope;
            r.PerDeviceSupported = perDeviceSupported;
            r.LockProgress = state == AluPanelState.Locked ? 1f : 0f;
            r.LedBreath = state == AluPanelState.Locked ? 0.6f : 0f;
            r.HoverScopeSegment = hoverScope;

            using (Graphics g = Graphics.FromImage(bmp))
            {
                g.Clear(Color.FromArgb(0xE9, 0xEC, 0xF1));
                r.Draw(g, size, new Rectangle(Point.Empty, size));
            }

            bmp.Save(Path.Combine(directory, name + ".png"), ImageFormat.Png);
        }
    }

    private static void ExportOsd(string directory, string name, bool mini, float scale, bool locked,
        bool available, string scope, bool hover, float breath, Color background)
    {
        using (Bitmap capsule = RenderOsd(mini, scale, locked, available, scope, hover, breath))
        using (Bitmap canvas = new Bitmap(capsule.Width, capsule.Height, PixelFormat.Format32bppArgb))
        {
            using (Graphics g = Graphics.FromImage(canvas))
            {
                g.Clear(background);
                g.DrawImageUnscaled(capsule, 0, 0);
            }
            canvas.Save(Path.Combine(directory, name + ".png"), ImageFormat.Png);
        }
    }

    private static void TestMetricsGeometry()
    {
        AluMetrics m = AluMetrics.FromSize(new Size(288, 308));
        Check(Math.Abs(m.DialOuter.Width - 142f) < 0.01f, "outer dial must be 142dp, got " + m.DialOuter.Width);
        Check(Math.Abs(m.DialRing.Width - 126f) < 0.01f, "light guide ring must be 126dp, got " + m.DialRing.Width);
        Check(Math.Abs(m.DialDisc.Width - 114f) < 0.01f, "metal disc must be 114dp, got " + m.DialDisc.Width);
        Check(Math.Abs(m.DialCenter.X - 144f) < 0.01f && Math.Abs(m.DialCenter.Y - 122f) < 0.01f,
            "dial center must be (144,122)");
        Check(Math.Abs(m.ScopeBar.Width - 248f) < 0.01f && Math.Abs(m.ScopeBar.Height - 34f) < 0.01f,
            "scope bar must be 248×34");
        Check(Math.Abs(m.ScopeBar.Y - 212f) < 0.01f, "scope bar y must be 212");
        Check(Math.Abs(m.Footer.Y - 260f) < 0.01f, "footer y must be 260");
    }

    private static void TestRingColors()
    {
        Size size = new Size(288, 308);
        using (Bitmap unlocked = RenderPanel(size, AluPanelState.Unlocked))
        using (Bitmap locked = RenderPanel(size, AluPanelState.Locked))
        using (Bitmap unavailable = RenderPanel(size, AluPanelState.Unavailable))
        {
            AluMetrics m = AluMetrics.FromSize(size);
            int x = (int)m.DialCenter.X;
            int y = (int)(m.DialRing.Bottom - 1);

            Color green = unlocked.GetPixel(x, y);
            Color red = locked.GetPixel(x, y);
            Color amber = unavailable.GetPixel(x, y);

            Check(green.G > green.R + 40 && green.G > green.B + 20, "unlocked ring must be emerald, got " + Fmt(green));
            Check(red.R > red.G + 40 && red.R > red.B + 40, "locked ring must be ruby red, got " + Fmt(red));
            Check(amber.R > amber.B + 40 && amber.G > amber.B + 20, "unavailable ring must be amber, got " + Fmt(amber));
        }
    }

    private static void TestDialMetalFace()
    {
        Size size = new Size(288, 308);
        using (Bitmap unlocked = RenderPanel(size, AluPanelState.Unlocked))
        using (Bitmap locked = RenderPanel(size, AluPanelState.Locked))
        {
            AluMetrics m = AluMetrics.FromSize(size);
            int metalX = (int)(m.DialCenter.X - 36);
            int metalY = (int)m.DialCenter.Y;
            Color metal = unlocked.GetPixel(metalX, metalY);
            Check(metal.R > 120 && metal.G > 125 && metal.B > 130,
                "turned metal disc must stay bright silver, got " + Fmt(metal));
            Check(Math.Abs(metal.R - metal.B) < 50, "disc must be cool silver rather than colored");

            int redPixels = 0;
            Rectangle disc = Rectangle.Round(m.DialDisc);
            for (int y = disc.Top; y < disc.Bottom; y += 2)
            {
                for (int x = disc.Left; x < disc.Right; x += 2)
                {
                    Color c = locked.GetPixel(x, y);
                    if (c.R > 140 && c.R > c.G + 45 && c.R > c.B + 45)
                        redPixels++;
                }
            }
            Check(redPixels > 20, "locked disc must contain red label / keyhole pixels, got " + redPixels);

            int diff = CountDiffPixels(unlocked, locked, disc);
            Check(diff > 200, "locked disc must differ visibly from unlocked, diff=" + diff);
        }
    }

    private static void TestDialAndScopeHitTesting()
    {
        Size size = new Size(288, 308);
        using (AluPanelRenderer r = new AluPanelRenderer())
        using (Bitmap bmp = new Bitmap(size.Width, size.Height))
        using (Graphics g = Graphics.FromImage(bmp))
        {
            r.State = AluPanelState.Unlocked;
            r.Draw(g, size, new Rectangle(Point.Empty, size));

            AluMetrics m = r.Metrics;
            Check(r.HitTest(new Point(144, 122)) == AluHitTarget.Dial, "dial center must hit Dial");
            Check(r.HitTest(new Point(144, 55)) == AluHitTarget.Dial, "dial top must hit Dial");
            Check(r.HitTest(new Point(75, 53)) != AluHitTarget.Dial, "dial bounding-box corner must not hit Dial");

            int y = (int)(m.ScopeBar.Top + m.ScopeBar.Height / 2f);
            Check(r.HitTest(new Point((int)(m.ScopeBar.Left + 40), y)) == AluHitTarget.ScopeBuiltIn, "segment 0 hit");
            Check(r.HitTest(new Point((int)(m.ScopeBar.Left + 124), y)) == AluHitTarget.ScopeAll, "segment 1 hit");
            Check(r.HitTest(new Point((int)(m.ScopeBar.Left + 208), y)) == AluHitTarget.ScopeExternal, "segment 2 hit");
        }
    }

    private static void TestScopeBarSelectedState()
    {
        Size size = new Size(288, 308);
        using (Bitmap builtIn = RenderPanel(size, AluPanelState.Unlocked, LockPolicy.LockScope.BuiltInOnly))
        using (Bitmap all = RenderPanel(size, AluPanelState.Unlocked, LockPolicy.LockScope.AllKeyboards))
        {
            AluMetrics m = AluMetrics.FromSize(size);
            int y = (int)(m.ScopeBar.Top + m.ScopeBar.Height / 2f);
            int seg0Left = (int)(m.ScopeBar.Left + 8);
            int seg0Mid = (int)(m.ScopeBar.Left + m.ScopeSegmentWidth * 0.55f);
            int seg1Left = (int)(m.ScopeBar.Left + m.ScopeSegmentWidth + 8);
            int seg1Mid = (int)(m.ScopeBar.Left + m.ScopeSegmentWidth * 1.55f);

            bool foundDot0 = HasGreenDotPixel(builtIn, seg0Left, seg0Mid, y - 3, y + 3);
            Check(foundDot0, "built-in selected segment must contain centered green dot");

            bool foundDot1 = HasGreenDotPixel(all, seg1Left, seg1Mid, y - 3, y + 3);
            Check(foundDot1, "all-keyboards selected segment must contain centered green dot");

            // 一体三段药丸中缝验证：段 0 与段 1 交界上/下沿（Top+4, Bottom-4）绝不露出背景壳色灰缝
            int seamX = (int)Math.Round(m.ScopeBar.Left + m.ScopeSegmentWidth);
            Color seamTop = builtIn.GetPixel(seamX, (int)(m.ScopeBar.Top + 4));
            Color bgRef = builtIn.GetPixel((int)(m.ScopeBar.Left + m.ScopeSegmentWidth), (int)(m.ScopeBar.Top - 6));
            Check(ColorDistance(seamTop, bgRef) > 25,
                "unified scope pill must not leave V-notch background gap at seam, seam=" + Fmt(seamTop) + " bg=" + Fmt(bgRef));

            Color selectedFill = builtIn.GetPixel((int)(m.ScopeBar.Left + 24), (int)(m.ScopeBar.Top + 6));
            Color unselectedFill = builtIn.GetPixel((int)(m.ScopeBar.Left + m.ScopeSegmentWidth + 24), (int)(m.ScopeBar.Top + 6));
            Check(selectedFill.R != unselectedFill.R || selectedFill.G != unselectedFill.G,
                "selected segment must differ from unselected satin key");
        }
    }

    private static bool HasGreenDotPixel(Bitmap bmp, int xStart, int xEnd, int yStart, int yEnd)
    {
        for (int y = yStart; y <= yEnd; y++)
            for (int x = xStart; x <= xEnd; x++)
            {
                Color c = bmp.GetPixel(x, y);
                if (c.G > c.R + 40 && c.G > 150)
                    return true;
            }
        return false;
    }

    private static void TestRoundedCornerNoSpill()
    {
        Size size = new Size(288, 308);
        using (Bitmap bmp = RenderPanel(size, AluPanelState.Locked))
        {
            AluMetrics m = AluMetrics.FromSize(size);
            CheckCornerIsBackground(bmp, (int)(m.WinSlot.Left + 1), 9,
                (int)(m.WinSlot.Left - 4), 9, "WinSlot top-left");
            CheckCornerIsBackground(bmp, (int)(m.ScopeBar.Left + 1), (int)(m.ScopeBar.Top + 1),
                (int)(m.ScopeBar.Left - 5), (int)(m.ScopeBar.Top + 1), "ScopeBar top-left");
            CheckCornerIsBackground(bmp, (int)(m.Footer.Left + 1), (int)(m.Footer.Top + 1),
                (int)(m.Footer.Left - 5), (int)(m.Footer.Top + 1), "Footer well top-left");
            CheckCornerIsBackground(bmp, (int)(m.DialOuter.Left + 1), (int)(m.DialOuter.Top + 1),
                (int)(m.DialOuter.Left - 5), (int)(m.DialOuter.Top - 5), "Dial bounding-box corner");
        }
    }

    private static void TestTitleConstant()
    {
        Size size = new Size(288, 308);
        using (Bitmap unlocked = RenderPanel(size, AluPanelState.Unlocked))
        using (Bitmap locked = RenderPanel(size, AluPanelState.Locked))
        {
            AluMetrics m = AluMetrics.FromSize(size);
            Rectangle title = Rectangle.Round(m.TitleBar);
            title.Height -= 2;
            int diff = CountDiffPixels(unlocked, locked, title);
            Check(diff == 0, "title bar must stay identical between locked/unlocked, diff=" + diff);
        }
    }

    private static void TestPartialRepaintConsistency()
    {
        Size size = new Size(288, 308);

        using (AluPanelRenderer r = new AluPanelRenderer())
        {
            r.State = AluPanelState.Unlocked;
            r.Scope = LockPolicy.LockScope.BuiltInOnly;
            using (Bitmap partial = RenderWithRenderer(r, size))
            {
                r.DialHover = 1f;
                RedrawClip(r, partial, size, r.DialBounds);
                using (Bitmap full = RenderPanel(size, AluPanelState.Unlocked, LockPolicy.LockScope.BuiltInOnly,
                    1f, 0f, 0f, 0f, 0f, 0f, -1))
                {
                    int diff = CountDiffPixels(partial, full);
                    Check(diff == 0, "dial hover partial repaint differed by " + diff);
                }
            }
        }

        using (AluPanelRenderer r = new AluPanelRenderer())
        {
            r.State = AluPanelState.Unlocked;
            r.Scope = LockPolicy.LockScope.BuiltInOnly;
            using (Bitmap partial = RenderWithRenderer(r, size))
            {
                r.HoverClose = 1f;
                RedrawClip(r, partial, size, r.WindowControlsBounds);
                using (Bitmap full = RenderPanel(size, AluPanelState.Unlocked, LockPolicy.LockScope.BuiltInOnly,
                    0f, 0f, 0f, 0f, 0f, 1f, -1))
                {
                    int diff = CountDiffPixels(partial, full);
                    Check(diff == 0, "window-controls partial repaint differed by " + diff);
                }
            }
        }

        using (AluPanelRenderer r = new AluPanelRenderer())
        {
            r.State = AluPanelState.Unlocked;
            r.Scope = LockPolicy.LockScope.BuiltInOnly;
            using (Bitmap partial = RenderWithRenderer(r, size))
            {
                r.HoverScopeSegment = 2;
                RedrawClip(r, partial, size, r.ScopeBounds);
                using (Bitmap full = RenderPanel(size, AluPanelState.Unlocked, LockPolicy.LockScope.BuiltInOnly,
                    0f, 0f, 0f, 0f, 0f, 0f, 2))
                {
                    int diff = CountDiffPixels(partial, full);
                    Check(diff == 0, "scope-hover partial repaint differed by " + diff);
                }
            }
        }

        using (AluPanelRenderer r = new AluPanelRenderer())
        {
            r.State = AluPanelState.Locked;
            r.Scope = LockPolicy.LockScope.BuiltInOnly;
            r.LockProgress = 1f;
            using (Bitmap partial = RenderWithRenderer(r, size))
            {
                r.LedBreath = 1f;
                RedrawClip(r, partial, size, Rectangle.Union(r.DialBounds, r.ScopeBounds));
                using (Bitmap full = RenderPanel(size, AluPanelState.Locked, LockPolicy.LockScope.BuiltInOnly,
                    0f, 0f, 1f, 1f, 0f, 0f, -1))
                {
                    int diff = CountDiffPixels(partial, full);
                    Check(diff == 0, "locked breathing partial repaint differed by " + diff);
                }
            }
        }
    }

    private static void TestHighDpiAndHitTesting()
    {
        Size size = new Size(432, 462);
        using (AluPanelRenderer r = new AluPanelRenderer())
        using (Bitmap bmp = new Bitmap(size.Width, size.Height))
        using (Graphics g = Graphics.FromImage(bmp))
        {
            r.State = AluPanelState.Unlocked;
            r.Draw(g, size, new Rectangle(Point.Empty, size));

            Check(Math.Abs(r.Metrics.Scale - 1.5f) < 0.001f, "expected 1.5x at 432×462");
            Check(Math.Abs(r.Metrics.DialDisc.Width - 171f) < 0.01f, "disc must be 171px at 150%");
            Check(r.HitTest(new Point(216, 183)) == AluHitTarget.Dial, "dial center hit at 150%");
            Check(r.HitTest(new Point(112, 80)) != AluHitTarget.Dial, "dial bbox corner must not hit at 150%");

            int y = (int)(r.Metrics.ScopeBar.Top + r.Metrics.ScopeBar.Height / 2f);
            Check(r.HitTest(new Point((int)(r.Metrics.ScopeBar.Left + 40), y)) == AluHitTarget.ScopeBuiltIn,
                "scope segment 0 at 150%");
        }
    }

    private static void TestTextSpaceMeasurement()
    {
        using (Bitmap bmp = new Bitmap(64, 32, PixelFormat.Format32bppArgb))
        using (Graphics g = Graphics.FromImage(bmp))
        using (AluFonts fonts = new AluFonts(1f))
        {
            float compact = AluText.MeasureWidth(g, "Aa", fonts.KeyLabel, 0f);
            float spaced = AluText.MeasureWidth(g, "A a", fonts.KeyLabel, 0f);
            float single = AluText.MeasureWidth(g, " ", fonts.ScopeLabel, 0f);
            Check(spaced > compact + 2f, "space must contribute width");
            Check(single > 1.5f, "single space must be non-zero, got " + single);
        }
    }

    private static void TestEasingCurves()
    {
        Check(Math.Abs(AluAnimator.EaseCurve(AluEase.EaseOutCubic, 0f)) < 0.0001f, "ease-out f(0)=0");
        Check(Math.Abs(AluAnimator.EaseCurve(AluEase.EaseOutCubic, 1f) - 1f) < 0.0001f, "ease-out f(1)=1");
        Check(Math.Abs(AluAnimator.EaseCurve(AluEase.EaseOutBack, 0f)) < 0.0001f, "back f(0)=0");
        Check(Math.Abs(AluAnimator.EaseCurve(AluEase.EaseOutBack, 1f) - 1f) < 0.0001f, "back f(1)=1");
        float previous = -1f;
        for (int i = 0; i <= 20; i++)
        {
            float value = AluAnimator.EaseCurve(AluEase.EaseOutCubic, i / 20f);
            Check(value >= previous, "EaseOutCubic must be monotonic");
            previous = value;
        }
    }

    private static void TestTweenEvaluation()
    {
        AluTween tween = new AluTween();
        tween.From = 0f;
        tween.To = 10f;
        tween.StartMs = 1000;
        tween.DurationMs = 100;
        tween.Ease = AluEase.Linear;
        tween.Active = true;
        Check(Math.Abs(tween.Evaluate(1050) - 5f) < 0.001f, "tween midpoint");
        Check(Math.Abs(tween.Evaluate(1100) - 10f) < 0.001f, "tween end");
        Check(tween.IsFinished(1100), "tween finished");
    }

    private static void TestAnimatorSettles()
    {
        using (AluAnimator animator = new AluAnimator())
        {
            animator.SetImmediate(AluAnimator.ChannelSlider, 1f);
            animator.AnimateToAt(AluAnimator.ChannelSlider, 0f, 100, AluEase.Linear, 2000);
            animator.TickAt(2050);
            float mid = animator.GetValue(AluAnimator.ChannelSlider);
            Check(mid > 0.01f && mid < 0.99f, "midpoint should be between endpoints");
            animator.TickAt(2100);
            Check(Math.Abs(animator.GetValue(AluAnimator.ChannelSlider)) < 0.001f, "tween converges");
            Check(!animator.IsAnimating, "settled animator must be idle");
        }
    }

    private static void TestAnimatorSnap()
    {
        using (AluAnimator animator = new AluAnimator())
        {
            animator.AnimateToAt(AluAnimator.ChannelSlider, 1f, 1000, AluEase.EaseOutCubic, 0);
            Check(animator.IsClockRunning, "animating channel must start the clock");
            animator.TickAt(100);
            Check(animator.IsAnimating, "tween must be active mid-flight");
            animator.SnapToTargets();
            Check(!animator.IsAnimating, "snap must finish all tweens");
            Check(!animator.IsClockRunning, "snap must stop the timer and timeEndPeriod(1)");
            Check(Math.Abs(animator.GetValue(AluAnimator.ChannelSlider) - 1f) < 0.001f,
                "snap must converge to target");
        }
    }

    private static void TestAnimatorNoOpDoesNotStartClock()
    {
        using (AluAnimator animator = new AluAnimator())
        {
            animator.SetImmediate(AluAnimator.ChannelOsdSlide, 1f);
            animator.AnimateToAt(AluAnimator.ChannelOsdSlide, 1f, 180, AluEase.EaseOutBack, 0);
            Check(!animator.IsClockRunning && !animator.IsAnimating,
                "re-triggering settled channel must not start clock");
        }
    }

    private static void TestOsdExpandedAlpha()
    {
        using (Bitmap bmp = RenderOsd(false, 1f, true, true, "仅锁内置", false))
        {
            Size expected = AluOsdPainter.BitmapSize(false, 1f);
            Check(bmp.Width == expected.Width && bmp.Height == expected.Height,
                "expanded bitmap size, got " + bmp.Width + "x" + bmp.Height);
            Check(expected.Width == 320 && expected.Height == 68,
                "expanded 296x44 + 12dp shadow must be 320x68, got " + expected.Width + "x" + expected.Height);
            CheckCornerTransparent(bmp, "expanded");
            Check(bmp.GetPixel(bmp.Width / 2, bmp.Height / 2).A > 180, "expanded interior must be opaque");
        }
    }

    private static void TestOsdMiniHighDpi()
    {
        float scale = 1.5f;
        using (Bitmap bmp = RenderOsd(true, scale, true, true, "仅锁内置", false))
        {
            Size expected = AluOsdPainter.BitmapSize(true, scale);
            Check(bmp.Width == expected.Width && bmp.Height == expected.Height, "mini must scale exactly");
            CheckCornerTransparent(bmp, "mini");
            RectangleF capsule = AluOsdPainter.CapsuleBounds(true, scale);
            Color led = bmp.GetPixel((int)(capsule.Left + 17f * scale), (int)(capsule.Top + capsule.Height / 2f));
            Check(led.A > 180 && led.R > led.G + 60, "mini locked LED must be ruby red");
        }
    }

    private static void TestOsdUnlockedLedAndHitArea()
    {
        using (Bitmap bmp = RenderOsd(false, 1f, false, true, "全部键盘", true))
        {
            RectangleF capsule = AluOsdPainter.CapsuleBounds(false, 1f);
            Color led = bmp.GetPixel((int)(capsule.Left + 22f), (int)(capsule.Top + capsule.Height / 2f));
            Check(led.A > 180 && led.G > led.R + 50, "unlocked LED must be emerald");
            RectangleF button = AluOsdPainter.ButtonBounds(false, 1f);
            Check(capsule.Contains(button), "button must be inside capsule");
        }
    }

    private static void TestOsdWindowOrigin()
    {
        Size size100 = AluOsdPainter.BitmapSize(false, 1f);
        Size size150 = AluOsdPainter.BitmapSize(false, 1.5f);
        Point primary = AluOsdPainter.WindowOrigin(new Rectangle(0, 0, 1920, 1080), size100, 1f, 0);
        Check(primary.X == (1920 - size100.Width) / 2 && primary.Y == 0, "primary origin");
        Point negative = AluOsdPainter.WindowOrigin(new Rectangle(-1920, 0, 1920, 1080), size100, 1f, 0);
        Check(negative.X == -1920 + (1920 - size100.Width) / 2, "negative monitor origin");
        Point hi = AluOsdPainter.WindowOrigin(new Rectangle(0, 40, 2560, 1400), size150, 1.5f, 0);
        Check(hi.X == (2560 - size150.Width) / 2 && hi.Y == 40, "150% origin");
        Point slide = AluOsdPainter.WindowOrigin(new Rectangle(0, 0, 1920, 1080), size100, 1f, -28);
        Check(slide.Y == -28, "hidden slide origin");
    }

    private static void TestOsdDualStateSymmetry()
    {
        float[] scales = new float[] { 1f, 1.5f };
        for (int i = 0; i < scales.Length; i++)
        {
            float scale = scales[i];
            using (Bitmap probe = new Bitmap(8, 8, PixelFormat.Format32bppPArgb))
            using (Graphics g = Graphics.FromImage(probe))
            using (AluOsdFonts fonts = new AluOsdFonts(scale))
            {
                AluOsdModel unlocked = new AluOsdModel();
                unlocked.Locked = false;
                unlocked.HookAvailable = true;
                unlocked.ScopeLabel = "全部键盘";

                AluOsdModel locked = new AluOsdModel();
                locked.Locked = true;
                locked.HookAvailable = true;
                locked.ScopeLabel = "仅锁内置";

                Size unlockedSize = AluOsdPainter.BitmapSize(false, scale);
                Size lockedSize = AluOsdPainter.BitmapSize(false, scale);
                Check(unlockedSize == lockedSize, "unlocked/locked bitmap size must be identical");
                Check(AluOsdPainter.CapsuleBounds(false, scale).Equals(AluOsdPainter.CapsuleBounds(false, scale)),
                    "unlocked/locked capsule bounds must be identical");

                RectangleF unlockedTag = AluOsdPainter.ComputeTagBounds(g, unlocked, scale, fonts);
                RectangleF lockedTag = AluOsdPainter.ComputeTagBounds(g, locked, scale, fonts);
                Check(Math.Abs(unlockedTag.X - lockedTag.X) < 0.01f,
                    "tag left must be pixel-identical at " + scale + "x, unlocked=" + unlockedTag.X + " locked=" + lockedTag.X);
                Check(Math.Abs(unlockedTag.Width - lockedTag.Width) < 0.01f,
                    "tag width must be identical at " + scale + "x");
                Check(Math.Abs(unlockedTag.Y - lockedTag.Y) < 0.01f
                    && Math.Abs(unlockedTag.Height - lockedTag.Height) < 0.01f,
                    "tag vertical geometry must be identical at " + scale + "x");
            }
        }
    }

    private static void TestOsdTagFitsEveryState()
    {
        float[] scales = new float[] { 1f, 1.5f };
        string[] scopes = new string[] { "仅锁内置", "全部键盘", "仅锁外接" };

        for (int si = 0; si < scales.Length; si++)
        {
            float scale = scales[si];
            using (Bitmap probe = new Bitmap(8, 8, PixelFormat.Format32bppPArgb))
            using (Graphics g = Graphics.FromImage(probe))
            using (AluOsdFonts fonts = new AluOsdFonts(scale))
            {
                AluOsdModel model = new AluOsdModel();
                model.HookAvailable = true;

                model.Locked = false;
                CheckTagFits(g, model, scale, fonts, "unlocked");

                model.Locked = true;
                for (int i = 0; i < scopes.Length; i++)
                {
                    model.ScopeLabel = scopes[i];
                    CheckTagFits(g, model, scale, fonts, "locked/" + scopes[i]);
                }

                model.Locked = false;
                model.HookAvailable = false;
                CheckTagFits(g, model, scale, fonts, "hook-fault");
            }
        }
    }

    private static void CheckTagFits(Graphics g, AluOsdModel model, float scale, AluOsdFonts fonts, string label)
    {
        RectangleF tagRect = AluOsdPainter.ComputeTagBounds(g, model, scale, fonts);
        RectangleF capsule = AluOsdPainter.CapsuleBounds(false, scale);
        string tag = AluOsdPainter.TagText(model);
        float textWidth = AluText.MeasureWidth(g, tag, fonts.Tag, 0f);

        Check(tagRect.Width > 0f, label + ": tag must have positive width");
        Check(tagRect.Left >= capsule.Left + 38f * scale - 0.01f, label + ": tag must stay right of the LED/title");
        Check(tagRect.Right <= capsule.Right - 12f * scale + 0.01f, label + ": tag must stay inside capsule");
        Check(textWidth + 12f * scale <= tagRect.Width + 0.5f,
            label + ": text " + textWidth.ToString("0.0") + "dp must fit tag " + tagRect.Width.ToString("0.0") + "dp");

        if (model.HookAvailable)
        {
            RectangleF button = AluOsdPainter.ButtonBounds(false, scale);
            Check(tagRect.Right + 6f * scale <= button.Left + 0.01f,
                label + ": tag right " + tagRect.Right.ToString("0.0")
                + " must keep 6dp from button " + button.Left.ToString("0.0"));
        }
    }

    private static void TestPerDeviceDisabledScopeBar()
    {
        Size size = new Size(288, 308);
        using (Bitmap enabled = RenderPanelPerDevice(size, AluPanelState.Unlocked,
                   LockPolicy.LockScope.AllKeyboards, true, -1))
        using (Bitmap disabled = RenderPanelPerDevice(size, AluPanelState.Unlocked,
                   LockPolicy.LockScope.AllKeyboards, false, -1))
        using (Bitmap disabledHover = RenderPanelPerDevice(size, AluPanelState.Unlocked,
                   LockPolicy.LockScope.AllKeyboards, false, 0))
        using (Bitmap enabledHover = RenderPanelPerDevice(size, AluPanelState.Unlocked,
                   LockPolicy.LockScope.AllKeyboards, true, 0))
        {
            AluMetrics m = AluMetrics.FromSize(size);
            int y = (int)(m.ScopeBar.Top + m.ScopeBar.Height / 2f);
            int seg0Left = (int)(m.ScopeBar.Left + 8);
            int seg0Mid = (int)(m.ScopeBar.Left + m.ScopeSegmentWidth * 0.55f);
            int seg2Left = (int)(m.ScopeBar.Left + m.ScopeSegmentWidth * 2f + 8);
            int seg2Mid = (int)(m.ScopeBar.Left + m.ScopeSegmentWidth * 2.55f);
            int seg1Left = (int)(m.ScopeBar.Left + m.ScopeSegmentWidth + 8);
            int seg1Mid = (int)(m.ScopeBar.Left + m.ScopeSegmentWidth * 1.55f);

            Check(!HasGreenDotPixel(disabled, seg0Left, seg0Mid, y - 3, y + 3),
                "disabled built-in segment must not show a state dot");
            Check(!HasGreenDotPixel(disabled, seg2Left, seg2Mid, y - 3, y + 3),
                "disabled external segment must not show a state dot");
            Check(HasGreenDotPixel(disabled, seg1Left, seg1Mid, y - 3, y + 3),
                "all-keyboards segment must stay selected with a green dot");

            Check(HasColorNear(disabled, seg0Left, seg0Mid, y - 3, y + 3, AluPalette.ScopeTextDisabled, 14),
                "disabled built-in label must use muted #8A93A0 text");
            Check(HasColorNear(disabled, seg2Left, seg2Mid, y - 3, y + 3, AluPalette.ScopeTextDisabled, 14),
                "disabled external label must use muted #8A93A0 text");

            int sampleX = (int)(m.ScopeBar.Left + 10);
            int sampleY = (int)(m.ScopeBar.Top + m.ScopeBar.Height / 2f);
            int enabledR = enabled.GetPixel(sampleX, sampleY).R;
            int disabledR = disabled.GetPixel(sampleX, sampleY).R;
            Check(disabledR < enabledR - 4,
                "disabled segment must be visibly muted versus satin key, enabled=" + enabledR + " disabled=" + disabledR);

            int baseR = disabled.GetPixel(sampleX, sampleY).R;
            int hoverR = disabledHover.GetPixel(sampleX, sampleY).R;
            int enabledHoverR = enabledHover.GetPixel(sampleX, sampleY).R;
            Check(Math.Abs(hoverR - baseR) <= Math.Abs(enabledHoverR - enabledR),
                "disabled hover must stay weaker than enabled hover, disabledDelta="
                + Math.Abs(hoverR - baseR) + " enabledDelta=" + Math.Abs(enabledHoverR - enabledR));
        }
    }

    private static void TestPerDeviceGuideDecision()
    {
        Check(AluScopePolicy.ShouldRequestGuide(false, AluHitTarget.ScopeBuiltIn), "no driver: built-in -> guide");
        Check(AluScopePolicy.ShouldRequestGuide(false, AluHitTarget.ScopeExternal), "no driver: external -> guide");
        Check(!AluScopePolicy.ShouldRequestGuide(false, AluHitTarget.ScopeAll), "no driver: all -> direct");
        Check(!AluScopePolicy.ShouldRequestGuide(true, AluHitTarget.ScopeBuiltIn), "driver: built-in -> direct");
        Check(!AluScopePolicy.ShouldRequestGuide(true, AluHitTarget.ScopeExternal), "driver: external -> direct");
    }

    private static bool HasColorNear(Bitmap bmp, int xStart, int xEnd, int yStart, int yEnd, Color target, int tolerance)
    {
        for (int y = yStart; y <= yEnd; y++)
        {
            for (int x = xStart; x <= xEnd; x++)
            {
                Color c = bmp.GetPixel(x, y);
                if (Math.Abs(c.R - target.R) <= tolerance
                    && Math.Abs(c.G - target.G) <= tolerance
                    && Math.Abs(c.B - target.B) <= tolerance)
                    return true;
            }
        }
        return false;
    }

    private static Bitmap RenderPanelPerDevice(Size size, AluPanelState state, LockPolicy.LockScope scope,
        bool perDeviceSupported, int hoverScope)
    {
        using (AluPanelRenderer r = new AluPanelRenderer())
        {
            r.State = state;
            r.Scope = scope;
            r.PerDeviceSupported = perDeviceSupported;
            r.LockProgress = state == AluPanelState.Locked ? 1f : 0f;
            r.LedBreath = state == AluPanelState.Locked ? 0.6f : 0f;
            r.HoverScopeSegment = hoverScope;
            return RenderWithRenderer(r, size);
        }
    }

    private static void CheckCornerTransparent(Bitmap bmp, string label)
    {
        Check(bmp.GetPixel(0, 0).A == 0, label + " top-left must be transparent");
        Check(bmp.GetPixel(bmp.Width - 1, 0).A == 0, label + " top-right must be transparent");
        Check(bmp.GetPixel(0, bmp.Height - 1).A == 0, label + " bottom-left must be transparent");
        Check(bmp.GetPixel(bmp.Width - 1, bmp.Height - 1).A == 0, label + " bottom-right must be transparent");
    }

    private static Bitmap RenderOsd(bool mini, float scale, bool locked, bool available, string scope, bool hover)
    {
        return RenderOsd(mini, scale, locked, available, scope, hover, 0f);
    }

    private static Bitmap RenderOsd(bool mini, float scale, bool locked, bool available, string scope, bool hover, float breath)
    {
        Size size = AluOsdPainter.BitmapSize(mini, scale);
        Bitmap bmp = new Bitmap(size.Width, size.Height, PixelFormat.Format32bppPArgb);
        using (Graphics g = Graphics.FromImage(bmp))
        using (AluOsdFonts fonts = new AluOsdFonts(scale))
        {
            g.Clear(Color.Transparent);
            AluOsdModel model = new AluOsdModel();
            model.Locked = locked;
            model.HookAvailable = available;
            model.ScopeLabel = scope;
            model.HoverButton = hover;
            model.LedBreath = breath;
            AluOsdPainter.Draw(g, mini, model, scale, fonts);
        }
        return bmp;
    }

    private static Bitmap RenderPanel(Size size, AluPanelState state)
    {
        return RenderPanel(size, state, LockPolicy.LockScope.BuiltInOnly,
            0f, 0f, state == AluPanelState.Locked ? 1f : 0f, 0f, 0f, 0f, -1);
    }

    private static Bitmap RenderPanel(Size size, AluPanelState state, LockPolicy.LockScope scope)
    {
        return RenderPanel(size, state, scope,
            0f, 0f, state == AluPanelState.Locked ? 1f : 0f, 0f, 0f, 0f, -1);
    }

    private static Bitmap RenderPanel(Size size, AluPanelState state, LockPolicy.LockScope scope,
        float hover, float press, float lockProgress, float breath,
        float hoverMin, float hoverClose, int hoverScope)
    {
        using (AluPanelRenderer r = new AluPanelRenderer())
        {
            r.State = state;
            r.Scope = scope;
            r.DialHover = hover;
            r.DialPress = press;
            r.LockProgress = lockProgress;
            r.LedBreath = breath;
            r.HoverMinimize = hoverMin;
            r.HoverClose = hoverClose;
            r.HoverScopeSegment = hoverScope;
            return RenderWithRenderer(r, size);
        }
    }

    private static Bitmap RenderWithRenderer(AluPanelRenderer r, Size size)
    {
        Bitmap bmp = new Bitmap(size.Width, size.Height, PixelFormat.Format32bppArgb);
        using (Graphics g = Graphics.FromImage(bmp))
        {
            g.Clear(AluPalette.ChassisMid);
            r.Draw(g, size, new Rectangle(Point.Empty, size));
        }
        return bmp;
    }

    private static void RedrawClip(AluPanelRenderer r, Bitmap target, Size size, Rectangle clip)
    {
        using (Graphics g = Graphics.FromImage(target))
        {
            g.SetClip(clip);
            using (SolidBrush bg = new SolidBrush(AluPalette.ChassisMid))
                g.FillRectangle(bg, clip);
            r.Draw(g, size, clip);
        }
    }

    private static int CountDiffPixels(Bitmap a, Bitmap b)
    {
        int diff = 0;
        for (int y = 0; y < a.Height; y++)
            for (int x = 0; x < a.Width; x++)
                if (a.GetPixel(x, y).ToArgb() != b.GetPixel(x, y).ToArgb())
                    diff++;
        return diff;
    }

    private static int CountDiffPixels(Bitmap a, Bitmap b, Rectangle region)
    {
        int diff = 0;
        for (int y = region.Top; y < region.Bottom; y++)
            for (int x = region.Left; x < region.Right; x++)
                if (a.GetPixel(x, y).ToArgb() != b.GetPixel(x, y).ToArgb())
                    diff++;
        return diff;
    }

    private static void CheckCornerIsBackground(Bitmap bmp, int x, int y, int refX, int refY, string label)
    {
        Color corner = bmp.GetPixel(x, y);
        Color reference = bmp.GetPixel(refX, refY);
        Check(ColorDistance(corner, reference) <= 18,
            label + " rounded corner spilled: corner=" + Fmt(corner) + " background=" + Fmt(reference));
    }

    private static int ColorDistance(Color a, Color b)
    {
        return Math.Max(Math.Abs(a.R - b.R), Math.Max(Math.Abs(a.G - b.G), Math.Abs(a.B - b.B)));
    }

    private static void Check(bool ok, string msg)
    {
        if (!ok)
        {
            failures++;
            Console.WriteLine("  FAIL: " + msg);
        }
    }

    private static string Fmt(Color c)
    {
        return "rgba(" + c.R + "," + c.G + "," + c.B + "," + c.A + ")";
    }

    private static KeyValuePair<string, Action> Case(string name, Action body)
    {
        return new KeyValuePair<string, Action>(name, body);
    }
}
