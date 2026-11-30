using System;
using System.Drawing;
using System.Drawing.Drawing2D;

namespace KeyboardLock.Alu
{
    /// <summary>
    /// 铝合金面板渲染器：把「机身 + 标题栏 + 凹槽模块 + 主键 + 页脚」组装成一幅画面。
    ///
    /// 分层架构：
    ///   · Static Cache：机身（含 CNC 拉丝纹）、标题栏底板、凹槽外框、导轨、玻璃状态窗、
    ///     主键槽、页脚键帽——只在尺寸 / DPI 变化时重建一次；
    ///   · Dynamic Overlay：标题文字、窗口控制键、滑块、LED 与状态文字、主键状态——每帧只重画这些区域。
    ///
    /// 局部重绘：<see cref="Draw"/> 接收失效矩形，先贴静态底图，再只绘制与之相交的动态区块。
    /// </summary>
    internal sealed class AluPanelRenderer : IDisposable
    {
        private AluMetrics metrics;
        private AluFonts fonts;
        private Size cachedSize = Size.Empty;
        private Bitmap staticCache;
        private Bitmap thumbNormalCache;
        private Bitmap thumbDraggingCache;
        private Bitmap keyNormalCache;
        private Bitmap keyLockedCache;
        private float visualCacheScale = -1f;
        private bool disposed;

        /// <summary>面板当前状态（未锁定 / 已锁定 / 钩子不可用）。</summary>
        public AluPanelState State { get; set; }

        /// <summary>当前实际生效的锁定范围，用于状态窗副文案。</summary>
        public LockPolicy.LockScope Scope { get; set; }

        /// <summary>滑块进度：0 = FREE（左），1 = HOLD（右）。由动画引擎 / 拖拽驱动。</summary>
        public float SliderPosition { get; set; }

        /// <summary>滑块是否正在被鼠标拖拽（投影略深）。</summary>
        public bool DraggingSlider { get; set; }

        /// <summary>主操作键悬停强度 0..1。</summary>
        public float HoverMain { get; set; }

        /// <summary>主操作键按压深度 0..1。</summary>
        public float PressMain { get; set; }

        /// <summary>最小化键悬停强度 0..1。</summary>
        public float HoverMinimize { get; set; }

        /// <summary>关闭（收进托盘）键悬停强度 0..1。</summary>
        public float HoverClose { get; set; }

        /// <summary>锁定态宝石 LED 呼吸相位 0..1。</summary>
        public float LedBreath { get; set; }

        /// <summary>当前尺寸下的布局度量（未绘制过则按默认尺寸生成）。</summary>
        public AluMetrics Metrics
        {
            get
            {
                if (metrics == null)
                    metrics = AluMetrics.FromSize(cachedSize == Size.Empty
                        ? new Size((int)AluMetrics.DesignWidth, (int)AluMetrics.DesignHeight)
                        : cachedSize);
                return metrics;
            }
        }

        /// <summary>窗口控制键区块（含投影外扩）的失效矩形。</summary>
        public Rectangle WindowControlsBounds
        {
            get { return Bounds(Metrics.WinSlot, 3f * Metrics.Scale); }
        }

        /// <summary>主操作键区块（含投影外扩）的失效矩形。</summary>
        public Rectangle MainButtonBounds
        {
            get { return Rectangle.Ceiling(Inflate(Metrics.MainSlot, 12f * Metrics.Scale)); }
        }

        /// <summary>滑块槽（含 10dp 投影边距）的失效矩形。</summary>
        public Rectangle SliderBounds
        {
            get { return Rectangle.Ceiling(Inflate(Metrics.SliderBay, 12f * Metrics.Scale)); }
        }

        /// <summary>状态窗（含 LED 光晕）的失效矩形。</summary>
        public Rectangle StatusBounds
        {
            get { return Rectangle.Ceiling(Inflate(Metrics.StatusWindow, 8f * Metrics.Scale)); }
        }

