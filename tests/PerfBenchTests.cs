// 120fps 性能基准：真实离屏 GDI+ 绘制主面板动态层、OSD 胶囊与动画通道。
// 不做任何 Win32 输入注入；只测量渲染与插值耗时。
using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using KeyboardLock.Alu;

internal static class PerfBenchTests
{
    private static int failures;
    private static readonly bool IsCi =
        string.Equals(Environment.GetEnvironmentVariable("CI"), "true", StringComparison.OrdinalIgnoreCase);

    private static void Main()
    {
        try
        {
            BenchPanelDynamicFrames();
            BenchOsdFrames();
            BenchAnimatorTicks();
            BenchStaticCacheRebuild();
        }
        catch (Exception ex)
        {
            failures++;
            Console.WriteLine("  FAIL: unexpected exception " + ex.GetType().Name + ": " + ex.Message);
        }

        Console.WriteLine(failures == 0
            ? "\nAll performance gates passed."
            : "\n" + failures + " performance gate(s) failed.");
        Environment.Exit(failures == 0 ? 0 : 1);
    }

    private static void BenchPanelDynamicFrames()
    {
        Size size = new Size(600, 396);
        const int Frames = 2000;

        using (AluPanelRenderer renderer = new AluPanelRenderer())
        using (Bitmap bitmap = new Bitmap(size.Width, size.Height, PixelFormat.Format32bppPArgb))
        using (Graphics graphics = Graphics.FromImage(bitmap))
        {
            renderer.State = AluPanelState.Locked;
            renderer.Scope = LockPolicy.LockScope.BuiltInOnly;

            // 首次绘制会构建静态缓存，单独计时，不混入动态帧统计。
            Stopwatch warm = Stopwatch.StartNew();
            renderer.Draw(graphics, size, new Rectangle(Point.Empty, size));
            warm.Stop();

            double[] samples = new double[Frames];
            for (int i = 0; i < Frames; i++)
            {
                renderer.SliderPosition = (i % 120) / 119f;
                renderer.HoverMain = (i % 40) / 39f;
                renderer.PressMain = (i % 20) / 19f;
                renderer.HoverMinimize = (i % 60) / 59f;
                renderer.HoverClose = (i % 80) / 79f;
                renderer.LedBreath = (i % 100) / 99f;

                Stopwatch frame = Stopwatch.StartNew();
                renderer.Draw(graphics, size, new Rectangle(Point.Empty, size));
                frame.Stop();
                samples[i] = frame.Elapsed.TotalMilliseconds;
            }

            double avg, p95, p99, max;
            Stats(samples, out avg, out p95, out p99, out max);
            Console.WriteLine("  panel 600x396 dynamic: warm=" + warm.Elapsed.TotalMilliseconds.ToString("0.00")
                + "ms avg=" + avg.ToString("0.000") + "ms p95=" + p95.ToString("0.000")
                + "ms p99=" + p99.ToString("0.000") + "ms max=" + max.ToString("0.000") + "ms");
            double limit = IsCi ? 16.0 : 4.0;
            Check(p95 <= limit, "panel dynamic p95 must be <= " + limit.ToString("0.0") + "ms, got " + p95.ToString("0.000") + "ms");
        }
    }

