using System;
using System.Drawing;

namespace KeyboardLock.Alu
{
    /// <summary>
    /// 页脚：MacBook 孤岛式 Ctrl + Alt + U 键帽与右侧蚀刻说明。
    /// 键帽不做"贴纸式"白色顶面，而是用柔和内斜面与底部收边表现微凹指腹曲面。
    /// </summary>
    internal static class AluFooterPainter
    {
        private const float MinKeycapWidth = 36f;
        private const float KeycapPadding = 18f;
        private const float WellPadding = 4f;
        private const float GroupGap = 5f;
        private const float PlusWidth = 9f;
        private const float KeycapHeight = 28f;

        public static void Draw(Graphics g, AluMetrics m, AluFonts fonts)
        {
            float s = m.Scale;
            float wellY = m.Footer.Top + (m.Footer.Height - (KeycapHeight + WellPadding) * s) / 2f;

            float ctrlWidth = KeycapWidth(g, m, fonts, "Ctrl");
            float altWidth = KeycapWidth(g, m, fonts, "Alt");
            float uWidth = KeycapWidth(g, m, fonts, "U");

            float x = m.Footer.Left;

            x = DrawKey(g, m, fonts, x, wellY, ctrlWidth, "Ctrl");
            x = DrawPlus(g, m, fonts, x, wellY);
            x = DrawKey(g, m, fonts, x, wellY, altWidth, "Alt");
            x = DrawPlus(g, m, fonts, x, wellY);
            DrawKey(g, m, fonts, x, wellY, uWidth, "U");

            AluText.Draw(g, "关闭窗口后仍在托盘运行", fonts.NoteLabel, AluPalette.EngravedNote, m.EngravedNote,
                AluTextAlign.Right, 0f, AluPalette.EngravedNoteShadow, 1f * s);
        }

        private static float KeycapWidth(Graphics g, AluMetrics m, AluFonts fonts, string label)
        {
            float textWidth = AluText.MeasureWidth(g, label, fonts.KeyLabel, 0f) / m.Scale;
            return Math.Max(MinKeycapWidth, textWidth + KeycapPadding);
        }

        private static float DrawKey(Graphics g, AluMetrics m, AluFonts fonts,
            float x, float wellTop, float keycapWidth, string label)
        {
            float s = m.Scale;
            float wellWidth = (keycapWidth + WellPadding) * s;
            float wellHeight = (KeycapHeight + WellPadding) * s;
            RectangleF well = new RectangleF(x, wellTop, wellWidth, wellHeight);

            using (SolidBrush wellBrush = new SolidBrush(AluPalette.KeyWellFill))
                AluSurface.FillRounded(g, well, m.KeyWellRadiusPx, wellBrush);

            AluSurface.DrawInnerShadowTop(g, well, m.KeyWellRadiusPx, AluPalette.KeyWellInnerShadow, 2.6f * s);
            AluSurface.DrawTopBand(g, well, m.KeyWellRadiusPx, AluPalette.KeyWellBorderTop, 1f * s, 0.5f * s);
            AluSurface.DrawBottomBand(g, well, m.KeyWellRadiusPx, AluPalette.KeyWellBorderBottom, 1f * s, 0.5f * s);

            RectangleF cap = new RectangleF(
                well.X + WellPadding / 2f * s,
                well.Y + WellPadding / 2f * s,
                keycapWidth * s,
                KeycapHeight * s);

            AluSurface.DrawDropShadow(g, cap, m.KeycapRadiusPx, Color.FromArgb(58, 0, 0, 0), 2f * s, 2.6f * s);
            AluSurface.FillRoundedVerticalGradient(g, cap, m.KeycapRadiusPx,
                AluPalette.KeycapStops, AluPalette.KeycapPositions);
            AluSurface.DrawInnerTopLight(g, cap, m.KeycapRadiusPx, AluPalette.KeycapTopLight, 1.1f * s);

            // 微凹指腹曲面：内缩 3px 的柔和暗带 + 底部一道极细反光，替代整块白色贴面。
            RectangleF dish = new RectangleF(
                cap.X + 3f * s,
                cap.Y + 2.5f * s,
                Math.Max(1f, cap.Width - 6f * s),
                Math.Max(1f, cap.Height - 6f * s));
            AluSurface.DrawInnerShadowTop(g, dish, 4f * s, Color.FromArgb(26, 15, 23, 42), 2.4f * s);
            AluSurface.DrawInnerBottomEdge(g, dish, 4f * s, Color.FromArgb(120, 255, 255, 255), 1f * s);

            AluSurface.DrawInnerBottomEdge(g, cap, m.KeycapRadiusPx, Color.FromArgb(54, 0, 0, 0), 2f * s);

            using (Pen pen = new Pen(AluPalette.KeycapBorder, 1f))
                AluSurface.DrawRounded(g, cap, m.KeycapRadiusPx, pen);

            AluText.Draw(g, label, fonts.KeyLabel, AluPalette.KeycapText, cap,
                AluTextAlign.Center, 0f, AluPalette.KeycapTextShadow, 1f * s);

            return well.Right + GroupGap * s;
        }

        private static float DrawPlus(Graphics g, AluMetrics m, AluFonts fonts,
            float x, float wellTop)
        {
            float s = m.Scale;
            RectangleF rect = new RectangleF(x, wellTop, PlusWidth * s, (KeycapHeight + WellPadding) * s);

            AluText.Draw(g, "+", fonts.KeyLabel, AluPalette.PlusSign, rect,
                AluTextAlign.Center, 0f, AluPalette.PlusSignShadow, 1f * s);

            return rect.Right + GroupGap * s;
        }
    }
}
