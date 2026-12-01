using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;

namespace KeyboardLock.Alu
{
    /// <summary>
    /// 方案 B 面板渲染器：「Mac Unibody 同心圆电源键魔方」。
    ///
    /// 分层：
    ///   · Static Cache：机身 + 拉丝纹 + 标题栏底板 + 圆盘铣削凹槽 + 药丸外壳 + 键帽 + 窗口键槽；
    ///   · Pre-rendered Discs：车削金属圆键 normal / locked / unavailable 三张位图（DPI 变化时重建）；
    ///   · Dynamic Overlay：360° 光导环与呼吸、圆键下沉/悬停、三段药丸选中态、标题、窗口键悬停。
    ///
    /// 局部重绘：只处理与 clip 相交的动态区块；空闲时窗口键不再重画。
    /// </summary>
    internal sealed class AluPanelRenderer : IDisposable
    {
        private AluMetrics metrics;
        private AluFonts fonts;
        private Size cachedSize = Size.Empty;
        private Bitmap staticCache;
        private Bitmap dialNormalCache;
        private Bitmap dialLockedCache;
        private Bitmap dialDisabledCache;
        private Bitmap ringNormalCache;
        private Bitmap ringLockedCache;
        private Bitmap ringDisabledCache;
        private Bitmap glowNormalCache;
        private Bitmap glowLockedCache;
        private Bitmap glowDisabledCache;
        private Bitmap discShadowCache;
        private Bitmap scopeCache;
        private LockPolicy.LockScope scopeCacheScope;
        private AluPanelState scopeCacheState;
        private bool scopeCachePerDevice;
        private float scopeCacheScale = -1f;
        private float visualCacheScale = -1f;
        private ImageAttributes glowAttributes;
        private bool disposed;

        public AluPanelRenderer()
        {
            // 现有 288×308 视觉测试默认覆盖三段可直选的完整形态；
            // 免驱动模式由主窗体显式设为 false。
            PerDeviceSupported = true;
        }

        public AluPanelState State { get; set; }
        public LockPolicy.LockScope Scope { get; set; }

        /// <summary>当前后端是否支持单键盘分流；false 时「内置 / 外接」呈磨砂禁用态。</summary>
        public bool PerDeviceSupported { get; set; }

        /// <summary>圆盘锁定下沉进度 0..1（180ms 缓动）。</summary>
        public float LockProgress { get; set; }

        /// <summary>圆盘悬停强度 0..1。</summary>
        public float DialHover { get; set; }

        /// <summary>圆盘按压强度 0..1。</summary>
        public float DialPress { get; set; }

        /// <summary>最小化键悬停强度。</summary>
        public float HoverMinimize { get; set; }

        /// <summary>收进托盘键悬停强度。</summary>
        public float HoverClose { get; set; }

        /// <summary>锁定态红宝石光导环呼吸相位 0..1。</summary>
        public float LedBreath { get; set; }

        private int hoverScopeSegment = -1;

        /// <summary>范围药丸当前悬停段：-1 无，0 内置，1 全部，2 外接。</summary>
        public int HoverScopeSegment
        {
            get { return hoverScopeSegment; }
            set { hoverScopeSegment = value; }
        }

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

        /// <summary>圆盘区域（与 AluDialPainter.GlowPadding 严格一致，避免呼吸光晕边缘被裁剪）。</summary>
        public Rectangle DialBounds
        {
            get { return Bounds(Metrics.DialOuter, AluDialPainter.GlowPadding * Metrics.Scale); }
        }

        /// <summary>三段药丸区域（含外壳投影）。</summary>
        public Rectangle ScopeBounds
        {
            get { return Bounds(Metrics.ScopeBar, 5f * Metrics.Scale); }
        }

        public Rectangle WindowControlsBounds
        {
            get { return Bounds(Metrics.WinSlot, 3f * Metrics.Scale); }
        }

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
                g.CompositingQuality = CompositingQuality.Default;
                g.InterpolationMode = InterpolationMode.NearestNeighbor;
                g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;

