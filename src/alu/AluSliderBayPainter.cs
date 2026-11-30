using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;

namespace KeyboardLock.Alu
{
    /// <summary>
    /// 机械滑块：拉丝导轨 + FREE / HOLD 刻度（静态层）与可拖拽的象牙白金属滑块（动态层）。
    /// 滑块本体（含投影与刻槽）在 DPI 变化时预渲染成位图，120fps 动画帧只做一次整块拷贝。
    /// </summary>
    internal static class AluSliderBayPainter
    {
        /// <summary>滑块位图四周为投影预留的像素（设计稿单位）。</summary>
        public const float ThumbShadowPadding = 10f;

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

        /// <summary>把滑块（含投影、LOCK 铭牌与三条防滑槽）预渲染为一张带透明边距的位图。</summary>
        public static Bitmap RenderThumbBitmap(AluMetrics m, AluFonts fonts, bool dragging)
        {
            float s = m.Scale;
            int padding = (int)Math.Ceiling(ThumbShadowPadding * s);
            int width = (int)Math.Ceiling(m.ThumbFree.Width) + padding * 2;
            int height = (int)Math.Ceiling(m.ThumbFree.Height) + padding * 2;

            Bitmap bitmap = new Bitmap(width, height, PixelFormat.Format32bppPArgb);
            using (Graphics g = Graphics.FromImage(bitmap))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                g.CompositingQuality = CompositingQuality.Default;
                g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
                g.Clear(Color.Transparent);

                RectangleF thumb = new RectangleF(padding, padding,
                    m.ThumbFree.Width, m.ThumbFree.Height);
                DrawThumbAt(g, m, fonts, thumb, dragging);
            }

            return bitmap;
        }

        /// <summary>把预渲染滑块贴到指定 0..1 进度位置。</summary>
        public static void DrawThumbBitmap(Graphics g, Bitmap cache, AluMetrics m, float position)
        {
            if (cache == null)
                return;

            RectangleF thumb = m.ThumbRect(position);
            float padding = ThumbShadowPadding * m.Scale;
            g.DrawImageUnscaled(cache,
                (int)Math.Round(thumb.X - padding),
                (int)Math.Round(thumb.Y - padding));
        }

        private static void DrawThumbAt(Graphics g, AluMetrics m, AluFonts fonts,
            RectangleF thumb, bool dragging)
        {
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

            // LOCK 铭牌与三条防滑槽作为一个整体在滑块内居中。
            float labelWidth = AluText.MeasureWidth(g, "LOCK", fonts.ThumbLabel, 0.8f * s);
            float ridgeWidth = 2f * s;
            float ridgeGap = 3f * s;
            float ridgeHeight = 22f * s;
            float groupGap = 8f * s;
            float ridgesWidth = 3f * ridgeWidth + 2f * ridgeGap;
            float groupLeft = thumb.Left + (thumb.Width - (labelWidth + groupGap + ridgesWidth)) / 2f;

            RectangleF label = new RectangleF(groupLeft, thumb.Top, labelWidth + 2f * s, thumb.Height);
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
