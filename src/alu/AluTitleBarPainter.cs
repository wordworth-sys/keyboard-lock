using System;
using System.Drawing;
using System.Drawing.Drawing2D;

namespace KeyboardLock.Alu
{
    /// <summary>
    /// 标题栏：居中蚀刻「键盘锁」与右上角嵌入式双键槽（最小化 / 收进托盘）。
    /// 左侧不再有任何型号铭牌；英文状态副标已彻底移除。
    /// </summary>
    internal static class AluTitleBarPainter
    {
        public static void DrawWindowSlot(Graphics g, AluMetrics m)
        {
            RectangleF slot = m.WinSlot;
            float s = m.Scale;

            AluSurface.FillRoundedVerticalGradient(g, slot, m.WinSlotRadiusPx,
                AluPalette.WinSlotStops, AluPalette.TwoStopPositions);
            AluSurface.DrawInnerShadowTop(g, slot, m.WinSlotRadiusPx, AluPalette.WinSlotInnerShadow, 3f * s);
            AluSurface.DrawTopBand(g, slot, m.WinSlotRadiusPx, AluPalette.WinSlotBorderTop, 1f * s, 0.5f * s);
            AluSurface.DrawBottomBand(g, slot, m.WinSlotRadiusPx, AluPalette.WinSlotBorderBottom, 1f * s, 0.5f * s);
        }

        public static void DrawTitle(Graphics g, AluMetrics m, AluFonts fonts, AluPanelState state)
        {
            string title = state == AluPanelState.Locked ? "键盘锁 · 已锁定" : "键盘锁";
            AluText.Draw(g, title, fonts.Title, AluPalette.TitleText, m.WindowTitle,
                AluTextAlign.Center, 0f, AluPalette.TitleTextShadow, 1f * m.Scale);
        }

        public static void DrawWindowKeys(Graphics g, AluMetrics m, float hoverMinimize, float hoverClose)
        {
            DrawKey(g, m, m.MinimizeButton, hoverMinimize, false);
            DrawKey(g, m, m.CloseButton, hoverClose, true);
        }

        private static void DrawKey(Graphics g, AluMetrics m, RectangleF key, float hover, bool isClose)
        {
            if (hover < 0f)
                hover = 0f;
            if (hover > 1f)
                hover = 1f;

            float radius = m.WinKeyRadiusPx;
            float s = m.Scale;

            AluSurface.DrawDropShadow(g, key, radius, AluPalette.ShadowWeak, 1f * s, 1.6f * s);

            AluSurface.FillRoundedVerticalGradient(g, key, radius,
                AluPalette.WinKeyStops, AluPalette.WinKeyPositions);

            // 悬停提亮：直接叠一层低 Alpha 白/红，避免每帧构造新的 ColorBlend 数组。
            if (hover > 0f)
            {
                Color tint = isClose ? AluPalette.CloseHoverTop : Color.White;
                int alpha = (int)Math.Round((isClose ? 238 : 30) * hover);
                if (alpha > 0)
                {
                    using (SolidBrush tintBrush = new SolidBrush(Color.FromArgb(alpha, tint.R, tint.G, tint.B)))
                        AluSurface.FillRounded(g, key, radius, tintBrush);
                }
            }

            AluSurface.DrawInnerTopLight(g, key, radius,
                isClose && hover > 0.5f ? AluPalette.CloseHoverTopLight : AluPalette.WinKeyTopLight, 1f * s);
            AluSurface.DrawInnerBottomEdge(g, key, radius,
                isClose && hover > 0.5f ? AluPalette.CloseHoverInset : AluPalette.WinKeyInset, 1.4f * s);

            Color border = isClose ? AluSurface.Blend(AluPalette.WinKeyBorder, AluPalette.CloseHoverBorder, hover) : AluPalette.WinKeyBorder;
            using (Pen pen = new Pen(border, 1f))
                AluSurface.DrawRounded(g, key, radius, pen);

            Color glyph = isClose
                ? AluSurface.Blend(AluPalette.WinGlyph, AluPalette.CloseHoverGlyph, hover)
                : AluPalette.WinGlyph;
            DrawGlyph(g, m, key, glyph, isClose);
        }

        private static void DrawGlyph(Graphics g, AluMetrics m, RectangleF key, Color color, bool isClose)
        {
            float cx = key.Left + key.Width / 2f;
            float cy = key.Top + key.Height / 2f;
            float s = m.Scale;

            using (Pen pen = new Pen(color, 1.45f * s))
            {
                pen.StartCap = LineCap.Round;
                pen.EndCap = LineCap.Round;
                pen.LineJoin = LineJoin.Round;

                if (isClose)
                {
                    float r = 2.8f * s;
                    g.DrawLine(pen, cx - r, cy - r, cx + r, cy + r);
                    g.DrawLine(pen, cx + r, cy - r, cx - r, cy + r);
                }
                else
                {
                    float r = 3.2f * s;
                    g.DrawLine(pen, cx - r, cy, cx + r, cy);
                }
            }
        }
    }
}
