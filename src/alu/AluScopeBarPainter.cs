using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;

namespace KeyboardLock.Alu
{
    /// <summary>
    /// 方案 B 三段药丸范围拨钮：外壳为铣削凹槽，内部「内置 | 全部 | 外接」均分三区。
    /// 当前实际生效范围呈物理下沉凹陷铝键 + 发光状态点；其余两段为凸起缎面银铝键。
    /// </summary>
    internal static class AluScopeBarPainter
    {
        public static void DrawShell(Graphics g, AluMetrics m)
        {
            RectangleF bar = m.ScopeBar;
            float s = m.Scale;

            AluSurface.FillRoundedVerticalGradient(g, bar, m.ScopeBarRadiusPx,
                new Color[] { AluPalette.ScopeShellTop, AluPalette.ScopeShellBottom },
                AluPalette.TwoStopPositions);

            AluSurface.DrawInnerShadowTop(g, bar, m.ScopeBarRadiusPx, AluPalette.ScopeSelectedInnerShadow, 4f * s);
            AluSurface.DrawTopBand(g, bar, m.ScopeBarRadiusPx, AluPalette.ScopeShellLip, 1f * s, 0.6f * s);
            AluSurface.DrawInnerBottomEdge(g, bar, m.ScopeBarRadiusPx, AluPalette.ScopeShellLip, 1.2f * s);

            using (Pen border = new Pen(AluPalette.ScopeShellBorder, 1f))
                AluSurface.DrawRounded(g, bar, m.ScopeBarRadiusPx, border);
        }

        /// <summary>把三段药丸的完整基础态渲染到离屏位图（无悬停、无呼吸光晕），供 120fps 帧直接拷贝。</summary>
        public static Bitmap RenderBaseBitmap(AluMetrics m, AluFonts fonts,
            LockPolicy.LockScope scope, AluPanelState state)
        {
            int width = Math.Max(1, (int)Math.Ceiling(m.ScopeBar.Width));
            int height = Math.Max(1, (int)Math.Ceiling(m.ScopeBar.Height));
            Bitmap bitmap = new Bitmap(width, height, PixelFormat.Format32bppPArgb);
            using (Graphics g = Graphics.FromImage(bitmap))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                g.CompositingQuality = CompositingQuality.Default;
                g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
                g.Clear(Color.Transparent);
                g.TranslateTransform(-m.ScopeBar.Left, -m.ScopeBar.Top);

                int selectedIndex = ScopeIndex(scope);
                for (int i = 0; i < 3; i++)
                    DrawSegment(g, m, fonts, i, i == selectedIndex, state);
                DrawDividers(g, m);
            }
            return bitmap;
        }

        /// <summary>动态叠加：未选中段悬停提亮 + 锁定态选中段呼吸圆点光晕。</summary>
        public static void DrawOverlay(Graphics g, AluMetrics m, AluFonts fonts,
            LockPolicy.LockScope scope, AluPanelState state, int hoverIndex, float ledBreath)
        {
            float s = m.Scale;
            int selectedIndex = ScopeIndex(scope);

            if (hoverIndex >= 0 && hoverIndex != selectedIndex)
            {
                RectangleF rect = m.ScopeSegmentRect(hoverIndex, 0.75f * s);
                using (SolidBrush hover = new SolidBrush(AluPalette.ScopeHoverTint))
                    AluSurface.FillRounded(g, rect, m.ScopeSegmentRadiusPx, hover);
            }

            if (selectedIndex < 0 || state != AluPanelState.Locked)
                return;

            float dotSize = 6f * s;
            RectangleF selected = m.ScopeSegmentRect(selectedIndex, 2.5f * s);
            float dotX = selected.Left + 12f * s;
            float dotY = selected.Top + (selected.Height - dotSize) / 2f;
            double breathe = ledBreath < 0f ? 0.0 : (ledBreath > 1f ? 1.0 : ledBreath);
            int glowAlpha = (int)Math.Round(70 * (0.55 + 0.45 * breathe));
            using (SolidBrush glow = new SolidBrush(Color.FromArgb(glowAlpha,
                AluPalette.ScopeDotRed.R, AluPalette.ScopeDotRed.G, AluPalette.ScopeDotRed.B)))
                g.FillEllipse(glow, dotX - 4f * s, dotY - 4f * s, dotSize + 8f * s, dotSize + 8f * s);
        }

