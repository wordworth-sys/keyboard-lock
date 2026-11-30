using System;
using System.Drawing;
using System.Drawing.Drawing2D;

namespace KeyboardLock.Alu
{
    /// <summary>
    /// 主操作键：沉在铝槽里的大键帽。悬停柔和提亮、按下下沉并收敛投影，锁定后转深宝石红阳极。
    /// </summary>
    internal static class AluMainButtonPainter
    {
        private static readonly Color[] NormalHighlightOuter = { Color.FromArgb(0, 255, 255, 255) };
        private static readonly Color[] LockedHighlightOuter =
        {
            Color.FromArgb(0, AluPalette.MainKeyLockedGlow.R, AluPalette.MainKeyLockedGlow.G, AluPalette.MainKeyLockedGlow.B)
        };

        public static void DrawSlot(Graphics g, AluMetrics m)
        {
            RectangleF slot = m.MainSlot;
            float s = m.Scale;

            AluSurface.FillRoundedVerticalGradient(g, slot, m.MainSlotRadiusPx,
                AluPalette.MainSlotStops, AluPalette.TwoStopPositions);
            AluSurface.DrawInnerShadowTop(g, slot, m.MainSlotRadiusPx, AluPalette.ShadowMedium, 4.5f * s);
            AluSurface.DrawTopBand(g, slot, m.MainSlotRadiusPx, AluPalette.MainSlotBorderTop, 1f * s, 0.5f * s);
            AluSurface.DrawBottomBand(g, slot, m.MainSlotRadiusPx, AluPalette.MainSlotBorderBottom, 1.2f * s, 0.5f * s);
        }

        public static void DrawKey(Graphics g, AluMetrics m, AluFonts fonts, AluPanelState state,
            float hover, float press)
        {
            if (hover < 0f)
                hover = 0f;
            if (hover > 1f)
                hover = 1f;
            if (press < 0f)
                press = 0f;
            if (press > 1f)
                press = 1f;

            bool locked = state == AluPanelState.Locked;
            bool disabled = state == AluPanelState.Unavailable;
            if (disabled)
            {
                hover = 0f;
                press = 0f;
            }

            float s = m.Scale;
            RectangleF button = m.MainButton;
            if (press > 0f)
                button = new RectangleF(button.X, button.Y + 1.5f * s * press, button.Width, button.Height);

            float radius = m.MainKeyRadiusPx;

            // 按下时投影收敛、悬停时略微扩散。
            float shadowOffset = 3f * s - 1.5f * s * press;
            float shadowSpread = 5f * s - 1.5f * s * press + 0.8f * s * hover;
            if (shadowOffset > 0.2f)
                AluSurface.DrawDropShadow(g, button, radius, AluPalette.ShadowSoft, shadowOffset, shadowSpread);

            Color[] stops = locked ? AluPalette.MainKeyLockedStops : AluPalette.MainKeyStops;
            float[] positions = locked ? AluPalette.MainKeyLockedPositions : AluPalette.MainKeyPositions;

            AluSurface.FillRoundedVerticalGradient(g, button, radius, stops, positions);

            // 顶部漫反射高光：椭圆上半截用矩形裁剪挡在键帽顶边内（直边，圆角不受影响）。
            GraphicsState stateSaved = g.Save();
            try
            {
                g.SetClip(new RectangleF(button.X, button.Y, button.Width, button.Height), CombineMode.Intersect);
                AluSurface.FillRadialHighlight(
                    g,
                    button.Left + button.Width / 2f,
                    button.Top,
                    button.Width * (locked ? 0.9f : 0.8f),
                    button.Height,
                    locked ? AluPalette.MainKeyLockedGlow : Color.White,
                    locked ? LockedHighlightOuter : NormalHighlightOuter);
            }
            finally
            {
                g.Restore(stateSaved);
            }

            if (hover > 0f && !disabled)
            {
                Color tint = locked ? AluPalette.MainKeyLockedGlow : Color.White;
                int alpha = (int)Math.Round((locked ? 34 : 16) * hover);
                if (alpha > 0)
                {
                    using (SolidBrush tintBrush = new SolidBrush(Color.FromArgb(alpha, tint.R, tint.G, tint.B)))
                        AluSurface.FillRounded(g, button, radius, tintBrush);
                }
            }

            AluSurface.DrawInnerTopLight(g, button, radius,
                locked ? AluPalette.MainKeyLockedTopLight : AluPalette.MainKeyTopLight, 1.4f * s);
            AluSurface.DrawInnerBottomEdge(g, button, radius,
                locked ? AluPalette.MainKeyLockedInset : AluPalette.MainKeyInset, 3.2f * s);

            using (Pen pen = new Pen(locked ? AluPalette.MainKeyLockedBorder : AluPalette.MainKeyBorder, 1f))
                AluSurface.DrawRounded(g, button, radius, pen);

            string label = disabled ? "键盘钩子安装失败" : (locked ? "解锁键盘" : "锁定键盘");
            Color textColor = disabled ? AluPalette.MainKeyDisabledText : (locked ? Color.White : AluPalette.MainKeyText);
            Color shadowColor = locked ? AluPalette.MainKeyLockedTextShadow : AluPalette.MainKeyTextShadow;

            AluText.Draw(g, label, fonts.MainLabel, textColor, button,
                AluTextAlign.Center, 0f, shadowColor, 1f * s);
        }
    }
}
