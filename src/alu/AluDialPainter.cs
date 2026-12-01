using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace KeyboardLock.Alu
{
    /// <summary>
    /// 方案 B 中央同心圆电源拨盘：
    ///   · 外层 142dp 铣削凹槽 + 126dp 360° 光导环（绿 / 红宝石呼吸 / 琥珀）；
    ///   · 内层 114dp 车削金属圆键，按 DPI 预渲染为 normal / locked / unavailable 三张位图；
    ///   · 圆键用极坐标圆锥反光 + 同心 CD 纹生成，锁定后物理下沉 2dp。
    /// 所有高光/光晕均沿抗锯齿圆形路径绘制，禁止任何矩形或路径 SetClip。
    /// </summary>
    internal static class AluDialPainter
    {
        private const float RingWidth = 6.5f;
        private const float RingGrooveWidth = 14f;
        internal const float GlowPadding = 26f;
        private const float DiscShadowPadding = 10f;

        [ThreadStatic] private static ColorMatrix sharedGlowMatrix;

        public static void DrawGrooveStatic(Graphics g, AluMetrics m)
        {
            float s = m.Scale;
            RectangleF outer = m.DialOuter;
            float radius = m.DialOuterRadiusPx;

            // 深邃圆形铣削凹槽。
            AluSurface.FillRoundedVerticalGradient(g, outer, radius,
                new Color[] { AluPalette.DialGrooveTop, AluPalette.DialGrooveBottom },
                AluPalette.TwoStopPositions);

            AluSurface.DrawInnerShadowTop(g, outer, radius, AluPalette.DialGrooveInnerShadow, 7f * s);

            // 凹槽底沿 1dp 受光弧线。
            using (Pen lip = new Pen(AluPalette.DialGrooveLip, 1f * s))
            {
                lip.StartCap = LineCap.Round;
                lip.EndCap = LineCap.Round;
                g.DrawArc(lip, outer.Left + 0.8f * s, outer.Top + 0.8f * s,
                    outer.Width - 1.6f * s, outer.Height - 1.6f * s, 20f, 140f);
            }

            // 光导环所在的内圈凹槽。
            using (Pen groove = new Pen(Color.FromArgb(210, 8, 10, 13), RingGrooveWidth * s))
                g.DrawEllipse(groove, m.DialRing);

            using (Pen edge = new Pen(Color.FromArgb(150, 0, 0, 0), 1f * s))
                g.DrawEllipse(edge, outer.Left + 0.5f * s, outer.Top + 0.5f * s,
                    outer.Width - 1f * s, outer.Height - 1f * s);
        }

        /// <summary>预渲染 114dp 车削金属圆键（含矢量锁芯与状态文字）。</summary>
        public static Bitmap RenderDiscBitmap(AluMetrics m, AluFonts fonts, AluPanelState state)
        {
            int diameter = Math.Max(2, (int)Math.Ceiling(m.DialDisc.Width));
            Bitmap bitmap = new Bitmap(diameter, diameter, PixelFormat.Format32bppPArgb);

            RenderMetalFace(bitmap, state);
            DrawDiscDetails(bitmap, m, fonts, state);
            return bitmap;
        }

        /// <summary>预渲染最大亮度呼吸光晕（含外扩边距），运行时只做 Alpha 合成。</summary>
        public static Bitmap RenderGlowBitmap(AluMetrics m, AluPanelState state)
        {
            int padding = (int)Math.Ceiling(GlowPadding * m.Scale);
            int width = Math.Max(1, (int)Math.Ceiling(m.DialOuter.Width)) + padding * 2;
            int height = Math.Max(1, (int)Math.Ceiling(m.DialOuter.Height)) + padding * 2;
            Bitmap bitmap = new Bitmap(width, height, PixelFormat.Format32bppPArgb);
            using (Graphics g = Graphics.FromImage(bitmap))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                g.CompositingQuality = CompositingQuality.Default;
                g.Clear(Color.Transparent);
                g.TranslateTransform(-m.DialOuter.Left + padding, -m.DialOuter.Top + padding);
                DrawGlowLayers(g, m, state);
            }
            return bitmap;
        }

        /// <summary>预渲染光导环本体（不含呼吸外溢光晕）。</summary>
        public static Bitmap RenderRingBitmap(AluMetrics m, AluPanelState state)
        {
            int width = Math.Max(1, (int)Math.Ceiling(m.DialOuter.Width));
            int height = Math.Max(1, (int)Math.Ceiling(m.DialOuter.Height));
            Bitmap bitmap = new Bitmap(width, height, PixelFormat.Format32bppPArgb);
            using (Graphics g = Graphics.FromImage(bitmap))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                g.CompositingQuality = CompositingQuality.Default;
                g.Clear(Color.Transparent);
                g.TranslateTransform(-m.DialOuter.Left, -m.DialOuter.Top);
                DrawRingBody(g, m, state);
            }
            return bitmap;
        }

        /// <summary>预渲染圆形金属盘底部柔和投影，运行时直接 DrawImageUnscaled 拷贝。</summary>
        public static Bitmap RenderDiscShadowBitmap(AluMetrics m)
        {
            int padding = (int)Math.Ceiling(DiscShadowPadding * m.Scale);
            int width = Math.Max(2, (int)Math.Ceiling(m.DialDisc.Width)) + padding * 2;
            int height = Math.Max(2, (int)Math.Ceiling(m.DialDisc.Height)) + padding * 2;
            Bitmap bitmap = new Bitmap(width, height, PixelFormat.Format32bppPArgb);
            using (Graphics g = Graphics.FromImage(bitmap))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                g.CompositingQuality = CompositingQuality.Default;
                g.Clear(Color.Transparent);
                DrawDiscShadow(g, new RectangleF(padding, padding, m.DialDisc.Width, m.DialDisc.Height),
                    AluPalette.DialMetalShadow, 0f, 6f * m.Scale);
            }
            return bitmap;
        }

        public static void DrawDial(Graphics g, AluMetrics m, AluFonts fonts, AluPanelState state,
            float hover, float press, float lockProgress, float breath,
            Bitmap normalCache, Bitmap lockedCache, Bitmap disabledCache,
            Bitmap ringNormalCache, Bitmap ringLockedCache, Bitmap ringDisabledCache,
            Bitmap glowNormalCache, Bitmap glowLockedCache, Bitmap glowDisabledCache,
            Bitmap discShadowCache, ImageAttributes glowAttributes)
        {
            if (hover < 0f) hover = 0f;
            if (hover > 1f) hover = 1f;
            if (press < 0f) press = 0f;
            if (press > 1f) press = 1f;
            if (lockProgress < 0f) lockProgress = 0f;
            if (lockProgress > 1f) lockProgress = 1f;
            if (breath < 0f) breath = 0f;
            if (breath > 1f) breath = 1f;

            bool locked = state == AluPanelState.Locked;
            bool disabled = state == AluPanelState.Unavailable;
            if (disabled)
            {
                hover = 0f;
                press = 0f;
            }

            Bitmap glowCache = disabled ? glowDisabledCache : (locked ? glowLockedCache : glowNormalCache);
            float glowStrength = locked ? (0.38f + 0.62f * breath) : (disabled ? 0.34f : 0.42f);
            DrawCachedGlow(g, m, glowCache, glowStrength, glowAttributes);

            Bitmap ringCache = disabled ? ringDisabledCache : (locked ? ringLockedCache : ringNormalCache);
            if (ringCache != null)
                g.DrawImageUnscaled(ringCache,
                    (int)Math.Round(m.DialOuter.Left), (int)Math.Round(m.DialOuter.Top));

            float s = m.Scale;
            float sink = (2f * lockProgress + 1.5f * press) * s;
            RectangleF discRect = new RectangleF(m.DialDisc.X, m.DialDisc.Y + sink,
                m.DialDisc.Width, m.DialDisc.Height);

            float shadowOffset = (3.5f - 1.2f * press) * s;
            float shadowSpread = (6f - 2f * lockProgress - 1.2f * press) * s;
            if (shadowOffset > 0.2f)
            {
                if (discShadowCache != null)
                {
                    int shadowPad = (int)Math.Ceiling(DiscShadowPadding * s);
                    g.DrawImageUnscaled(discShadowCache,
                        (int)Math.Round(discRect.X) - shadowPad,
                        (int)Math.Round(discRect.Y + shadowOffset) - shadowPad);
                }
                else
                {
                    DrawDiscShadow(g, discRect, AluPalette.DialMetalShadow, shadowOffset, shadowSpread);
                }
            }

            Bitmap cache = disabled ? disabledCache : (locked ? lockedCache : normalCache);
            if (cache != null)
                g.DrawImageUnscaled(cache,
                    (int)Math.Round(discRect.X), (int)Math.Round(discRect.Y));

            if (hover > 0f && !disabled)
            {
                int alpha = (int)Math.Round((locked ? 20 : 28) * hover);
                if (alpha > 0)
                {
                    using (SolidBrush tint = new SolidBrush(Color.FromArgb(alpha, 255, 255, 255)))
                        g.FillEllipse(tint, discRect);
                }
            }

            // 已锁定：内侧一圈暖红漫反射，强化下沉与金属受热感。
            if (locked)
            {
                RectangleF warm = RectangleF.Inflate(discRect, -1.2f * s, -1.2f * s);
                using (Pen pen = new Pen(AluPalette.DialWarmEdge, 1.0f * s))
                    g.DrawEllipse(pen, warm);
            }

            using (Pen edge = new Pen(AluPalette.DialMetalEdge, 1f * s))
                g.DrawEllipse(edge, discRect.Left + 0.5f * s, discRect.Top + 0.5f * s,
                    discRect.Width - 1f * s, discRect.Height - 1f * s);
        }

        /// <summary>圆形金属盘投影：直接沿椭圆填充，避免每帧构造 5 个 GraphicsPath。</summary>
        private static void DrawDiscShadow(Graphics g, RectangleF r, Color color, float offsetY, float spread)
        {
            const int Layers = 5;
            using (SolidBrush brush = new SolidBrush(Color.Black))
            {
                for (int i = Layers; i >= 1; i--)
                {
                    float t = (float)i / Layers;
                    float expand = spread * t;
                    int alpha = (int)Math.Round(color.A * (1f - t) * 0.9f);
                    if (alpha <= 0)
                        continue;

                    brush.Color = Color.FromArgb(alpha, color.R, color.G, color.B);
                    g.FillEllipse(brush,
                        r.X - expand, r.Y + offsetY - expand,
                        r.Width + expand * 2f, r.Height + expand * 2f);
                }
            }
        }

        private static void DrawGlowLayers(Graphics g, AluMetrics m, AluPanelState state)
        {
            float s = m.Scale;
            RectangleF ring = m.DialRing;
            bool locked = state == AluPanelState.Locked;
            bool disabled = state == AluPanelState.Unavailable;

            Color main;
            if (disabled)
                main = AluPalette.RingAmber;
            else if (locked)
                main = AluPalette.RingRed;
            else
                main = AluPalette.RingGreen;

            // 缓存按最大亮度绘制；运行时由 DrawCachedGlow 统一乘状态/呼吸系数。
            double breathing = 1.0;
            const int Layers = 10;
            using (Pen glow = new Pen(Color.Black))
            {
                for (int k = Layers; k >= 1; k--)
                {
                    float t = (float)k / Layers;
                    float width = (RingWidth + 4f + 18f * t) * s;
                    int alpha = (int)Math.Round(135.0 * breathing * Math.Pow(1f - t, 1.7));
                    if (alpha <= 0)
                        continue;
                    glow.Width = width;
                    glow.Color = Color.FromArgb(alpha, main.R, main.G, main.B);
                    g.DrawEllipse(glow, ring);
                }
            }
        }

        private static void DrawCachedGlow(Graphics g, AluMetrics m, Bitmap glow, float alphaScale,
            ImageAttributes glowAttributes)
        {
            if (glow == null)
                return;
            if (alphaScale < 0f) alphaScale = 0f;
            if (alphaScale > 1f) alphaScale = 1f;

            int padding = (int)Math.Ceiling(GlowPadding * m.Scale);
            int x = (int)Math.Round(m.DialOuter.Left) - padding;
            int y = (int)Math.Round(m.DialOuter.Top) - padding;

            ColorMatrix matrix = sharedGlowMatrix;
            if (matrix == null)
            {
                matrix = new ColorMatrix();
                sharedGlowMatrix = matrix;
            }
            matrix.Matrix00 = alphaScale;
            matrix.Matrix11 = alphaScale;
            matrix.Matrix22 = alphaScale;
            matrix.Matrix33 = alphaScale;
            matrix.Matrix44 = 1f;

            if (glowAttributes != null)
            {
                glowAttributes.SetColorMatrix(matrix);
                g.DrawImage(glow, new Rectangle(x, y, glow.Width, glow.Height),
                    0, 0, glow.Width, glow.Height, GraphicsUnit.Pixel, glowAttributes);
            }
            else
            {
                using (ImageAttributes fallback = new ImageAttributes())
                {
                    fallback.SetColorMatrix(matrix);
                    g.DrawImage(glow, new Rectangle(x, y, glow.Width, glow.Height),
                        0, 0, glow.Width, glow.Height, GraphicsUnit.Pixel, fallback);
                }
            }
        }

        private static void DrawRingBody(Graphics g, AluMetrics m, AluPanelState state)
        {
            float s = m.Scale;
            RectangleF ring = m.DialRing;
            bool locked = state == AluPanelState.Locked;
            bool disabled = state == AluPanelState.Unavailable;

            Color groove;
            Color main;
            Color inner;
            if (disabled)
            {
                groove = AluPalette.RingAmberGroove;
                main = AluPalette.RingAmber;
                inner = AluPalette.RingAmberInner;
            }
            else if (locked)
            {
                groove = AluPalette.RingRedGroove;
                main = AluPalette.RingRed;
                inner = AluPalette.RingRedInner;
            }
            else
            {
                groove = AluPalette.RingGreenGroove;
                main = AluPalette.RingGreen;
                inner = AluPalette.RingGreenInner;
            }

            using (Pen groovePen = new Pen(groove, RingGrooveWidth * s))
                g.DrawEllipse(groovePen, ring);

            // 饱和实色光导条：避免渐变笔把下半环压成暗红，亮度由内层灯丝与顶部反光表达。
            using (Pen body = new Pen(main, RingWidth * s))
                g.DrawEllipse(body, ring);

            using (Pen lowerEdge = new Pen(Shade(main, 0.72f), 1.1f * s))
                g.DrawEllipse(lowerEdge, RectangleF.Inflate(ring, 2.2f * s, 2.2f * s));

            RectangleF filament = RectangleF.Inflate(ring, -1.3f * s, -1.3f * s);
            using (Pen innerPen = new Pen(Color.FromArgb(215, inner.R, inner.G, inner.B), 1.6f * s))
                g.DrawEllipse(innerPen, filament);

            RectangleF outerEdge = RectangleF.Inflate(ring, 0.8f * s, 0.8f * s);
            using (Pen edge = new Pen(Color.FromArgb(110, 0, 0, 0), 1f * s))
                g.DrawEllipse(edge, outerEdge);

            using (Pen spec = new Pen(Color.FromArgb(120, 255, 255, 255), 1.4f * s))
            {
                spec.StartCap = LineCap.Round;
                spec.EndCap = LineCap.Round;
                g.DrawArc(spec, ring.Left + 1.5f * s, ring.Top + 1.2f * s,
                    ring.Width - 3f * s, ring.Height - 2.4f * s, 195f, 120f);
            }
        }

        private static void RenderMetalFace(Bitmap bitmap, AluPanelState state)
        {
            int width = bitmap.Width;
            int height = bitmap.Height;
            float radius = Math.Min(width, height) / 2f;
            float cx = width / 2f;
            float cy = height / 2f;

            BitmapData data = bitmap.LockBits(new Rectangle(0, 0, width, height),
                ImageLockMode.WriteOnly, PixelFormat.Format32bppPArgb);
            try
            {
                int stride = data.Stride;
                byte[] buffer = new byte[stride * height];

                Color top = AluPalette.DialMetalTop;
                Color upper = AluPalette.DialMetalUpper;
                Color mid = AluPalette.DialMetalMid;
                Color bottom = AluPalette.DialMetalBottom;
                bool disabled = state == AluPanelState.Unavailable;

                for (int y = 0; y < height; y++)
                {
                    int offset = y * stride;
                    float dy = (y + 0.5f - cy) / radius;

                    for (int x = 0; x < width; x++)
                    {
                        float dx = (x + 0.5f - cx) / radius;
                        float dist = (float)Math.Sqrt(dx * dx + dy * dy);
                        float pixelDist = dist * radius;
                        float edgeStart = radius - 1.0f;
                        if (pixelDist >= edgeStart + 1.2f)
                            continue;

                        float coverage = 1f;
                        if (pixelDist > edgeStart)
                            coverage = 1f - (pixelDist - edgeStart) / 1.2f;
                        if (coverage <= 0f)
                            continue;

                        float t = (y + 0.5f) / height;
                        float baseR;
                        float baseG;
                        float baseB;
                        if (t < 0.45f)
                            Lerp(top, upper, t / 0.45f, out baseR, out baseG, out baseB);
                        else if (t < 0.72f)
                            Lerp(upper, mid, (t - 0.45f) / 0.27f, out baseR, out baseG, out baseB);
                        else
                            Lerp(mid, bottom, (t - 0.72f) / 0.28f, out baseR, out baseG, out baseB);

                        double theta = Math.Atan2(dy, dx);
                        float sheen = (float)Math.Cos(2.0 * (theta - Math.PI / 4.0));
                        // 极细车床同心圆微纹：高频细密 + 轻微随机环抖动，消除粗大靶心水波纹。
                        float groove1 = (float)Math.Sin(dist * radius * 2.55);
                        float groove2 = (float)Math.Sin(dist * radius * 5.10);
                        uint ringBucket = (uint)(dist * radius * 1.4f);
                        uint ringHash = unchecked(ringBucket * 1664525u + 1013904223u);
                        float ringJitter = ((ringHash >> 16) % 7u - 3f) * 0.002f;
                        float cd = 0.009f * groove1 + 0.004f * groove2 + ringJitter;

                        float vignette = 1f - 0.16f * (float)Math.Pow(dist, 4.0);
                        float topGlint = (float)Math.Max(0.0, 1.0 - (dy + 1.0) / 0.9) * 0.025f;
                        float lockTint = state == AluPanelState.Locked ? 1f + 0.025f * dist : 1f;
                        float cone = 0.15f * sheen;
                        float crescent = 1f - 0.11f * Math.Max(0f, dx * 0.55f + dy * 0.85f);
                        float factor = 1f + cone + cd + topGlint;
                        factor *= vignette * crescent * lockTint;
                        if (disabled)
                            factor *= 0.78f;

                        int alpha = (int)Math.Round(255f * coverage);
                        int red = Clamp(baseR * factor);
                        int green = Clamp(baseG * factor);
                        int blue = Clamp(baseB * factor);

                        // 预乘 Alpha：颜色不得超过 Alpha。
                        red = red * alpha / 255;
                        green = green * alpha / 255;
                        blue = blue * alpha / 255;

                        int index = offset + x * 4;
                        buffer[index] = (byte)blue;
                        buffer[index + 1] = (byte)green;
                        buffer[index + 2] = (byte)red;
                        buffer[index + 3] = (byte)alpha;
                    }
                }

                Marshal.Copy(buffer, 0, data.Scan0, buffer.Length);
            }
            finally
            {
                bitmap.UnlockBits(data);
            }
        }

        private static void DrawDiscDetails(Bitmap bitmap, AluMetrics m, AluFonts fonts, AluPanelState state)
        {
            using (Graphics g = Graphics.FromImage(bitmap))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;

                float size = bitmap.Width;
                float cx = size / 2f;
                float iconCenterY = size * 0.365f;
                bool locked = state == AluPanelState.Locked;
                bool disabled = state == AluPanelState.Unavailable;

                Color iconColor = disabled ? AluPalette.DialDisabledText
                    : (locked ? AluPalette.DialLockedIcon : AluPalette.DialIcon);
                DrawPadlock(g, cx, iconCenterY, locked, disabled, iconColor, size / 114f);

                RectangleF textRect = new RectangleF(size * 0.08f, size * 0.565f, size * 0.84f, size * 0.21f);
                if (disabled)
                {
                    AluText.Draw(g, "不可用", fonts.DialDisabled, AluPalette.DialDisabledText, textRect,
                        AluTextAlign.Center, 0f, AluPalette.DialTextShadow, 1f);
                }
                else if (locked)
                {
                    AluText.Draw(g, "已锁定", fonts.DialLocked, AluPalette.DialLockedText, textRect,
                        AluTextAlign.Center, 0f, AluPalette.DialLockedTextShadow, 0.8f);
                }
                else
                {
                    AluText.Draw(g, "点击锁定", fonts.DialLabel, AluPalette.DialText, textRect,
                        AluTextAlign.Center, 0f, AluPalette.DialTextShadow, 1f);
                }

                // 左上柔和镜面反光，完全落在圆盘内部，避免中心过曝。
                AluSurface.FillRadialHighlight(g,
                    size * 0.34f, size * 0.28f, size * 0.24f, size * 0.16f,
                    Color.FromArgb(46, 255, 255, 255),
                    new Color[] { Color.FromArgb(0, 255, 255, 255) });

                // 圆键顶部内倒角亮弧（随圆盘缩放，避免高 DPI 下与边缘抗锯齿干涉）。
                float discScale = size / 114f;
                float rimInset = 1.6f * discScale;
                using (Pen topLight = new Pen(AluPalette.DialMetalHighlight, 1.3f * discScale))
                {
                    topLight.StartCap = LineCap.Round;
                    topLight.EndCap = LineCap.Round;
                    g.DrawArc(topLight, rimInset, rimInset,
                        size - rimInset * 2f, size - rimInset * 2f, 200f, 140f);
                }
            }
        }

        private static void DrawPadlock(Graphics g, float cx, float cy, bool locked, bool disabled,
            Color color, float scale)
        {
            float s = scale;
            float bodyWidth = 20.5f * s;
            float bodyHeight = 15.5f * s;
            RectangleF body = new RectangleF(cx - bodyWidth / 2f, cy - 1.5f * s, bodyWidth, bodyHeight);

            using (SolidBrush fill = new SolidBrush(color))
            using (SolidBrush keyhole = new SolidBrush(disabled ? Color.FromArgb(150, 110, 116, 128) : Color.FromArgb(220, 255, 255, 255)))
            {
                using (GraphicsPath bodyPath = AluSurface.RoundedPath(body, 3.2f * s))
                    g.FillPath(fill, bodyPath);

                // 锁孔：小圆 + 短竖槽。
                float holeY = body.Top + bodyHeight * 0.42f;
                float holeR = 1.9f * s;
                g.FillEllipse(keyhole, cx - holeR, holeY - holeR, holeR * 2f, holeR * 2f);
                g.FillRectangle(keyhole, cx - 0.7f * s, holeY, 1.4f * s, 3.4f * s);

                if (locked)
                {
                    using (SolidBrush ruby = new SolidBrush(AluPalette.DialKeyhole))
                        g.FillEllipse(ruby, cx - 1.5f * s, holeY - 1.5f * s, 3.0f * s, 3.0f * s);
                }
            }

            using (Pen shackle = new Pen(color, 2.5f * s))
            {
                shackle.StartCap = LineCap.Round;
                shackle.EndCap = LineCap.Round;

                float shackleW = 12.2f * s;
                float shackleR = shackleW / 2f;
                if (locked)
                {
                    RectangleF arc = new RectangleF(cx - shackleR, body.Top - 10.2f * s, shackleW, shackleW);
                    g.DrawArc(shackle, arc, 180f, 180f);
                    g.DrawLine(shackle, cx - shackleR, body.Top - 4.1f * s, cx - shackleR, body.Top + 1.2f * s);
                    g.DrawLine(shackle, cx + shackleR, body.Top - 4.1f * s, cx + shackleR, body.Top + 1.2f * s);
                }
                else
                {
                    // 开锁：锁梁向左抬起张开，右侧竖腿仍稳稳咬入锁体右侧，比例紧实耐看。
                    float openX = cx - shackleR - 2.4f * s;
                    float openTop = body.Top - 11.4f * s;
                    RectangleF arc = new RectangleF(openX, openTop, shackleW, shackleW);
                    g.DrawArc(shackle, arc, 180f, 180f);
                    g.DrawLine(shackle, openX, openTop + shackleR, openX, body.Top - 3.6f * s);
                    g.DrawLine(shackle, openX + shackleW, openTop + shackleR, openX + shackleW, body.Top + 1.2f * s);
                }
            }
        }

        private static Color Shade(Color color, float factor)
        {
            return Color.FromArgb(color.A,
                Clamp(color.R * factor), Clamp(color.G * factor), Clamp(color.B * factor));
        }

        private static void Lerp(Color a, Color b, float t, out float r, out float g, out float bl)
        {
            if (t < 0f) t = 0f;
            if (t > 1f) t = 1f;
            r = a.R + (b.R - a.R) * t;
            g = a.G + (b.G - a.G) * t;
            bl = a.B + (b.B - a.B) * t;
        }

        private static int Clamp(float value)
        {
            if (value <= 0f) return 0;
            if (value >= 255f) return 255;
            return (int)Math.Round(value);
        }
    }
}