        /// <summary>绘制面板中与 clip 相交的部分。clip 取 PaintEventArgs.ClipRectangle。</summary>
        public void Draw(Graphics g, Size size, Rectangle clip)
        {
            if (g == null || disposed || size.Width <= 0 || size.Height <= 0)
                return;

            EnsureResources(size);

            AluMetrics m = metrics;
            RectangleF c = clip;

            GraphicsState saved = g.Save();
            try
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                // 必须是 Default：HighQuality 会启用伽马校正混合，半透明高光会明显发白。
                g.CompositingQuality = CompositingQuality.Default;
                g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;

                if (staticCache != null)
                    g.DrawImageUnscaled(staticCache, 0, 0);

                if (c.IntersectsWith(m.SliderBoundsDirty()))
                {
                    EnsureVisualCaches();
                    AluSliderBayPainter.DrawThumbBitmap(g,
                        DraggingSlider ? thumbDraggingCache : thumbNormalCache,
                        m, SliderPosition);
                }

                if (c.IntersectsWith(m.StatusWindow))
                    AluStatusPainter.DrawContent(g, m, fonts, State, Scope, LedBreath);

                if (c.IntersectsWith(MainButtonBounds))
                {
                    EnsureVisualCaches();
                    AluMainButtonPainter.DrawCachedKey(g, m, fonts, State,
                        HoverMain, PressMain, keyNormalCache, keyLockedCache);
                }

                if (c.IntersectsWith(m.WindowTitle))
                    AluTitleBarPainter.DrawTitle(g, m, fonts, State);

                // 窗口键正常态已经预渲染进静态缓存；只有悬停动画期间才需要重画。
                if (HoverMinimize > 0.002f || HoverClose > 0.002f)
                {
                    if (c.IntersectsWith(WindowControlsBounds))
                        AluTitleBarPainter.DrawWindowKeys(g, m, HoverMinimize, HoverClose);
                }
            }
            finally
            {
                g.Restore(saved);
            }
        }

        /// <summary>命中测试：返回指针落在哪个可交互区域上。</summary>
        public AluHitTarget HitTest(Point point)
        {
            AluMetrics m = Metrics;

            if (m.MinimizeButton.Contains(point))
                return AluHitTarget.Minimize;
            if (m.CloseButton.Contains(point))
                return AluHitTarget.CloseToTray;
            if (m.MainButton.Contains(point))
                return AluHitTarget.MainButton;
            if (m.SliderBay.Contains(point))
                return AluHitTarget.SliderBay;
            if (m.Module.Contains(point))
                return AluHitTarget.ToggleModule;
            if (m.TitleBar.Contains(point))
                return AluHitTarget.TitleBar;

            return AluHitTarget.None;
        }

        /// <summary>某个区域当前是否可交互（空白区不可交互；钩子不可用时锁定操作失效）。</summary>
        public bool IsInteractive(AluHitTarget target)
        {
            if (target == AluHitTarget.None)
                return false;
            if (target == AluHitTarget.ToggleModule
                || target == AluHitTarget.MainButton
                || target == AluHitTarget.SliderBay)
                return State != AluPanelState.Unavailable;
            return true;
        }

        /// <summary>释放静态底图（窗口隐藏入托盘时调用，交还大块位图内存）。</summary>
        public void ReleaseStaticCache()
        {
            // 只释放大块静态底图；滑块/主键预渲染位图很小（约 0.6MB），保留下来让托盘唤回只需重建底图。
            if (staticCache != null)
            {
                staticCache.Dispose();
                staticCache = null;
            }
        }

        public void Dispose()
        {
            if (disposed)
                return;
            disposed = true;

            ReleaseStaticCache();
            DisposeVisualCaches();
            if (fonts != null)
            {
                fonts.Dispose();
                fonts = null;
            }
        }

        private void EnsureResources(Size size)
        {
            if (cachedSize != size)
            {
                cachedSize = size;
                metrics = AluMetrics.FromSize(size);

                if (fonts != null)
                {
                    fonts.Dispose();
                    fonts = null;
                }

                ReleaseStaticCache();
                DisposeVisualCaches();
            }

            if (fonts == null)
                fonts = new AluFonts(metrics.Scale);

            if (staticCache == null)
                BuildStaticCache(size);

            EnsureVisualCaches();
        }

