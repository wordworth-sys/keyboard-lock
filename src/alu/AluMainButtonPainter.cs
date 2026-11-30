using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;

namespace KeyboardLock.Alu
{
    /// <summary>
    /// 主操作键：沉在铝槽里的大键帽。悬停柔和提亮、按下下沉并收敛投影，锁定后转深宝石红阳极。
    /// 键帽本体（含投影、渐变、倒角与描边）按 DPI 预渲染为普通/锁定两张位图；动画帧只做整块拷贝、
    /// 悬停叠色与文字绘制，避免 120fps 下反复创建渐变画刷与多层投影。
    /// </summary>
    internal static class AluMainButtonPainter
    {
        /// <summary>键帽位图四周为投影预留的像素（设计稿单位）。</summary>
        public const float KeyShadowPadding = 8f;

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

        /// <summary>预渲染键帽本体（含投影与倒角，不含文字与悬停叠色）。</summary>
        public static Bitmap RenderKeyBitmap(AluMetrics m, bool locked)
        {
            float s = m.Scale;
            int padding = (int)Math.Ceiling(KeyShadowPadding * s);
            int width = (int)Math.Ceiling(m.MainButton.Width) + padding * 2;
            int height = (int)Math.Ceiling(m.MainButton.Height) + padding * 2;

            Bitmap bitmap = new Bitmap(width, height, PixelFormat.Format32bppPArgb);
            using (Graphics g = Graphics.FromImage(bitmap))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                g.CompositingQuality = CompositingQuality.Default;
                g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
                g.Clear(Color.Transparent);

                RectangleF button = new RectangleF(padding, padding,
                    m.MainButton.Width, m.MainButton.Height);

                AluSurface.DrawDropShadow(g, button, m.MainKeyRadiusPx, AluPalette.ShadowSoft,
                    3f * s, 5f * s);
                DrawFace(g, m, button, locked);
            }

            return bitmap;
        }

        /// <summary>把预渲染键帽贴到当前位置，叠加悬停提亮并绘制文字。</summary>
        public static void DrawCachedKey(Graphics g, AluMetrics m, AluFonts fonts, AluPanelState state,
            float hover, float press, Bitmap normalCache, Bitmap lockedCache)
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

            Bitmap cache = locked ? lockedCache : normalCache;
            if (cache == null)
                return;

            float s = m.Scale;
            float padding = KeyShadowPadding * s;
            RectangleF button = m.MainButton;
            if (press > 0f)
                button = new RectangleF(button.X, button.Y + 1.5f * s * press, button.Width, button.Height);

            g.DrawImageUnscaled(cache,
                (int)Math.Round(button.X - padding),
                (int)Math.Round(button.Y - padding));

            float radius = m.MainKeyRadiusPx;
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

            string label = disabled ? "键盘钩子安装失败" : (locked ? "解锁键盘" : "锁定键盘");
            Color textColor = disabled ? AluPalette.MainKeyDisabledText : (locked ? Color.White : AluPalette.MainKeyText);
            Color shadowColor = locked ? AluPalette.MainKeyLockedTextShadow : AluPalette.MainKeyTextShadow;

            AluText.Draw(g, label, fonts.MainLabel, textColor, button,
                AluTextAlign.Center, 0f, shadowColor, 1f * s);
        }

        private static void DrawFace(Graphics g, AluMetrics m, RectangleF button, bool locked)
        {
            float s = m.Scale;
            float radius = m.MainKeyRadiusPx;

            Color[] stops = locked ? AluPalette.MainKeyLockedStops : AluPalette.MainKeyStops;
            float[] positions = locked ? AluPalette.MainKeyLockedPositions : AluPalette.MainKeyPositions;

            AluSurface.FillRoundedVerticalGradient(g, button, radius, stops, positions);

            // 顶部漫反射高光：先画到与键帽等大的离屏图层，再沿圆角路径用 TextureBrush 贴入。
            // FillPath 走亚像素抗锯齿，左右圆角外不会再因矩形裁剪漏出微弱高光。
            int layerWidth = Math.Max(1, (int)Math.Ceiling(button.Width));
            int layerHeight = Math.Max(1, (int)Math.Ceiling(button.Height));
            using (Bitmap highlightLayer = new Bitmap(layerWidth, layerHeight, PixelFormat.Format32bppPArgb))
            {
                using (Graphics lg = Graphics.FromImage(highlightLayer))
                {
                    lg.SmoothingMode = SmoothingMode.AntiAlias;
                    lg.PixelOffsetMode = PixelOffsetMode.HighQuality;
                    lg.Clear(Color.Transparent);
                    AluSurface.FillRadialHighlight(
                        lg,
                        button.Width / 2f,
                        0f,
                        button.Width * (locked ? 0.9f : 0.8f),
                        button.Height,
                        locked ? AluPalette.MainKeyLockedGlow : Color.White,
                        locked ? LockedHighlightOuter : NormalHighlightOuter);
                }

                using (GraphicsPath path = AluSurface.RoundedPath(button, radius))
                using (TextureBrush brush = new TextureBrush(highlightLayer))
                {
                    brush.TranslateTransform(button.Left, button.Top);
                    g.FillPath(brush, path);
                }
            }

            AluSurface.DrawInnerTopLight(g, button, radius,
                locked ? AluPalette.MainKeyLockedTopLight : AluPalette.MainKeyTopLight, 1.4f * s);
            AluSurface.DrawInnerBottomEdge(g, button, radius,
                locked ? AluPalette.MainKeyLockedInset : AluPalette.MainKeyInset, 3.2f * s);

            using (Pen pen = new Pen(locked ? AluPalette.MainKeyLockedBorder : AluPalette.MainKeyBorder, 1f))
                AluSurface.DrawRounded(g, button, radius, pen);
        }
    }
}
