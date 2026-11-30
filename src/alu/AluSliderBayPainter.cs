using System;
using System.Drawing;
using System.Drawing.Drawing2D;

namespace KeyboardLock.Alu
{
    /// <summary>
    /// 机械滑块：拉丝导轨 + FREE / HOLD 刻度（静态层）与可拖拽的象牙白金属滑块（动态层）。
    /// 滑块位置由 0..1 的浮点进度驱动，支持 120fps 阻尼动画与鼠标实时拖拽。
    /// </summary>
    internal static class AluSliderBayPainter
    {
        public static void DrawRail(Graphics g, AluMetrics m, AluFonts fonts)
        {
            RectangleF bay = m.SliderBay;
            float s = m.Scale;

            AluSurface.FillRoundedVerticalGradient(g, bay, m.BayRadiusPx,
                AluPalette.RailStops, AluPalette.TwoStopPositions);

            // 条纹只铺在圆角直边区间内，天然不会从四角溢出。
            float stripeLeft = bay.Left + m.BayRadiusPx;
            float stripeRight = bay.Right - m.BayRadiusPx;
            if (stripeRight > stripeLeft)
            {
                AluSurface.FillVerticalStripes(g,
                    new RectangleF(stripeLeft, bay.Top, stripeRight - stripeLeft, bay.Height),
                    AluPalette.RailStripeLight, AluPalette.RailStripeDark, 3f * s, 1f * s);

                AluSurface.DrawInnerShadowTop(g, bay, m.BayRadiusPx, AluPalette.RailInnerShadow, 5f * s);
            }

            float labelHeight = 12f * s;
            float labelY = m.Rail.Top + (m.Rail.Height - labelHeight) / 2f;
            RectangleF freeRect = new RectangleF(m.Rail.Left + 10f * s, labelY, 56f * s, labelHeight);
            RectangleF holdRect = new RectangleF(m.Rail.Right - 66f * s, labelY, 56f * s, labelHeight);

            AluText.Draw(g, "FREE", fonts.RailLabel, AluPalette.RailLabel, freeRect,
                AluTextAlign.Left, 0.8f * s, Color.Transparent, 0f);
            AluText.Draw(g, "HOLD", fonts.RailLabel, AluPalette.RailLabel, holdRect,
                AluTextAlign.Right, 0.8f * s, Color.Transparent, 0f);
        }

        public static void DrawThumb(Graphics g, AluMetrics m, AluFonts fonts, float position, bool dragging)
        {
            RectangleF thumb = m.ThumbRect(position);
            float radius = m.ThumbRadiusPx;
            float s = m.Scale;

            AluSurface.DrawDropShadow(g, thumb, radius, Color.FromArgb(82, 0, 0, 0),
                (dragging ? 3f : 2f) * s, (dragging ? 4.5f : 3.5f) * s);

            AluSurface.FillRoundedVerticalGradient(g, thumb, radius,
                AluPalette.ThumbStops, AluPalette.ThumbPositions);

            AluSurface.DrawInnerTopLight(g, thumb, radius, AluPalette.ThumbTopLight, 1.4f * s);
            AluSurface.DrawInnerBottomEdge(g, thumb, radius, AluPalette.ThumbInset, 2f * s);

            using (Pen pen = new Pen(AluPalette.ThumbBorder, 1f))
                AluSurface.DrawRounded(g, thumb, radius, pen);

            // 左侧 LOCK 铭牌与三条防滑槽作为一个整体在滑块内居中（视觉清单第 8 项）。
            float labelWidth = AluText.MeasureWidth(g, "LOCK", fonts.ThumbLabel, 0.8f * s);
            float ridgeWidth = 2f * s;
            float ridgeGap = 3f * s;
            float ridgeHeight = 22f * s;
            float groupGap = 8f * s;
            float ridgesWidth = 3f * ridgeWidth + 2f * ridgeGap;
            float groupLeft = thumb.Left + (thumb.Width - (labelWidth + groupGap + ridgesWidth)) / 2f;

            RectangleF label = new RectangleF(
                groupLeft,
                thumb.Top,
                labelWidth + 2f * s,
                thumb.Height);
            AluText.Draw(g, "LOCK", fonts.ThumbLabel, AluPalette.ThumbText, label,
                AluTextAlign.Left, 0.8f * s, AluPalette.ThumbTextShadow, 1f * s);

            float startX = groupLeft + labelWidth + groupGap;
            float y = thumb.Top + (thumb.Height - ridgeHeight) / 2f;

            using (SolidBrush ridgeBrush = new SolidBrush(AluPalette.GripRidge))
            using (SolidBrush highlightBrush = new SolidBrush(AluPalette.GripRidgeHighlight))
            {
                for (int i = 0; i < 3; i++)
                {
                    float x = startX + i * (ridgeWidth + ridgeGap);
                    g.FillRectangle(ridgeBrush, x, y, ridgeWidth, ridgeHeight);
                    g.FillRectangle(highlightBrush, x + ridgeWidth, y, 1f * s, ridgeHeight);
                }
            }
        }
    }
}
