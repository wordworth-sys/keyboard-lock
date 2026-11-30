// AluPanelRenderer / OSD / 动画引擎离屏测试（纯内存 GDI+，不建窗、不装钩子）。
// 运行：.\tests\run-tests.ps1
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
            Case("T1 LED 灯珠居中嵌套金属灯座，三态主色正确且不溢出灯座", TestLedGeometry),
            Case("T2 文字测量正确计入空格宽度（页脚键帽不粘连）", TestTextSpaceMeasurement),
            Case("T3 标题栏左侧无 ALU-01 深色铭牌残留", TestNoModelTag),
            Case("T4 主键槽/窗口键槽/滑块槽/键帽井口四角无方角溢出", TestRoundedCornerNoSpill),
            Case("T5 局部重绘（悬停/按下/滑块/呼吸）与全量重绘逐像素零差异", TestPartialRepaintConsistency),
            Case("T6 100%/150% DPI 几何等比与命中测试（含滑块轨）", TestHighDpiAndHitTesting),
            Case("T7 主键左右圆角外侧零高光溢出（100% / 150%）", TestMainKeyCornerNoGlow),
            Case("E1 缓动曲线边界与单调性：f(0)=0、f(1)=1、EaseOutCubic 单调递增", TestEasingCurves),
            Case("E2 AluTween 按时间戳精确求值并在终点收敛", TestTweenEvaluation),
            Case("E3 AluAnimator 通道动画收敛后 IsAnimating == false，零时长立即到位", TestAnimatorSettles),
            Case("E4 SnapToTargets 隐藏收尾：通道收敛终值、停表且 IsAnimating == false", TestAnimatorSnap),
            Case("O1 OSD 展开胶囊 100%：四角透明、边缘半透明过渡、内部不透明", TestOsdExpandedAlpha),
            Case("O2 OSD 迷你胶囊 150%：尺寸等比、四角透明、锁定态宝石红 LED", TestOsdMiniHighDpi),
            Case("O3 OSD 未锁定绿色 LED、按钮命中区完全落在胶囊内", TestOsdUnlockedLedAndHitArea),
            Case("O4 多屏异构 DPI 坐标纯函数：负坐标副屏 / 150% / 滑出偏移", TestOsdWindowOrigin),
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
        Size at100 = new Size(400, 264);
        Size at150 = new Size(600, 396);

        ExportPanel(directory, "panel-100-unlocked", at100, AluPanelState.Unlocked, 0f, 0f, 0f, 0f, LockPolicy.LockScope.AllKeyboards, 0f);
        ExportPanel(directory, "panel-100-locked", at100, AluPanelState.Locked, 0f, 0f, 0f, 1f, LockPolicy.LockScope.AllKeyboards, 0.65f);
        ExportPanel(directory, "panel-100-builtin-locked", at100, AluPanelState.Locked, 0f, 0f, 0f, 1f, LockPolicy.LockScope.BuiltInOnly, 0.25f);
        ExportPanel(directory, "panel-100-external-locked", at100, AluPanelState.Locked, 0f, 0f, 0f, 1f, LockPolicy.LockScope.ExternalOnly, 0.9f);
        ExportPanel(directory, "panel-100-unavailable", at100, AluPanelState.Unavailable, 0f, 0f, 0f, 0f, LockPolicy.LockScope.AllKeyboards, 0f);
        ExportPanel(directory, "panel-100-hover-main", at100, AluPanelState.Unlocked, 0f, 0f, 0f, 0f, LockPolicy.LockScope.AllKeyboards, 0f, 1f);
        ExportPanel(directory, "panel-100-pressed-main", at100, AluPanelState.Locked, 0f, 0f, 1f, 1f, LockPolicy.LockScope.AllKeyboards, 0.5f);
        ExportPanel(directory, "panel-100-slider-mid", at100, AluPanelState.Unlocked, 0f, 0f, 0f, 0.45f, LockPolicy.LockScope.AllKeyboards, 0f);

        ExportPanel(directory, "panel-150-unlocked", at150, AluPanelState.Unlocked, 0f, 0f, 0f, 0f, LockPolicy.LockScope.AllKeyboards, 0f);
        ExportPanel(directory, "panel-150-locked", at150, AluPanelState.Locked, 0f, 1f, 0f, 1f, LockPolicy.LockScope.AllKeyboards, 0.65f);
        ExportPanel(directory, "panel-150-builtin-locked", at150, AluPanelState.Locked, 0f, 0f, 0f, 1f, LockPolicy.LockScope.BuiltInOnly, 0.25f);
        ExportPanel(directory, "panel-150-unavailable", at150, AluPanelState.Unavailable, 0f, 0f, 0f, 0f, LockPolicy.LockScope.AllKeyboards, 0f);

        ExportOsd(directory, "osd-auto-locked-light", false, 1f, true, true, "仅锁内置", false, 0f, Color.FromArgb(0xF2, 0xF4, 0xF7));
        ExportOsd(directory, "osd-auto-locked-dark", false, 1f, true, true, "仅锁内置", false, 0f, Color.FromArgb(0x1B, 0x1D, 0x21));
        ExportOsd(directory, "osd-auto-unlocked-light", false, 1f, false, true, "全部键盘", true, 0f, Color.FromArgb(0xF2, 0xF4, 0xF7));
        ExportOsd(directory, "osd-auto-warn-dark", false, 1f, false, false, "全部键盘", false, 0f, Color.FromArgb(0x1B, 0x1D, 0x21));
        ExportOsd(directory, "osd-mini-locked-light", true, 1f, true, true, "仅锁内置", false, 0.6f, Color.FromArgb(0xF2, 0xF4, 0xF7));
        ExportOsd(directory, "osd-mini-locked-dark", true, 1f, true, true, "全部键盘", true, 0.2f, Color.FromArgb(0x1B, 0x1D, 0x21));
        ExportOsd(directory, "osd-mini-locked-150", true, 1.5f, true, true, "仅锁内置", true, 0.6f, Color.FromArgb(0x1B, 0x1D, 0x21));
        ExportOsd(directory, "osd-auto-locked-150", false, 1.5f, true, true, "仅锁内置", true, 0f, Color.FromArgb(0xF2, 0xF4, 0xF7));

        Console.WriteLine("Exported v3 snapshots to " + directory);
    }

    private static void ExportPanel(string directory, string name, Size size, AluPanelState state,
        float hoverMin, float hoverClose, float pressMain, float slider, LockPolicy.LockScope scope, float breath,
        float hoverMain = 0f)
    {
        using (AluPanelRenderer r = new AluPanelRenderer())
        using (Bitmap bmp = new Bitmap(size.Width, size.Height, PixelFormat.Format32bppArgb))
        {
            r.State = state;
            r.HoverMinimize = hoverMin;
            r.HoverClose = hoverClose;
            r.HoverMain = hoverMain;
            r.PressMain = pressMain;
            r.SliderPosition = slider;
            r.Scope = scope;
            r.LedBreath = breath;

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

    private static void TestLedGeometry()
    {
        Size size = new Size(400, 264);
        using (Bitmap unlocked = RenderPanel(size, AluPanelState.Unlocked))
        using (Bitmap locked = RenderPanel(size, AluPanelState.Locked))
        using (Bitmap unavail = RenderPanel(size, AluPanelState.Unavailable))
        {
            AluMetrics m = AluMetrics.FromSize(size);
            int cx = (int)(m.LedLens.Left + m.LedLens.Width / 2f);
            int cy = (int)(m.LedLens.Top + m.LedLens.Height / 2f);

            Color green = unlocked.GetPixel(cx, cy);
            Color red = locked.GetPixel(cx, cy);
            Color amber = unavail.GetPixel(cx, cy);
            Check(green.G > green.R + 60 && green.G > green.B + 20, "Unlocked LED should be emerald, got " + Fmt(green));
            Check(red.R > red.G + 60 && red.R > red.B + 60, "Locked LED should be ruby, got " + Fmt(red));
            Check(amber.R > amber.B + 60 && amber.G > amber.B + 30, "Unavailable LED should be amber, got " + Fmt(amber));

            Color outsideLeft = unlocked.GetPixel((int)(m.LedBezel.Left - 4), cy);
            Color outsideRight = unlocked.GetPixel((int)(m.LedBezel.Right + 4), cy);
            Check(outsideLeft.G < 60 && outsideRight.G < 60,
                "LED must stay inside bezel: L=" + Fmt(outsideLeft) + " R=" + Fmt(outsideRight));

            Color bezelLeft = unlocked.GetPixel((int)(m.LedBezel.Left + 1), cy);
            Color bezelRight = unlocked.GetPixel((int)(m.LedBezel.Right - 1), cy);
            Check(Math.Abs(bezelLeft.G - bezelRight.G) <= 10 && Math.Abs(bezelLeft.R - bezelRight.R) <= 10,
                "Bezel ring must be symmetric: L=" + Fmt(bezelLeft) + " R=" + Fmt(bezelRight));
        }
    }

    private static void TestTextSpaceMeasurement()
    {
        using (Bitmap bmp = new Bitmap(64, 32, PixelFormat.Format32bppArgb))
        using (Graphics g = Graphics.FromImage(bmp))
        using (AluFonts fonts = new AluFonts(1f))
        {
            float compact = AluText.MeasureWidth(g, "ctrla", fonts.KeyLabel, 0.5f);
            float spaced = AluText.MeasureWidth(g, "ctrl a", fonts.KeyLabel, 0.5f);
            float singleSpaceGlyph = AluText.MeasureWidth(g, " ", fonts.KeyLabel, 0.5f);
            float singleSpaceWhole = AluText.MeasureWidth(g, " ", fonts.NoteLabel, 0f);
            Check(spaced > compact + 0.5f + 2f, "Space inside letter-spaced text must contribute width");
            Check(singleSpaceGlyph > 1.5f, "Single space glyph measurement must be non-zero, got " + singleSpaceGlyph);
            Check(singleSpaceWhole > 1.5f, "Single space whole-string measurement must be non-zero, got " + singleSpaceWhole);
        }
    }

    private static void TestNoModelTag()
    {
        using (Bitmap bmp = RenderPanel(new Size(400, 264), AluPanelState.Unlocked))
        {
            int dark = 0;
            for (int y = 10; y < 26; y++)
            {
                for (int x = 14; x < 76; x++)
                {
                    Color c = bmp.GetPixel(x, y);
                    if (c.R < 180 && c.A > 0)
                        dark++;
                }
            }
            Check(dark == 0, "Former ALU-01 plate area must stay clean, found " + dark + " dark pixel(s)");
        }
    }

    private static void TestRoundedCornerNoSpill()
    {
        using (Bitmap bmp = RenderPanel(new Size(400, 264), AluPanelState.Locked))
        {
            CheckCornerIsBackground(bmp, 20, 148, 16, 148, "MainSlot top-left");
            CheckCornerIsBackground(bmp, 334, 9, 330, 9, "WinSlot top-left");
            CheckCornerIsBackground(bmp, 24, 56, 21, 56, "SliderBay top-left");
            CheckCornerIsBackground(bmp, 20, 218, 16, 218, "Footer well top-left");
        }

        using (Bitmap bmp = RenderPanel(new Size(600, 396), AluPanelState.Locked))
        {
            CheckCornerIsBackground(bmp, 30, 222, 24, 222, "MainSlot top-left @150%");
            CheckCornerIsBackground(bmp, 501, 14, 495, 14, "WinSlot top-left @150%");
        }
    }

    private static void CheckCornerIsBackground(Bitmap bmp, int x, int y, int refX, int refY, string label)
    {
        Color corner = bmp.GetPixel(x, y);
        Color reference = bmp.GetPixel(refX, refY);
        Check(ColorDistance(corner, reference) <= 14,
            label + " rounded corner spilled: corner=" + Fmt(corner) + " background=" + Fmt(reference));
    }

    private static void TestPartialRepaintConsistency()
    {
        Size size = new Size(400, 264);

        // 1) 窗口关闭键悬停
        using (AluPanelRenderer r = new AluPanelRenderer())
        {
            r.State = AluPanelState.Unlocked;
            using (Bitmap partial = RenderWithRenderer(r, size))
            {
                r.HoverClose = 1f;
                RedrawClip(r, partial, size, r.WindowControlsBounds);
                using (Bitmap full = RenderPanel(size, AluPanelState.Unlocked, 0f, 1f, 0f, 0f, LockPolicy.LockScope.AllKeyboards, 0f))
                {
                    int diff = CountDiffPixels(partial, full);
                    Check(diff == 0, "WindowControls partial repaint differed by " + diff + " pixel(s)");
                }
            }
        }

        // 2) 主键按下（锁定态）
        using (AluPanelRenderer r = new AluPanelRenderer())
        {
            r.State = AluPanelState.Locked;
            r.SliderPosition = 1f;
            using (Bitmap partial = RenderWithRenderer(r, size))
            {
                r.PressMain = 1f;
                RedrawClip(r, partial, size, r.MainButtonBounds);
                using (Bitmap full = RenderPanel(size, AluPanelState.Locked, 0f, 0f, 1f, 1f, LockPolicy.LockScope.AllKeyboards, 0f))
                {
                    int diff = CountDiffPixels(partial, full);
                    Check(diff == 0, "MainButton partial repaint differed by " + diff + " pixel(s)");
                }
            }
        }

        // 3) 滑块中间动画帧
        using (AluPanelRenderer r = new AluPanelRenderer())
        {
            r.State = AluPanelState.Unlocked;
            using (Bitmap partial = RenderWithRenderer(r, size))
            {
                r.SliderPosition = 0.45f;
                RedrawClip(r, partial, size, r.SliderBounds);
                using (Bitmap full = RenderPanel(size, AluPanelState.Unlocked, 0f, 0f, 0f, 0.45f, LockPolicy.LockScope.AllKeyboards, 0f))
                {
                    int diff = CountDiffPixels(partial, full);
                    Check(diff == 0, "Slider partial repaint differed by " + diff + " pixel(s)");
                }
            }
        }

        // 4) 锁定态 LED 呼吸峰值
        using (AluPanelRenderer r = new AluPanelRenderer())
        {
            r.State = AluPanelState.Locked;
            r.SliderPosition = 1f;
            using (Bitmap partial = RenderWithRenderer(r, size))
            {
                r.LedBreath = 1f;
                RedrawClip(r, partial, size, r.StatusBounds);
                using (Bitmap full = RenderPanel(size, AluPanelState.Locked, 0f, 0f, 0f, 1f, LockPolicy.LockScope.AllKeyboards, 1f))
                {
                    int diff = CountDiffPixels(partial, full);
                    Check(diff == 0, "Status LED partial repaint differed by " + diff + " pixel(s)");
                }
            }
        }
    }

    private static void TestHighDpiAndHitTesting()
    {
        Size hiDpi = new Size(600, 396);
        using (AluPanelRenderer r = new AluPanelRenderer())
        using (Bitmap bmp = new Bitmap(hiDpi.Width, hiDpi.Height, PixelFormat.Format32bppArgb))
        using (Graphics g = Graphics.FromImage(bmp))
        {
            Rectangle all = new Rectangle(Point.Empty, hiDpi);
            r.State = AluPanelState.Unlocked;
            r.Draw(g, hiDpi, all);
            Check(Math.Abs(r.Metrics.Scale - 1.5f) < 0.001f, "Expected 1.5x scale at 600x396, got " + r.Metrics.Scale);
            Check(Math.Abs(r.Metrics.ThumbTravel - 69f) < 0.01f, "Thumb travel must scale to 69px, got " + r.Metrics.ThumbTravel);
            Check(r.HitTest(new Point(300, 264)) == AluHitTarget.MainButton, "Expected MainButton hit at 150% DPI");
            Check(r.HitTest(new Point(150, 140)) == AluHitTarget.SliderBay, "Expected SliderBay hit at 150% DPI");
            Check(r.HitTest(new Point(300, 40)) == AluHitTarget.TitleBar, "Expected TitleBar hit at 150% DPI");
            Check(r.IsInteractive(AluHitTarget.MainButton), "MainButton must be interactive when Unlocked");

            r.State = AluPanelState.Unavailable;
            r.Draw(g, hiDpi, all);
            Check(!r.IsInteractive(AluHitTarget.MainButton), "MainButton must be disabled when Unavailable");
            Check(!r.IsInteractive(AluHitTarget.SliderBay), "SliderBay must be disabled when Unavailable");
            Check(r.IsInteractive(AluHitTarget.CloseToTray), "CloseToTray must stay interactive when Unavailable");
        }
    }

    private static void TestAnimatorSnap()
    {
        using (AluAnimator animator = new AluAnimator())
        {
            animator.AnimateToAt(AluAnimator.ChannelSlider, 1f, 1000, AluEase.EaseOutCubic, 0);
            Check(animator.IsClockRunning, "animating channel must start the 8ms clock");
            animator.TickAt(100);
            Check(animator.IsAnimating, "tween must still be active mid-flight");

            animator.SnapToTargets();
            Check(!animator.IsAnimating, "snap must finish all tweens");
            Check(!animator.IsClockRunning, "snap must stop the timer and timeEndPeriod(1)");
            Check(Math.Abs(animator.GetValue(AluAnimator.ChannelSlider) - 1f) < 0.001f,
                "snap must converge to the target value");
        }
    }

    private static void TestMainKeyCornerNoGlow()
    {
        Size size100 = new Size(400, 264);
        using (Bitmap bmp = RenderPanel(size100, AluPanelState.Locked))
        {
            AluMetrics m = AluMetrics.FromSize(size100);
            CheckMainKeyCorners(bmp, m, "100%");
        }

        Size size150 = new Size(600, 396);
        using (Bitmap bmp = RenderPanel(size150, AluPanelState.Locked))
        {
            AluMetrics m = AluMetrics.FromSize(size150);
            CheckMainKeyCorners(bmp, m, "150%");
        }
    }

    private static void CheckMainKeyCorners(Bitmap bmp, AluMetrics m, string label)
    {
        int y = (int)Math.Round(m.MainButton.Top + 1f * m.Scale);
        int xLeft = (int)Math.Round(m.MainButton.Left + 1f * m.Scale);
        int xRight = (int)Math.Round(m.MainButton.Right - 1f * m.Scale);

        Color left = bmp.GetPixel(xLeft, y);
        Color right = bmp.GetPixel(xRight, y);
        Check(left.G < 180 && right.G < 180,
            label + " main-key rounded corner leaked highlight: L=" + Fmt(left) + " R=" + Fmt(right));
    }

    private static void TestEasingCurves()
    {
        Check(Math.Abs(AluAnimator.EaseCurve(AluEase.EaseOutCubic, 0f)) < 0.0001f, "ease-out f(0)=0");
        Check(Math.Abs(AluAnimator.EaseCurve(AluEase.EaseOutCubic, 1f) - 1f) < 0.0001f, "ease-out f(1)=1");
        Check(Math.Abs(AluAnimator.EaseCurve(AluEase.EaseInOutCubic, 0f)) < 0.0001f, "ease-in-out f(0)=0");
        Check(Math.Abs(AluAnimator.EaseCurve(AluEase.EaseInOutCubic, 1f) - 1f) < 0.0001f, "ease-in-out f(1)=1");
        Check(Math.Abs(AluAnimator.EaseCurve(AluEase.EaseOutBack, 0f)) < 0.0001f, "back f(0)=0");
        Check(Math.Abs(AluAnimator.EaseCurve(AluEase.EaseOutBack, 1f) - 1f) < 0.0001f, "back f(1)=1");

        float previous = -1f;
        for (int i = 0; i <= 20; i++)
        {
            float value = AluAnimator.EaseCurve(AluEase.EaseOutCubic, i / 20f);
            Check(value >= previous, "EaseOutCubic must be monotonic at t=" + (i / 20f));
            previous = value;
        }

        Check(AluAnimator.EaseCurve(AluEase.EaseOutCubic, 0.5f) > 0.5f, "ease-out must front-load motion");
        Check(AluAnimator.EaseCurve(AluEase.EaseOutBack, 0.7f) > 1f, "back easing must overshoot before settling");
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

        Check(Math.Abs(tween.Evaluate(1000) - 0f) < 0.001f, "tween at start");
        Check(Math.Abs(tween.Evaluate(1050) - 5f) < 0.001f, "tween midpoint");
        Check(Math.Abs(tween.Evaluate(1100) - 10f) < 0.001f, "tween at end");
        Check(Math.Abs(tween.Evaluate(1200) - 10f) < 0.001f, "tween past end clamps");
        Check(tween.IsFinished(1100), "tween must report finished at end");

        tween.Active = false;
        tween.Value = 3f;
        Check(Math.Abs(tween.Evaluate(1500) - 3f) < 0.001f, "inactive tween returns stored value");
    }

    private static void TestAnimatorSettles()
    {
        using (AluAnimator animator = new AluAnimator())
        {
            animator.SetImmediate(AluAnimator.ChannelSlider, 0.25f);
            Check(!animator.IsAnimating, "immediate value must not animate");
            Check(Math.Abs(animator.GetValue(AluAnimator.ChannelSlider) - 0.25f) < 0.001f, "immediate value stored");

            animator.AnimateToAt(AluAnimator.ChannelSlider, 1f, 0, AluEase.EaseOutCubic, 1000);
            Check(Math.Abs(animator.GetValue(AluAnimator.ChannelSlider) - 1f) < 0.001f, "zero duration jumps to target");
            Check(!animator.IsAnimating, "zero duration is not animating");

            animator.AnimateToAt(AluAnimator.ChannelSlider, 0f, 100, AluEase.Linear, 2000);
            Check(animator.IsAnimating, "duration tween must be active");
            animator.TickAt(2050);
            float mid = animator.GetValue(AluAnimator.ChannelSlider);
            Check(mid > 0.01f && mid < 0.99f, "midpoint should be between endpoints, got " + mid);
            animator.TickAt(2100);
            Check(Math.Abs(animator.GetValue(AluAnimator.ChannelSlider)) < 0.001f, "tween converges to target");
            Check(!animator.IsAnimating, "settled animator must report idle");
        }
    }

    private static void TestOsdExpandedAlpha()
    {
        using (Bitmap bmp = RenderOsd(false, 1f, true, true, "仅锁内置", false))
        {
            Check(bmp.Width == 296 && bmp.Height == 68, "expanded bitmap size, got " + bmp.Width + "x" + bmp.Height);
            CheckCornerTransparent(bmp, "expanded");
            Check(bmp.GetPixel(bmp.Width / 2, bmp.Height / 2).A > 180, "expanded capsule interior must be opaque");

            RectangleF capsule = AluOsdPainter.CapsuleBounds(false, 1f);
            int y = (int)(capsule.Top + capsule.Height / 2f);
            bool partial = false;
            for (int x = (int)capsule.Left - 2; x <= (int)capsule.Left + 3; x++)
            {
                int alpha = bmp.GetPixel(x, y).A;
                if (alpha > 0 && alpha < 255)
                    partial = true;
            }
            Check(partial, "expanded capsule edge must have antialiased partial alpha pixels");
        }
    }

    private static void TestOsdMiniHighDpi()
    {
        float scale = 1.5f;
        using (Bitmap bmp = RenderOsd(true, scale, true, true, "仅锁内置", false))
        {
            Size expected = AluOsdPainter.BitmapSize(true, scale);
            Check(bmp.Width == expected.Width && bmp.Height == expected.Height,
                "mini bitmap must scale exactly, got " + bmp.Width + "x" + bmp.Height);
            CheckCornerTransparent(bmp, "mini");

            RectangleF capsule = AluOsdPainter.CapsuleBounds(true, scale);
            float cx = capsule.Left + 17f * scale;
            float cy = capsule.Top + capsule.Height / 2f;
            Color led = bmp.GetPixel((int)cx, (int)cy);
            Check(led.A > 180, "mini LED lens must be opaque, got " + Fmt(led));
            Check(led.R > led.G + 60 && led.R > led.B + 60, "locked mini LED must be ruby red, got " + Fmt(led));
        }
    }

    private static void TestOsdUnlockedLedAndHitArea()
    {
        using (Bitmap bmp = RenderOsd(false, 1f, false, true, "全部键盘", true))
        {
            RectangleF capsule = AluOsdPainter.CapsuleBounds(false, 1f);
            float cx = capsule.Left + 22f;
            float cy = capsule.Top + capsule.Height / 2f;
            Color led = bmp.GetPixel((int)cx, (int)cy);
            Check(led.A > 180, "unlocked LED must be opaque, got " + Fmt(led));
            Check(led.G > led.R + 50, "unlocked LED must be emerald green, got " + Fmt(led));

            RectangleF button = AluOsdPainter.ButtonBounds(false, 1f);
            Check(capsule.Contains(button), "expanded button must stay inside capsule");
            Check(button.Width > 60f && button.Height > 20f, "expanded button must be large enough to click");

            RectangleF miniButton = AluOsdPainter.ButtonBounds(true, 1.5f);
            RectangleF miniCapsule = AluOsdPainter.CapsuleBounds(true, 1.5f);
            Check(miniCapsule.Contains(miniButton), "mini button must stay inside mini capsule");
        }
    }

    private static void TestOsdWindowOrigin()
    {
        Size size100 = AluOsdPainter.BitmapSize(false, 1f);
        Size size150 = AluOsdPainter.BitmapSize(false, 1.5f);

        Point primary = AluOsdPainter.WindowOrigin(new Rectangle(0, 0, 1920, 1080), size100, 1f, 0);
        Check(primary.X == (1920 - size100.Width) / 2, "primary x should be centered, got " + primary.X);
        Check(primary.Y == 0, "100% capsule top inset equals shadow margin, got " + primary.Y);

        Point negSecondary = AluOsdPainter.WindowOrigin(new Rectangle(-1920, 0, 1920, 1080), size100, 1f, 0);
        Check(negSecondary.X == -1920 + (1920 - size100.Width) / 2,
            "negative-coordinate secondary monitor must center correctly, got " + negSecondary.X);

        Point hiDpi = AluOsdPainter.WindowOrigin(new Rectangle(0, 40, 2560, 1400), size150, 1.5f, 0);
        Check(hiDpi.X == (2560 - size150.Width) / 2, "150% x must center exactly, got " + hiDpi.X);
        Check(hiDpi.Y == 40, "150% y must respect work area top, got " + hiDpi.Y);

        Point sliding = AluOsdPainter.WindowOrigin(new Rectangle(0, 0, 1920, 1080), size100, 1f, -28);
        Check(sliding.Y == -28, "hidden capsule must sit above the work area, got " + sliding.Y);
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

    private static Bitmap RenderPanel(Size size, AluPanelState state, float hoverMin, float hoverClose,
        float pressMain, float slider, LockPolicy.LockScope scope, float breath)
    {
        using (AluPanelRenderer r = new AluPanelRenderer())
        {
            r.State = state;
            r.HoverMinimize = hoverMin;
            r.HoverClose = hoverClose;
            r.PressMain = pressMain;
            r.SliderPosition = slider;
            r.Scope = scope;
            r.LedBreath = breath;
            return RenderWithRenderer(r, size);
        }
    }

    private static Bitmap RenderPanel(Size size, AluPanelState state)
    {
        return RenderPanel(size, state, 0f, 0f, 0f,
            state == AluPanelState.Locked ? 1f : 0f,
            LockPolicy.LockScope.AllKeyboards, 0f);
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
        {
            for (int x = 0; x < a.Width; x++)
            {
                if (a.GetPixel(x, y).ToArgb() != b.GetPixel(x, y).ToArgb())
                    diff++;
            }
        }
        return diff;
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