        /// <summary>滑块与主键的预渲染位图只在 DPI / 尺寸变化时重建一次。</summary>
        private void EnsureVisualCaches()
        {
            if (visualCacheScale == metrics.Scale
                && thumbNormalCache != null
                && keyNormalCache != null)
                return;

            DisposeVisualCaches();
            visualCacheScale = metrics.Scale;

            thumbNormalCache = AluSliderBayPainter.RenderThumbBitmap(metrics, fonts, false);
            thumbDraggingCache = AluSliderBayPainter.RenderThumbBitmap(metrics, fonts, true);
            keyNormalCache = AluMainButtonPainter.RenderKeyBitmap(metrics, false);
            keyLockedCache = AluMainButtonPainter.RenderKeyBitmap(metrics, true);
        }

        private void DisposeVisualCaches()
        {
            if (thumbNormalCache != null)
            {
                thumbNormalCache.Dispose();
                thumbNormalCache = null;
            }
            if (thumbDraggingCache != null)
            {
                thumbDraggingCache.Dispose();
                thumbDraggingCache = null;
            }
            if (keyNormalCache != null)
            {
                keyNormalCache.Dispose();
                keyNormalCache = null;
            }
            if (keyLockedCache != null)
            {
                keyLockedCache.Dispose();
                keyLockedCache = null;
            }
            visualCacheScale = -1f;
        }

        private void BuildStaticCache(Size size)
        {
            Bitmap bitmap = new Bitmap(size.Width, size.Height, System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
            try
            {
                using (Graphics g = Graphics.FromImage(bitmap))
                {
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                    g.CompositingQuality = CompositingQuality.Default;
                    g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
                    g.Clear(Color.Transparent);

                    // 机身单独画在一张临时图层上：释放 Graphics 后再 LockBits 叠加拉丝纹，
                    // 避免 GDI+ 画布与 LockBits 同时持有同一块像素导致原生状态损坏。
                    using (Bitmap chassisLayer = new Bitmap(size.Width, size.Height,
                        System.Drawing.Imaging.PixelFormat.Format32bppPArgb))
                    {
                        using (Graphics chassisGraphics = Graphics.FromImage(chassisLayer))
                        {
                            chassisGraphics.SmoothingMode = SmoothingMode.AntiAlias;
                            chassisGraphics.PixelOffsetMode = PixelOffsetMode.HighQuality;
                            chassisGraphics.CompositingQuality = CompositingQuality.Default;
                            chassisGraphics.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
                            chassisGraphics.Clear(Color.Transparent);
                            AluChassisPainter.DrawStatic(chassisGraphics, metrics);
                        }

                        AluSurface.ApplyBrushedGrain(chassisLayer, 0x4B4C4B, 4);
                        g.DrawImageUnscaled(chassisLayer, 0, 0);
                    }

                    AluChassisPainter.DrawRecessedModule(g, metrics);
                    AluSliderBayPainter.DrawRail(g, metrics, fonts);
                    AluStatusPainter.DrawGlass(g, metrics);
                    AluMainButtonPainter.DrawSlot(g, metrics);
                    AluFooterPainter.Draw(g, metrics, fonts);
                    AluTitleBarPainter.DrawWindowSlot(g, metrics);
                    AluTitleBarPainter.DrawWindowKeys(g, metrics, 0f, 0f);
                }
            }
            catch (Exception)
            {
                bitmap.Dispose();
                throw;
            }

            staticCache = bitmap;
        }

        private static RectangleF Inflate(RectangleF r, float by)
        {
            r.Inflate(by, by);
            return r;
        }

        private static Rectangle Bounds(RectangleF r, float inflate)
        {
            return Rectangle.Ceiling(Inflate(r, inflate));
        }
    }

    internal static class AluMetricsExtensions
    {
        /// <summary>滑块槽含投影的脏矩形。</summary>
        public static RectangleF SliderBoundsDirty(this AluMetrics m)
        {
            RectangleF r = m.SliderBay;
            r.Inflate(12f * m.Scale, 12f * m.Scale);
            return r;
        }
    }
}
