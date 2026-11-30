using System;
using System.Drawing;
using System.Drawing.Drawing2D;

namespace KeyboardLock.Alu
{
    /// <summary>
    /// 铝制机身（静态层）：CNC 拉丝纹、底色渐变、顶部漫反射高光、左右边缘反光、内斜面、
    /// 标题栏底板与外轮廓压线。所有圆角均沿路径抗锯齿绘制，不存在方角溢出。
    /// </summary>
    internal static class AluChassisPainter
    {
        // PathGradientBrush 的外圈颜色：固定不变，避免每帧 new 一个单元素数组。
        public static void DrawStatic(Graphics g, AluMetrics m)
        {
            RectangleF chassis = m.Chassis;
            RectangleF content = m.ChassisContent;
            float radius = m.ChassisRadiusPx;
            float s = m.Scale;

            // 1. 机身底色：沿圆角路径填充。
            AluSurface.FillRoundedVerticalGradient(g, chassis, radius,
                AluPalette.ChassisStops, AluPalette.ChassisPositions);

            // 2. 顶部漫反射高光：直接沿圆角路径做径向渐变，不再生成整幅离屏图层。
            DrawTopHighlight(g, chassis, radius);

            // 4. 左右边缘反光：沿圆角路径填充水平渐变。
            using (LinearGradientBrush edgeBrush = new LinearGradientBrush(
                chassis, AluPalette.ChassisEdgeStops[0], AluPalette.ChassisEdgeStops[AluPalette.ChassisEdgeStops.Length - 1],
                LinearGradientMode.Horizontal))
            {
                edgeBrush.WrapMode = WrapMode.TileFlipXY;
                ColorBlend blend = new ColorBlend(AluPalette.ChassisEdgeStops.Length);
                blend.Colors = AluPalette.ChassisEdgeStops;
                blend.Positions = AluPalette.ChassisEdgePositions;
                edgeBrush.InterpolationColors = blend;
                AluSurface.FillRounded(g, chassis, radius, edgeBrush);
            }

            // 5. 顶部 1px 45° 倒角镜面亮线。
            AluSurface.DrawInnerTopLight(g, content, radius - s, AluPalette.ChassisBevelTop, 1.6f * s);

            // 6. 左右细白反光边（直边段，不会碰到圆角）。
            using (SolidBrush sideBrush = new SolidBrush(AluPalette.ChassisBevelSide))
            {
                g.FillRectangle(sideBrush, content.X, content.Y + radius, 1.2f * s, content.Height - radius * 2f);
                g.FillRectangle(sideBrush, content.Right - 1.2f * s, content.Y + radius, 1.2f * s, content.Height - radius * 2f);
            }

            // 7. 底部倒角：沿圆角轮廓收暗 + 一道内侧白边。
            AluSurface.DrawInnerBottomEdge(g, content, radius - s, AluPalette.ChassisBottomRidge, 2.4f * s);
            AluSurface.DrawInnerBottomEdge(g, content, radius - 3f * s, AluPalette.ChassisBevelBottomLine, 1f * s);

            // 8. 标题栏底板。
            DrawTitleBar(g, m);

            // 9. 精密 CNC 外轮廓压线。
            RectangleF border = new RectangleF(chassis.X + 0.5f, chassis.Y + 0.5f, chassis.Width - 1f, chassis.Height - 1f);
            using (Pen pen = new Pen(AluPalette.ChassisBorder, 1f))
                AluSurface.DrawRounded(g, border, radius, pen);
        }

        /// <summary>
        /// 凹槽模块的外框（静态层）：滑块槽与状态窗共用的深色下沉面板。
        /// </summary>
        public static void DrawRecessedModule(Graphics g, AluMetrics m)
        {
            RectangleF module = m.Module;
            float s = m.Scale;

            AluSurface.FillRoundedVerticalGradient(g, module, m.ModuleRadiusPx,
                AluPalette.ModuleStops, AluPalette.TwoStopPositions);

            AluSurface.DrawInnerShadowTop(g, module, m.ModuleRadiusPx, AluPalette.ShadowStrong, 9f * s);

            AluSurface.DrawTopBand(g, module, m.ModuleRadiusPx, AluPalette.ModuleBorderTop, 1.2f * s, 0.6f * s);
            AluSurface.DrawBottomBand(g, module, m.ModuleRadiusPx, AluPalette.ModuleBorderBottom, 1.2f * s, 0.6f * s);
        }

        private static void DrawTopHighlight(Graphics g, RectangleF chassis, float radius)
        {
            // 顶部漫反射柔光：只在顶部 56% 高度内线性渐隐，避免径向高光在宽面板上形成过曝白团。
            Color[] stops =
            {
                Color.FromArgb(62, 255, 255, 255),
                Color.FromArgb(26, 255, 255, 255),
                Color.FromArgb(0, 255, 255, 255),
                Color.FromArgb(0, 255, 255, 255)
            };
            float[] positions = { 0f, 0.24f, 0.56f, 1f };

            using (GraphicsPath path = AluSurface.RoundedPath(chassis, radius))
            using (LinearGradientBrush brush = new LinearGradientBrush(chassis,
                stops[0], stops[stops.Length - 1], LinearGradientMode.Vertical))
            {
                ColorBlend blend = new ColorBlend(stops.Length);
                blend.Colors = stops;
                blend.Positions = positions;
                brush.InterpolationColors = blend;
                g.FillPath(brush, path);
            }
        }

        private static void DrawTitleBar(Graphics g, AluMetrics m)
        {
            RectangleF bar = m.TitleBar;
            float s = m.Scale;

            using (GraphicsPath path = AluSurface.TopRoundedPath(bar, m.ChassisRadiusPx - s))
            using (LinearGradientBrush brush = new LinearGradientBrush(bar,
                AluPalette.TitleBarTop, AluPalette.TitleBarBottom, LinearGradientMode.Vertical))
            {
                ColorBlend blend = new ColorBlend(AluPalette.TitleBarStops.Length);
                blend.Colors = AluPalette.TitleBarStops;
                blend.Positions = AluPalette.TitleBarPositions;
                brush.InterpolationColors = blend;
                g.FillPath(brush, path);
            }

            AluSurface.DrawInnerTopLight(g, bar, m.ChassisRadiusPx - s, AluPalette.TitleBarBevel, 1.2f * s);

            // 底部分隔线 + 线下的一道白色高光。
            using (SolidBrush borderBrush = new SolidBrush(AluPalette.TitleBarBorder))
                g.FillRectangle(borderBrush, bar.X, bar.Bottom - 1f * s, bar.Width, 1f * s);

            using (SolidBrush shadowBrush = new SolidBrush(AluPalette.TitleBarUnderline))
                g.FillRectangle(shadowBrush, bar.X, bar.Bottom, bar.Width, 1f * s);
        }
    }
}