        private static void DrawSegment(Graphics g, AluMetrics m, AluFonts fonts,
            int index, bool selected, AluPanelState state)
        {
            float s = m.Scale;
            RectangleF rect = m.ScopeSegmentRect(index, (selected ? 1.5f : 0.75f) * s);
            float radius = m.ScopeSegmentRadiusPx;

            if (selected)
            {
                AluSurface.FillRoundedVerticalGradient(g, rect, radius,
                    AluPalette.ScopeSelectedStops, AluPalette.TwoStopPositions);
                AluSurface.DrawInnerShadowTop(g, rect, radius,
                    AluPalette.ScopeSelectedInnerShadow, 5f * s);
                AluSurface.DrawTopBand(g, rect, radius, Color.FromArgb(52, 0, 0, 0), 1f * s, 0.5f * s);
                AluSurface.DrawInnerBottomEdge(g, rect, radius, AluPalette.ScopeShellLip, 1.2f * s);
            }
            else
            {
                AluSurface.FillRoundedVerticalGradient(g, rect, radius,
                    AluPalette.ScopeUnselectedStops, AluPalette.ThreeStopPositions);
                AluSurface.DrawInnerTopLight(g, rect, radius, AluPalette.ScopeShellLip, 1f * s);
                AluSurface.DrawInnerBottomEdge(g, rect, radius, Color.FromArgb(58, 0, 0, 0), 1.6f * s);
            }

            using (Pen border = new Pen(Color.FromArgb(200, AluPalette.ScopeUnselectedBorder.R,
                    AluPalette.ScopeUnselectedBorder.G, AluPalette.ScopeUnselectedBorder.B), selected ? 0.8f : 1f))
                AluSurface.DrawRounded(g, rect, radius, border);

            DrawSegmentContent(g, m, fonts, rect, index, selected, state);
        }

        private static void DrawDividers(Graphics g, AluMetrics m)
        {
            float s = m.Scale;
            using (Pen divider = new Pen(Color.FromArgb(60, 40, 46, 54), 1f * s))
            using (Pen dividerLight = new Pen(Color.FromArgb(90, 255, 255, 255), 1f * s))
            {
                for (int i = 1; i < 3; i++)
                {
                    float x = m.ScopeBar.Left + i * m.ScopeSegmentWidth;
                    g.DrawLine(divider, x, m.ScopeBar.Top + 4f * s, x, m.ScopeBar.Bottom - 4f * s);
                    g.DrawLine(dividerLight, x + 1f * s, m.ScopeBar.Top + 4f * s,
                        x + 1f * s, m.ScopeBar.Bottom - 4f * s);
                }
            }
        }

        private static void DrawSegmentContent(Graphics g, AluMetrics m, AluFonts fonts,
            RectangleF rect, int index, bool selected, AluPanelState state)
        {
            float s = m.Scale;
            RectangleF textRect = rect;

            if (selected)
            {
                float dotSize = 6f * s;
                float dotX = rect.Left + 12f * s;
                float dotY = rect.Top + (rect.Height - dotSize) / 2f;

                Color dotColor = state == AluPanelState.Locked
                    ? AluPalette.ScopeDotRed
                    : (state == AluPanelState.Unavailable ? AluPalette.RingAmber : AluPalette.ScopeDotGreen);

                using (SolidBrush dot = new SolidBrush(dotColor))
                    g.FillEllipse(dot, dotX, dotY, dotSize, dotSize);

                using (Pen dotRim = new Pen(Color.FromArgb(120, 255, 255, 255), 1f * s))
                    g.DrawEllipse(dotRim, dotX, dotY, dotSize, dotSize);

                textRect = new RectangleF(rect.Left + 22f * s, rect.Top, rect.Width - 26f * s, rect.Height);
            }

            string label = index == 0 ? "内置" : (index == 1 ? "全部" : "外接");
            Color textColor = selected ? AluPalette.ScopeTextSelected : AluPalette.ScopeTextUnselected;
            Color shadow = selected ? Color.Transparent : AluPalette.DialTextShadow;

            AluText.Draw(g, label, fonts.ScopeLabel, textColor, textRect,
                AluTextAlign.Center, 0f, shadow, 1f * s);
        }

        private static int ScopeIndex(LockPolicy.LockScope scope)
        {
            if (scope == LockPolicy.LockScope.BuiltInOnly)
                return 0;
            if (scope == LockPolicy.LockScope.ExternalOnly)
                return 2;
            return 1;
        }
    }
}
