using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace KeyboardLock.Alu
{
    /// <summary>
    /// 绘制底座：圆角路径、多段渐变、径向高光、内斜面、外投影、机械条纹。
    ///
    /// 所有圆角部件一律沿 GraphicsPath 抗锯齿填充/描边，**绝不使用 g.SetClip(GraphicsPath)**：
    /// GDI+ 的区域裁剪在光栅化阶段量化为 1-bit 硬掩码，会在四角留下肉眼可见的方角毛边。
    /// 需要"只在顶部/底部一段"的高光与内阴影时，改用 <see cref="TopArcPath"/> /
    /// <see cref="BottomArcPath"/> 生成沿圆角轮廓的矢量弧段，再以亚像素笔描边。
    /// </summary>
    internal static class AluSurface
    {
        /// <summary>生成圆角矩形路径。</summary>
        public static GraphicsPath RoundedPath(RectangleF r, float radius)
        {
            GraphicsPath path = new GraphicsPath();
            if (r.Width <= 0f || r.Height <= 0f)
                return path;

            float d = radius * 2f;
            if (d <= 0f || d > Math.Min(r.Width, r.Height))
            {
                path.AddRectangle(r);
                return path;
            }

            path.AddArc(r.X, r.Y, d, d, 180f, 90f);
            path.AddArc(r.Right - d, r.Y, d, d, 270f, 90f);
            path.AddArc(r.Right - d, r.Bottom - d, d, d, 0f, 90f);
            path.AddArc(r.X, r.Bottom - d, d, d, 90f, 90f);
            path.CloseFigure();
            return path;
        }

        /// <summary>只有上沿圆角、下方直边的路径（标题栏底板）。</summary>
        public static GraphicsPath TopRoundedPath(RectangleF r, float radius)
        {
            GraphicsPath path = new GraphicsPath();
            if (r.Width <= 0f || r.Height <= 0f)
                return path;

            float d = radius * 2f;
            if (d <= 0f || d > Math.Min(r.Width, r.Height))
            {
                path.AddRectangle(r);
                return path;
            }

            path.AddArc(r.X, r.Y, d, d, 180f, 90f);
            path.AddArc(r.Right - d, r.Y, d, d, 270f, 90f);
            path.AddLine(r.Right, r.Bottom, r.X, r.Bottom);
            path.CloseFigure();
            return path;
        }

        /// <summary>只有左侧圆角、右侧直边的路径（三段药丸左段）。</summary>
        public static GraphicsPath LeftRoundedPath(RectangleF r, float radius)
        {
            GraphicsPath path = new GraphicsPath();
            if (r.Width <= 0f || r.Height <= 0f)
                return path;

            float d = Math.Min(radius * 2f, Math.Min(r.Width * 2f, r.Height));
            if (d <= 0f)
            {
                path.AddRectangle(r);
                return path;
            }

            float rr = d / 2f;
            path.AddArc(r.X, r.Y, d, d, 180f, 90f);
            path.AddLine(r.X + rr, r.Y, r.Right, r.Y);
            path.AddLine(r.Right, r.Bottom, r.X + rr, r.Bottom);
            path.AddArc(r.X, r.Bottom - d, d, d, 90f, 90f);
            path.CloseFigure();
            return path;
        }

        /// <summary>只有右侧圆角、左侧直边的路径（三段药丸右段）。</summary>
        public static GraphicsPath RightRoundedPath(RectangleF r, float radius)
        {
            GraphicsPath path = new GraphicsPath();
            if (r.Width <= 0f || r.Height <= 0f)
                return path;

            float d = Math.Min(radius * 2f, Math.Min(r.Width * 2f, r.Height));
            if (d <= 0f)
            {
                path.AddRectangle(r);
                return path;
            }

            float rr = d / 2f;
            path.AddLine(r.X, r.Y, r.Right - rr, r.Y);
            path.AddArc(r.Right - d, r.Y, d, d, 270f, 90f);
            path.AddArc(r.Right - d, r.Bottom - d, d, d, 0f, 90f);
            path.AddLine(r.Right - rr, r.Bottom, r.X, r.Bottom);
            path.CloseFigure();
            return path;
        }

        /// <summary>左圆角段的上沿弧线（左弧 → 上直边至右端）。</summary>
        public static GraphicsPath LeftTopArcPath(RectangleF r, float radius, float inset)
        {
            RectangleF inner = RectangleF.Inflate(r, -inset, -inset);
            GraphicsPath path = new GraphicsPath();
            if (inner.Width <= 1f || inner.Height <= 1f)
                return path;

            float d = Math.Max(1f, Math.Min((radius - inset) * 2f, inner.Height));
            path.AddArc(inner.X, inner.Y, d, d, 180f, 90f);
            path.AddLine(inner.X + d / 2f, inner.Y, r.Right, inner.Y);
            return path;
        }

        /// <summary>左圆角段的下沿弧线（右端 → 底直边 → 左下弧）。</summary>
        public static GraphicsPath LeftBottomArcPath(RectangleF r, float radius, float inset)
        {
            RectangleF inner = RectangleF.Inflate(r, -inset, -inset);
            GraphicsPath path = new GraphicsPath();
            if (inner.Width <= 1f || inner.Height <= 1f)
                return path;

            float d = Math.Max(1f, Math.Min((radius - inset) * 2f, inner.Height));
            path.AddLine(r.Right, inner.Bottom, inner.X + d / 2f, inner.Bottom);
            path.AddArc(inner.X, inner.Bottom - d, d, d, 90f, 90f);
            return path;
        }

        /// <summary>右圆角段的上沿弧线（左端 → 上直边 → 右上弧）。</summary>
        public static GraphicsPath RightTopArcPath(RectangleF r, float radius, float inset)
        {
            RectangleF inner = RectangleF.Inflate(r, -inset, -inset);
            GraphicsPath path = new GraphicsPath();
            if (inner.Width <= 1f || inner.Height <= 1f)
                return path;

            float d = Math.Max(1f, Math.Min((radius - inset) * 2f, inner.Height));
            path.AddLine(r.X, inner.Y, inner.Right - d / 2f, inner.Y);
            path.AddArc(inner.Right - d, inner.Y, d, d, 270f, 90f);
            return path;
        }

        /// <summary>右圆角段的下沿弧线（右下弧 → 底直边 → 左端）。</summary>
        public static GraphicsPath RightBottomArcPath(RectangleF r, float radius, float inset)
        {
            RectangleF inner = RectangleF.Inflate(r, -inset, -inset);
            GraphicsPath path = new GraphicsPath();
            if (inner.Width <= 1f || inner.Height <= 1f)
                return path;

            float d = Math.Max(1f, Math.Min((radius - inset) * 2f, inner.Height));
            path.AddArc(inner.Right - d, inner.Bottom - d, d, d, 0f, 90f);
            path.AddLine(inner.Right - d / 2f, inner.Bottom, r.X, inner.Bottom);
            return path;
        }

        /// <summary>圆角矩形上沿（左弧 → 顶边 → 右弧）。inset 为向内收缩量。</summary>
        public static GraphicsPath TopArcPath(RectangleF r, float radius, float inset)
        {
            RectangleF inner = RectangleF.Inflate(r, -inset, -inset);
            float arcRadius = radius - inset;
            if (arcRadius < 0.5f)
                arcRadius = 0.5f;

            GraphicsPath path = new GraphicsPath();
            if (inner.Width <= 1f || inner.Height <= 1f)
                return path;

            float d = arcRadius * 2f;
            if (d > inner.Width)
                d = inner.Width;
            if (d > inner.Height)
                d = inner.Height;

            path.AddArc(inner.X, inner.Y, d, d, 180f, 90f);
            path.AddLine(inner.X + d / 2f, inner.Y, inner.Right - d / 2f, inner.Y);
            path.AddArc(inner.Right - d, inner.Y, d, d, 270f, 90f);
            return path;
        }

        /// <summary>圆角矩形下沿（右弧 → 底边 → 左弧）。</summary>
        public static GraphicsPath BottomArcPath(RectangleF r, float radius, float inset)
        {
            RectangleF inner = RectangleF.Inflate(r, -inset, -inset);
            float arcRadius = radius - inset;
            if (arcRadius < 0.5f)
                arcRadius = 0.5f;

            GraphicsPath path = new GraphicsPath();
            if (inner.Width <= 1f || inner.Height <= 1f)
                return path;

            float d = arcRadius * 2f;
            if (d > inner.Width)
                d = inner.Width;
            if (d > inner.Height)
                d = inner.Height;

            path.AddArc(inner.Right - d, inner.Bottom - d, d, d, 0f, 90f);
            path.AddLine(inner.Right - d / 2f, inner.Bottom, inner.X + d / 2f, inner.Bottom);
            path.AddArc(inner.X, inner.Bottom - d, d, d, 90f, 90f);
            return path;
        }

        public static void FillRounded(Graphics g, RectangleF r, float radius, Brush brush)
        {
            using (GraphicsPath path = RoundedPath(r, radius))
                g.FillPath(brush, path);
        }

        public static void DrawRounded(Graphics g, RectangleF r, float radius, Pen pen)
        {
            using (GraphicsPath path = RoundedPath(r, radius))
                g.DrawPath(pen, path);
        }

        /// <summary>竖直多段渐变（单把画刷 ColorBlend 插值，避免多段重叠接缝与重复创建画刷）。</summary>
        public static void FillVerticalGradient(Graphics g, RectangleF r, Color[] stops, float[] positions)
        {
            FillGradient(g, r, stops, positions, LinearGradientMode.Vertical);
        }

        /// <summary>水平多段渐变（左右边缘的高光 / 暗边）。</summary>
        public static void FillHorizontalGradient(Graphics g, RectangleF r, Color[] stops, float[] positions)
        {
            FillGradient(g, r, stops, positions, LinearGradientMode.Horizontal);
        }

        private static void FillGradient(Graphics g, RectangleF r, Color[] stops, float[] positions, LinearGradientMode mode)
        {
            if (r.Width <= 0f || r.Height <= 0f || stops.Length == 0)
                return;

            if (stops.Length == 1)
            {
                using (SolidBrush b = new SolidBrush(stops[0]))
                    g.FillRectangle(b, r);
                return;
            }

            using (LinearGradientBrush brush = CreateGradientBrush(r, stops, positions, mode))
                g.FillRectangle(brush, r);
        }

        private static LinearGradientBrush CreateGradientBrush(RectangleF r, Color[] stops, float[] positions, LinearGradientMode mode)
        {
            LinearGradientBrush brush = new LinearGradientBrush(r, stops[0], stops[stops.Length - 1], mode);
            brush.WrapMode = WrapMode.TileFlipXY;
            if (stops.Length > 2)
            {
                ColorBlend blend = new ColorBlend(stops.Length);
                blend.Colors = stops;
                blend.Positions = positions;
                brush.InterpolationColors = blend;
            }
            return brush;
        }

        /// <summary>圆角区域内的竖直渐变填充（直接沿圆角路径抗锯齿填充，无直角外溢）。</summary>
        public static void FillRoundedVerticalGradient(Graphics g, RectangleF r, float radius, Color[] stops, float[] positions)
        {
            if (r.Width <= 0f || r.Height <= 0f || stops.Length == 0)
                return;

            if (stops.Length == 1)
            {
                using (SolidBrush b = new SolidBrush(stops[0]))
                    FillRounded(g, r, radius, b);
                return;
            }

            using (LinearGradientBrush brush = CreateGradientBrush(r, stops, positions, LinearGradientMode.Vertical))
                FillRounded(g, r, radius, brush);
        }

        /// <summary>圆角区域内的斜向渐变（玻璃镀膜反光）：角度用度数，0=水平向右，90=竖直向下。</summary>
        public static void FillRoundedAngleGradient(Graphics g, RectangleF r, float radius,
            Color from, Color to, float angleDegrees)
        {
            if (r.Width <= 0f || r.Height <= 0f)
                return;

            using (LinearGradientBrush brush = new LinearGradientBrush(r, from, to, angleDegrees))
                FillRounded(g, r, radius, brush);
        }

        /// <summary>
        /// 就地叠加 CNC 水平拉丝微纹理（直接在静态缓存位图上做 32bpp 像素调制）。
        /// 只在静态缓存重建时执行一次；比额外生成整幅纹理图层再 TextureBrush 填充快一个数量级。
        /// 只调制已有像素（Alpha &gt; 0），透明圆角外区域保持不变；强度按百分比给出（例如 3 = ±3%）。
        /// </summary>
        public static void ApplyBrushedGrain(Bitmap bitmap, int seed, int strengthPercent)
        {
            if (bitmap == null || strengthPercent <= 0)
                return;

            int width = bitmap.Width;
            int height = bitmap.Height;
            if (width <= 0 || height <= 0)
                return;

            BitmapData data = bitmap.LockBits(new Rectangle(0, 0, width, height),
                ImageLockMode.ReadWrite, PixelFormat.Format32bppPArgb);
            try
            {
                int stride = data.Stride;
                byte[] buffer = new byte[stride * height];
                Marshal.Copy(data.Scan0, buffer, 0, buffer.Length);

                uint state = unchecked((uint)seed);
                for (int y = 0; y < height; y++)
                {
                    state = unchecked(state * 1664525u + 1013904223u);
                    int delta = (int)((state >> 16) % 7u) - 3; // -3..+3
                    int offset = y * stride;

                    for (int x = 0; x < width; x++)
                    {
                        int index = offset + x * 4;
                        int alpha = buffer[index + 3];
                        if (alpha == 0)
                            continue;

                        state = unchecked(state * 1664525u + 1013904223u);
                        int jitter = (int)((state >> 20) % 3u) - 1;
                        int value = delta + jitter;
                        if (value == 0)
                            continue;

                        int factor = 100 + value * strengthPercent / 3;
                        int blue = buffer[index] * factor / 100;
                        int green = buffer[index + 1] * factor / 100;
                        int red = buffer[index + 2] * factor / 100;
                        if (blue > 255) blue = 255;
                        if (green > 255) green = 255;
                        if (red > 255) red = 255;
                        // 预乘 Alpha：任一颜色通道都不能超过 Alpha。
                        if (blue > alpha) blue = alpha;
                        if (green > alpha) green = alpha;
                        if (red > alpha) red = alpha;

                        buffer[index] = (byte)blue;
                        buffer[index + 1] = (byte)green;
                        buffer[index + 2] = (byte)red;
                    }
                }

                Marshal.Copy(buffer, 0, data.Scan0, buffer.Length);
            }
            finally
            {
                bitmap.UnlockBits(data);
            }
        }

        /// <summary>
        /// 圆形/椭圆径向渐变（LED 灯珠用）：沿椭圆边界抗锯齿一次填充，焦点按 focus (0~1) 偏心定位，绝不溢出 r。
        /// stops / positions 与 CSS radial-gradient 顺序一致（0 = 焦点核心，1 = 外缘）。
        /// </summary>
        public static void FillRadialGradient(Graphics g, RectangleF r, PointF focus, Color[] stops, float[] positions)
        {
            if (r.Width <= 0f || r.Height <= 0f || stops.Length == 0)
                return;

            if (stops.Length == 1)
            {
                using (SolidBrush b = new SolidBrush(stops[0]))
                    g.FillEllipse(b, r);
                return;
            }

            int n = stops.Length;
            Color[] reversedColors = new Color[n];
            float[] reversedPositions = new float[n];
            // PathGradientBrush 的 ColorBlend 方向与 CSS 相反：0 = 外边界，1 = CenterPoint。
            for (int i = 0; i < n; i++)
            {
                reversedColors[i] = stops[n - 1 - i];
                reversedPositions[i] = 1f - positions[n - 1 - i];
            }
            reversedPositions[0] = 0f;
            reversedPositions[n - 1] = 1f;

            using (GraphicsPath path = new GraphicsPath())
            {
                path.AddEllipse(r);
                using (PathGradientBrush brush = new PathGradientBrush(path))
                {
                    brush.CenterPoint = new PointF(r.Left + r.Width * focus.X, r.Top + r.Height * focus.Y);
                    ColorBlend blend = new ColorBlend(n);
                    blend.Colors = reversedColors;
                    blend.Positions = reversedPositions;
                    brush.InterpolationColors = blend;
                    g.FillPath(brush, path);
                }
            }
        }

        /// <summary>椭圆径向高光（中心颜色向外缘渐隐，机身顶光与主按钮顶光共用）。</summary>
        public static void FillRadialHighlight(Graphics g, float cx, float cy, float rx, float ry, Color centerColor, Color[] surround)
        {
            if (rx <= 0f || ry <= 0f)
                return;

            RectangleF ellipse = new RectangleF(cx - rx, cy - ry, rx * 2f, ry * 2f);
            using (GraphicsPath path = new GraphicsPath())
            {
                path.AddEllipse(ellipse);
                using (PathGradientBrush brush = new PathGradientBrush(path))
                {
                    brush.CenterPoint = new PointF(cx, cy);
                    brush.CenterColor = centerColor;
                    brush.SurroundColors = surround;
                    g.FillEllipse(brush, ellipse);
                }
            }
        }

        /// <summary>
        /// 柔和外发光：以圆心向外扩散，透明度按平方衰减（CSS box-shadow 0 0 Npx 的近似）。
        /// </summary>
        public static void DrawGlow(Graphics g, RectangleF lens, Color color, double maxAlpha, float spread)
        {
            const int Layers = 10;
            float cx = lens.Left + lens.Width / 2f;
            float cy = lens.Top + lens.Height / 2f;
            float baseR = Math.Max(lens.Width, lens.Height) / 2f;

            using (SolidBrush brush = new SolidBrush(Color.Black))
            {
                for (int k = Layers; k >= 1; k--)
                {
                    float t = (float)k / Layers;                       // 1 = 最外层
                    float radius = baseR * (1f + spread * t);
                    float target = (float)maxAlpha * (1f - t) * (1f - t);
                    if (target <= 0.002f)
                        continue;

                    // 每一层的 alpha 反推自「累计不透明度」，叠出接近二次衰减的光晕。
                    int layersBelow = Layers - k + 1;
                    double a = 1.0 - Math.Pow(1.0 - target, 1.0 / layersBelow);
                    int alpha = (int)Math.Round(a * 255.0);
                    if (alpha <= 0)
                        continue;

                    brush.Color = Color.FromArgb(alpha, color.R, color.G, color.B);
                    g.FillEllipse(brush, cx - radius, cy - radius, radius * 2f, radius * 2f);
                }
            }
        }

        /// <summary>内斜面：沿圆角上沿的 1px 受光高光（矢量弧段，无方角）。</summary>
        public static void DrawInnerTopLight(Graphics g, RectangleF r, float radius, Color color, float thickness)
        {
            if (thickness <= 0f)
                return;

            using (Pen pen = new Pen(color, Math.Max(1f, thickness)))
            using (GraphicsPath path = TopArcPath(r, radius, Math.Max(0.5f, thickness * 0.5f)))
            {
                pen.StartCap = LineCap.Round;
                pen.EndCap = LineCap.Round;
                pen.LineJoin = LineJoin.Round;
                g.DrawPath(pen, path);
            }
        }

        /// <summary>内斜面：沿圆角下沿的压边线。</summary>
        public static void DrawInnerBottomEdge(Graphics g, RectangleF r, float radius, Color color, float thickness)
        {
            if (thickness <= 0f)
                return;

            using (Pen pen = new Pen(color, Math.Max(1f, thickness)))
            using (GraphicsPath path = BottomArcPath(r, radius, Math.Max(0.5f, thickness * 0.5f)))
            {
                pen.StartCap = LineCap.Round;
                pen.EndCap = LineCap.Round;
                pen.LineJoin = LineJoin.Round;
                g.DrawPath(pen, path);
            }
        }

        /// <summary>柔和投影：向下偏移的模糊暗影（逐层扩张的圆角叠加，圆角本身抗锯齿）。</summary>
        public static void DrawDropShadow(Graphics g, RectangleF r, float radius, Color color, float offsetY, float spread)
        {
            const int Layers = 5;
            using (SolidBrush brush = new SolidBrush(Color.Black))
            {
                for (int i = Layers; i >= 1; i--)
                {
                    float t = (float)i / Layers;                   // 1 = 最外层
                    RectangleF shadow = new RectangleF(r.X, r.Y + offsetY, r.Width, r.Height);
                    shadow.Inflate(spread * t, spread * t);
                    int alpha = (int)Math.Round(color.A * (1f - t) * 0.9f);
                    if (alpha <= 0)
                        continue;
                    brush.Color = Color.FromArgb(alpha, color.R, color.G, color.B);
                    FillRounded(g, shadow, radius + spread * t, brush);
                }
            }
        }

        /// <summary>圆角矩形顶部的受光带（沿轮廓的矢量弧段）。</summary>
        public static void DrawTopBand(Graphics g, RectangleF r, float radius, Color color, float thickness, float inset)
        {
            if (thickness <= 0f)
                return;

            using (Pen pen = new Pen(color, Math.Max(1f, thickness)))
            using (GraphicsPath path = TopArcPath(r, radius, inset + thickness * 0.5f))
            {
                pen.StartCap = LineCap.Round;
                pen.EndCap = LineCap.Round;
                pen.LineJoin = LineJoin.Round;
                g.DrawPath(pen, path);
            }
        }

        /// <summary>圆角矩形底部的压边（沿轮廓的矢量弧段）。</summary>
        public static void DrawBottomBand(Graphics g, RectangleF r, float radius, Color color, float thickness, float inset)
        {
            if (thickness <= 0f)
                return;

            using (Pen pen = new Pen(color, Math.Max(1f, thickness)))
            using (GraphicsPath path = BottomArcPath(r, radius, inset + thickness * 0.5f))
            {
                pen.StartCap = LineCap.Round;
                pen.EndCap = LineCap.Round;
                pen.LineJoin = LineJoin.Round;
                g.DrawPath(pen, path);
            }
        }

        /// <summary>
        /// 内阴影：沿圆角上沿向内叠加多条逐渐变淡的弧线，近似 CSS inset 0 Npx Mpx。
        /// 不用裁剪，因此四角完全平滑。
        /// </summary>
        public static void DrawInnerShadowTop(Graphics g, RectangleF r, float radius, Color color, float depth)
        {
            if (depth <= 0f || color.A == 0)
                return;

            const int Layers = 7;
            using (Pen pen = new Pen(Color.Black))
            {
                pen.StartCap = LineCap.Round;
                pen.EndCap = LineCap.Round;
                pen.LineJoin = LineJoin.Round;

                for (int i = 0; i < Layers; i++)
                {
                    float t = (float)i / (Layers - 1);
                    float inset = depth * (i + 0.5f) / Layers;
                    float alpha = color.A * (1f - t) * (1f - t) * 0.55f;
                    if (alpha < 1f)
                        continue;

                    pen.Color = Color.FromArgb((int)Math.Round(alpha), color.R, color.G, color.B);
                    pen.Width = Math.Max(1f, depth / Layers * 1.6f);

                    using (GraphicsPath path = TopArcPath(r, radius, inset))
                        g.DrawPath(pen, path);
                }
            }
        }

        /// <summary>竖直机械条纹（导轨拉丝）。调用方应把 x 范围收在圆角直边内，避免角落外溢。</summary>
        public static void FillVerticalStripes(Graphics g, RectangleF r, Color light, Color dark, float period, float duty)
        {
            if (r.Width <= 0f || r.Height <= 0f || period <= 0f)
                return;

            using (SolidBrush lightBrush = new SolidBrush(light))
            using (SolidBrush darkBrush = new SolidBrush(dark))
            {
                for (float x = r.Left; x < r.Right; x += period)
                {
                    g.FillRectangle(lightBrush, x, r.Top, duty, r.Height);
                    g.FillRectangle(darkBrush, x + duty, r.Top, period - duty, r.Height);
                }
            }
        }

        /// <summary>线性混合两种颜色（t=0 返回 a，t=1 返回 b）。</summary>
        public static Color Blend(Color a, Color b, float t)
        {
            if (t <= 0f)
                return a;
            if (t >= 1f)
                return b;

            int alpha = (int)Math.Round(a.A + (b.A - a.A) * t);
            int red = (int)Math.Round(a.R + (b.R - a.R) * t);
            int green = (int)Math.Round(a.G + (b.G - a.G) * t);
            int blue = (int)Math.Round(a.B + (b.B - a.B) * t);
            return Color.FromArgb(alpha, red, green, blue);
        }
    }
}