                if (staticCache != null)
                    g.DrawImageUnscaled(staticCache, 0, 0);

                if (c.IntersectsWith(DialBounds))
                {
                    EnsureVisualCaches();
                    if (glowAttributes == null)
                        glowAttributes = new ImageAttributes();
                    AluDialPainter.DrawDial(g, m, fonts, State, DialHover, DialPress,
                        LockProgress, LedBreath, dialNormalCache, dialLockedCache, dialDisabledCache,
                        ringNormalCache, ringLockedCache, ringDisabledCache,
                        glowNormalCache, glowLockedCache, glowDisabledCache,
                        discShadowCache, glowAttributes);
                }

                if (c.IntersectsWith(ScopeBounds))
                {
                    EnsureScopeCache();
                    if (scopeCache != null)
                        g.DrawImageUnscaled(scopeCache,
                            (int)Math.Round(m.ScopeBar.Left), (int)Math.Round(m.ScopeBar.Top));
                    AluScopeBarPainter.DrawOverlay(g, m, fonts, Scope, State, HoverScopeSegment,
                        LedBreath, PerDeviceSupported);
                }

                // 窗口键正常态已在静态缓存中；只有悬停动画期间才重画。
                if ((HoverMinimize > 0.002f || HoverClose > 0.002f)
                    && c.IntersectsWith(WindowControlsBounds))
                    AluTitleBarPainter.DrawWindowKeys(g, m, HoverMinimize, HoverClose);
            }
            finally
            {
                g.Restore(saved);
            }
        }

        public AluHitTarget HitTest(Point point)
        {
            AluMetrics m = Metrics;

            if (m.MinimizeButton.Contains(point))
                return AluHitTarget.Minimize;
            if (m.CloseButton.Contains(point))
                return AluHitTarget.CloseToTray;

            if (m.DialContains(point))
                return AluHitTarget.Dial;

            int segment = m.ScopeSegmentAt(point);
            if (segment == 0)
                return AluHitTarget.ScopeBuiltIn;
            if (segment == 1)
                return AluHitTarget.ScopeAll;
            if (segment == 2)
                return AluHitTarget.ScopeExternal;

            if (m.TitleBar.Contains(point))
                return AluHitTarget.TitleBar;

            return AluHitTarget.None;
        }

        public bool IsInteractive(AluHitTarget target)
        {
            if (target == AluHitTarget.None)
                return false;
            if (target == AluHitTarget.Dial)
                return State != AluPanelState.Unavailable;
            return true;
        }

        /// <summary>释放大块静态底图；圆盘缓存很小，保留给托盘唤回秒开。</summary>
        public void ReleaseStaticCache()
        {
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
            DisposeScopeCache();
            if (glowAttributes != null)
            {
                glowAttributes.Dispose();
                glowAttributes = null;
            }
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
                DisposeScopeCache();
            }

            if (fonts == null)
                fonts = new AluFonts(metrics.Scale);
            if (staticCache == null)
                BuildStaticCache(size);
            EnsureVisualCaches();
        }

        private void EnsureVisualCaches()
        {
            if (visualCacheScale == metrics.Scale
                && dialNormalCache != null
                && dialLockedCache != null
                && dialDisabledCache != null)
                return;

            DisposeVisualCaches();
            visualCacheScale = metrics.Scale;

            dialNormalCache = AluDialPainter.RenderDiscBitmap(metrics, fonts, AluPanelState.Unlocked);
            dialLockedCache = AluDialPainter.RenderDiscBitmap(metrics, fonts, AluPanelState.Locked);
            dialDisabledCache = AluDialPainter.RenderDiscBitmap(metrics, fonts, AluPanelState.Unavailable);
            ringNormalCache = AluDialPainter.RenderRingBitmap(metrics, AluPanelState.Unlocked);
            ringLockedCache = AluDialPainter.RenderRingBitmap(metrics, AluPanelState.Locked);
            ringDisabledCache = AluDialPainter.RenderRingBitmap(metrics, AluPanelState.Unavailable);
            glowNormalCache = AluDialPainter.RenderGlowBitmap(metrics, AluPanelState.Unlocked);
            glowLockedCache = AluDialPainter.RenderGlowBitmap(metrics, AluPanelState.Locked);
            glowDisabledCache = AluDialPainter.RenderGlowBitmap(metrics, AluPanelState.Unavailable);
            discShadowCache = AluDialPainter.RenderDiscShadowBitmap(metrics);
        }

        private void EnsureScopeCache()
        {
            if (scopeCacheScale == metrics.Scale
                && scopeCacheScope == Scope
                && scopeCacheState == State
                && scopeCachePerDevice == PerDeviceSupported
                && scopeCache != null)
                return;

            DisposeScopeCache();
            scopeCacheScale = metrics.Scale;
            scopeCacheScope = Scope;
            scopeCacheState = State;
            scopeCachePerDevice = PerDeviceSupported;
            scopeCache = AluScopeBarPainter.RenderBaseBitmap(metrics, fonts, Scope, State, PerDeviceSupported);
        }

        private void DisposeScopeCache()
        {
            if (scopeCache != null)
            {
                scopeCache.Dispose();
                scopeCache = null;
            }
            scopeCacheScale = -1f;
        }

        private void DisposeVisualCaches()
        {
            if (dialNormalCache != null) { dialNormalCache.Dispose(); dialNormalCache = null; }
            if (dialLockedCache != null) { dialLockedCache.Dispose(); dialLockedCache = null; }
            if (dialDisabledCache != null) { dialDisabledCache.Dispose(); dialDisabledCache = null; }
            if (ringNormalCache != null) { ringNormalCache.Dispose(); ringNormalCache = null; }
            if (ringLockedCache != null) { ringLockedCache.Dispose(); ringLockedCache = null; }
            if (ringDisabledCache != null) { ringDisabledCache.Dispose(); ringDisabledCache = null; }
            if (glowNormalCache != null) { glowNormalCache.Dispose(); glowNormalCache = null; }
            if (glowLockedCache != null) { glowLockedCache.Dispose(); glowLockedCache = null; }
            if (glowDisabledCache != null) { glowDisabledCache.Dispose(); glowDisabledCache = null; }
            if (discShadowCache != null) { discShadowCache.Dispose(); discShadowCache = null; }
            visualCacheScale = -1f;
        }

        private void BuildStaticCache(Size size)
        {
            Bitmap bitmap = new Bitmap(size.Width, size.Height,
                System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
            try
            {
                using (Graphics g = Graphics.FromImage(bitmap))
                {
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                    g.CompositingQuality = CompositingQuality.Default;
                    g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
                    g.Clear(Color.Transparent);

                    using (Bitmap chassisLayer = new Bitmap(size.Width, size.Height,
                        System.Drawing.Imaging.PixelFormat.Format32bppPArgb))
                    {
                        using (Graphics cg = Graphics.FromImage(chassisLayer))
                        {
                            cg.SmoothingMode = SmoothingMode.AntiAlias;
                            cg.PixelOffsetMode = PixelOffsetMode.HighQuality;
                            cg.CompositingQuality = CompositingQuality.Default;
                            cg.Clear(Color.Transparent);
                            AluChassisPainter.DrawStatic(cg, metrics);
                        }

                        AluSurface.ApplyBrushedGrain(chassisLayer, 0x4B4C4B, 4);
                        g.DrawImageUnscaled(chassisLayer, 0, 0);
                    }

                    AluDialPainter.DrawGrooveStatic(g, metrics);
                    AluScopeBarPainter.DrawShell(g, metrics);
                    AluFooterPainter.Draw(g, metrics, fonts);
                    AluTitleBarPainter.DrawTitle(g, metrics, fonts);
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
}