    private static void BenchOsdFrames()
    {
        const int Frames = 1000;
        float scale = 1.5f;
        Size size = AluOsdPainter.BitmapSize(false, scale);

        using (Bitmap bitmap = new Bitmap(size.Width, size.Height, PixelFormat.Format32bppPArgb))
        using (Graphics graphics = Graphics.FromImage(bitmap))
        using (AluOsdFonts fonts = new AluOsdFonts(scale))
        {
            AluOsdModel model = new AluOsdModel();
            model.Locked = true;
            model.HookAvailable = true;
            model.ScopeLabel = "仅锁内置";

            double[] samples = new double[Frames];
            for (int i = 0; i < Frames; i++)
            {
                model.HoverButton = (i & 1) == 0;
                model.LedBreath = (i % 100) / 99f;
                graphics.Clear(Color.Transparent);

                Stopwatch frame = Stopwatch.StartNew();
                AluOsdPainter.Draw(graphics, false, model, scale, fonts);
                frame.Stop();
                samples[i] = frame.Elapsed.TotalMilliseconds;
            }

            double avg, p95, p99, max;
            Stats(samples, out avg, out p95, out p99, out max);
            Console.WriteLine("  osd 444x102 dynamic: avg=" + avg.ToString("0.000") + "ms p95="
                + p95.ToString("0.000") + "ms p99=" + p99.ToString("0.000") + "ms max=" + max.ToString("0.000") + "ms");
            double limit = IsCi ? 16.0 : 4.0;
            Check(p95 <= limit, "OSD p95 must be <= " + limit.ToString("0.0") + "ms, got " + p95.ToString("0.000") + "ms");
        }
    }

    private static void BenchAnimatorTicks()
    {
        const int Ticks = 10000;
        using (AluAnimator animator = new AluAnimator())
        {
            animator.AnimateToAt(AluAnimator.ChannelSlider, 1f, 100000, AluEase.EaseOutCubic, 0);
            animator.AnimateToAt(AluAnimator.ChannelHoverMain, 1f, 100000, AluEase.EaseOutCubic, 0);
            animator.AnimateToAt(AluAnimator.ChannelPressMain, 1f, 100000, AluEase.EaseOutCubic, 0);

            double[] samples = new double[Ticks];
            for (int i = 0; i < Ticks; i++)
            {
                Stopwatch tick = Stopwatch.StartNew();
                animator.TickAt(i * 8);
                tick.Stop();
                samples[i] = tick.Elapsed.TotalMilliseconds;
            }

            double avg, p95, p99, max;
            Stats(samples, out avg, out p95, out p99, out max);
            Console.WriteLine("  animator 3 channels: avg=" + avg.ToString("0.0000") + "ms p95="
                + p95.ToString("0.0000") + "ms max=" + max.ToString("0.0000") + "ms");
            double limit = IsCi ? 2.0 : 0.5;
            Check(p95 <= limit, "animator tick p95 must be <= " + limit.ToString("0.0") + "ms, got " + p95.ToString("0.0000") + "ms");

            animator.TickAt(100001);
            Check(!animator.IsAnimating, "animator must settle after the tween duration");
        }
    }

    private static void BenchStaticCacheRebuild()
    {
        Size size = new Size(600, 396);
        const int Iterations = 5;
        double total = 0;

        for (int i = 0; i < Iterations; i++)
        {
            using (AluPanelRenderer renderer = new AluPanelRenderer())
            using (Bitmap bitmap = new Bitmap(size.Width, size.Height, PixelFormat.Format32bppPArgb))
            using (Graphics graphics = Graphics.FromImage(bitmap))
            {
                Stopwatch watch = Stopwatch.StartNew();
                renderer.Draw(graphics, size, new Rectangle(Point.Empty, size));
                watch.Stop();
                total += watch.Elapsed.TotalMilliseconds;
                double limit = IsCi ? 250.0 : 60.0;
                Check(watch.Elapsed.TotalMilliseconds < limit, "static cache rebuild must stay under " + limit.ToString("0") + "ms");
            }
        }

        Console.WriteLine("  static cache rebuild 600x396: avg=" + (total / Iterations).ToString("0.00") + "ms");
    }

    private static void Stats(double[] samples, out double avg, out double p95, out double p99, out double max)
    {
        double sum = 0;
        max = 0;
        for (int i = 0; i < samples.Length; i++)
        {
            sum += samples[i];
            if (samples[i] > max)
                max = samples[i];
        }
        avg = sum / samples.Length;

        double[] sorted = (double[])samples.Clone();
        Array.Sort(sorted);
        p95 = sorted[Math.Min(sorted.Length - 1, (int)(sorted.Length * 0.95))];
        p99 = sorted[Math.Min(sorted.Length - 1, (int)(sorted.Length * 0.99))];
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
