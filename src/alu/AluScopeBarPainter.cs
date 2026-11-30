using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;

namespace KeyboardLock.Alu
{
    /// <summary>
    /// 方案 B 三段一体药丸范围拨钮：外壳为铣削凹槽，内部「内置 | 全部 | 外接」共享一根完整药丸胶囊条
    /// （左段左圆角、中段直角、右段右圆角，中间仅 1px 精密竖缝相接）。
    /// 当前实际生效范围呈物理下沉凹陷铝键 + 柔和发光状态点；其余两段为凸起缎面银铝键。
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

        /// <summary>把三段一体药丸的基础态渲染到离屏位图，供 120fps 帧直接拷贝。</summary>
        public static Bitmap RenderBaseBitmap(AluMetrics m, AluFonts fonts,
            LockPolicy.LockScope scope, AluPanelState state, bool perDeviceSupported)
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

                RectangleF track = TrackRect(m);
                float radius = track.Height / 2f;
                // 免驱动时实际范围恒为「全部」，选中态固定落在中段，左右呈禁用外观。
                int selectedIndex = perDeviceSupported ? ScopeIndex(scope) : 1;

                for (int i = 0; i < 3; i++)
                    DrawSegment(g, m, fonts, track, radius, i, i == selectedIndex, state, perDeviceSupported);

                DrawDividers(g, track, m.Scale);

                using (Pen outer = new Pen(Color.FromArgb(215, AluPalette.ScopeUnselectedBorder.R,
                        AluPalette.ScopeUnselectedBorder.G, AluPalette.ScopeUnselectedBorder.B), 1f))
                    AluSurface.DrawRounded(g, track, radius, outer);
            }
            return bitmap;
        }

        /// <summary>动态叠加：未选中段悬停提亮 + 锁定态选中段柔和呼吸光晕。</summary>
        public static void DrawOverlay(Graphics g, AluMetrics m, AluFonts fonts,
            LockPolicy.LockScope scope, AluPanelState state, int hoverIndex, float ledBreath,
            bool perDeviceSupported)
        {
            float s = m.Scale;
            RectangleF track = TrackRect(m);
            float radius = track.Height / 2f;
            int selectedIndex = perDeviceSupported ? ScopeIndex(scope) : 1;

            if (hoverIndex >= 0 && hoverIndex <= 2 && hoverIndex != selectedIndex)
            {
                RectangleF hoverRect = SegmentRect(track, hoverIndex);
                bool hoverDisabled = !perDeviceSupported && hoverIndex != 1;
                using (SolidBrush hover = new SolidBrush(hoverDisabled
                    ? AluPalette.ScopeHoverTintDisabled
                    : AluPalette.ScopeHoverTint))
                using (GraphicsPath path = SegmentPath(hoverRect, radius, hoverIndex))
                    g.FillPath(hover, path);
            }

            if (selectedIndex < 0 || state != AluPanelState.Locked)
                return;

            RectangleF segRect = SegmentRect(track, selectedIndex);
            string label = SegmentLabel(selectedIndex);
            RectangleF dotRect;
            RectangleF textRect;
            ComputeSelectedLayout(g, fonts, segRect, label, s, out dotRect, out textRect);

            double breathe = ledBreath < 0f ? 0.0 : (ledBreath > 1f ? 1.0 : ledBreath);
            double maxAlpha = 0.24 + 0.34 * breathe;
            AluSurface.DrawGlow(g, dotRect, AluPalette.ScopeDotRed, maxAlpha, 1.35f);
            DrawDotCore(g, dotRect, AluPalette.ScopeDotRed, s);
        }

        private static RectangleF TrackRect(AluMetrics m)
        {
            float inset = 2f * m.Scale;
            return new RectangleF(
                m.ScopeBar.Left + inset,
                m.ScopeBar.Top + inset,
                Math.Max(3f, m.ScopeBar.Width - inset * 2f),
                Math.Max(2f, m.ScopeBar.Height - inset * 2f));
        }

        private static RectangleF SegmentRect(RectangleF track, int index)
        {
            float segW = track.Width / 3f;
            float left = track.Left + index * segW;
            float right = index == 2 ? track.Right : track.Left + (index + 1) * segW;
            return new RectangleF(left, track.Top, Math.Max(1f, right - left), track.Height);
        }

        private static GraphicsPath SegmentPath(RectangleF rect, float radius, int index)
        {
            if (index == 0)
                return AluSurface.LeftRoundedPath(rect, radius);
            if (index == 2)
                return AluSurface.RightRoundedPath(rect, radius);

            GraphicsPath middle = new GraphicsPath();
            middle.AddRectangle(rect);
            return middle;
        }

        private static void DrawSegment(Graphics g, AluMetrics m, AluFonts fonts,
            RectangleF track, float radius, int index, bool selected, AluPanelState state,
            bool perDeviceSupported)
        {
            float s = m.Scale;
            RectangleF rect = SegmentRect(track, index);
            bool disabled = !perDeviceSupported && index != 1;

            using (GraphicsPath segPath = SegmentPath(rect, radius, index))
            {
                Color[] stops = selected
                    ? AluPalette.ScopeSelectedStops
                    : (disabled ? AluPalette.ScopeDisabledStops : AluPalette.ScopeUnselectedStops);
                float[] pos = selected
                    ? AluPalette.TwoStopPositions
                    : AluPalette.ThreeStopPositions;
                using (LinearGradientBrush brush = new LinearGradientBrush(
                    rect, stops[0], stops[stops.Length - 1], LinearGradientMode.Vertical))
                {
                    brush.WrapMode = WrapMode.TileFlipXY;
                    if (stops.Length > 2)
                    {
                        ColorBlend blend = new ColorBlend(stops.Length);
                        blend.Colors = stops;
                        blend.Positions = pos;
                        brush.InterpolationColors = blend;
                    }
                    g.FillPath(brush, segPath);
                }
            }

            if (selected)
                DrawSelectedBevels(g, rect, radius, index, s);
            else if (disabled)
            {
                // 下沉而不是凸起：禁用段没有可按下的高光边缘，视觉上退回凹槽内部。
                AluSurface.DrawInnerShadowTop(g, rect, radius, Color.FromArgb(52, 23, 32, 44), 3f * s);
                DrawDisabledBevels(g, rect, radius, index, s);
            }
            else
                DrawUnselectedBevels(g, rect, radius, index, s);

            DrawSegmentContent(g, fonts, rect, index, selected, disabled, state, s);
        }

        private static void DrawSelectedBevels(Graphics g, RectangleF rect, float radius, int index, float s)
        {
            using (Pen topShadow = new Pen(AluPalette.ScopeSelectedInnerShadow, 2.4f * s))
            using (Pen topLine = new Pen(Color.FromArgb(62, 0, 0, 0), 1f * s))
            using (Pen bottomCatch = new Pen(AluPalette.ScopeShellLip, 1.1f * s))
            {
                topShadow.StartCap = LineCap.Round;
                topShadow.EndCap = LineCap.Round;
                bottomCatch.StartCap = LineCap.Round;
                bottomCatch.EndCap = LineCap.Round;

                if (index == 0)
                {
                    using (GraphicsPath tp = AluSurface.LeftTopArcPath(rect, radius, 1.3f * s))
                        g.DrawPath(topShadow, tp);
                    using (GraphicsPath tl = AluSurface.LeftTopArcPath(rect, radius, 0.5f * s))
                        g.DrawPath(topLine, tl);
                    using (GraphicsPath bp = AluSurface.LeftBottomArcPath(rect, radius, 0.8f * s))
                        g.DrawPath(bottomCatch, bp);
                    using (LinearGradientBrush rightRecess = new LinearGradientBrush(
                        new RectangleF(rect.Right - 4f * s, rect.Y, 4f * s, rect.Height),
                        Color.FromArgb(0, 15, 23, 42), Color.FromArgb(38, 15, 23, 42), LinearGradientMode.Horizontal))
                        g.FillRectangle(rightRecess, rect.Right - 4f * s, rect.Y + 1f * s, 4f * s, rect.Height - 2f * s);
                }
                else if (index == 2)
                {
                    using (GraphicsPath tp = AluSurface.RightTopArcPath(rect, radius, 1.3f * s))
                        g.DrawPath(topShadow, tp);
                    using (GraphicsPath tl = AluSurface.RightTopArcPath(rect, radius, 0.5f * s))
                        g.DrawPath(topLine, tl);
                    using (GraphicsPath bp = AluSurface.RightBottomArcPath(rect, radius, 0.8f * s))
                        g.DrawPath(bottomCatch, bp);
                    using (LinearGradientBrush leftRecess = new LinearGradientBrush(
                        new RectangleF(rect.Left, rect.Y, 4f * s, rect.Height),
                        Color.FromArgb(38, 15, 23, 42), Color.FromArgb(0, 15, 23, 42), LinearGradientMode.Horizontal))
                        g.FillRectangle(leftRecess, rect.Left, rect.Y + 1f * s, 4f * s, rect.Height - 2f * s);
                }
                else
                {
                    using (LinearGradientBrush topGrad = new LinearGradientBrush(
                        new RectangleF(rect.Left, rect.Y, rect.Width, 4.5f * s),
                        Color.FromArgb(72, 15, 23, 42), Color.FromArgb(0, 15, 23, 42), LinearGradientMode.Vertical))
                        g.FillRectangle(topGrad, rect.Left, rect.Y, rect.Width, 4.5f * s);
                    g.DrawLine(topLine, rect.Left, rect.Y + 0.5f * s, rect.Right, rect.Y + 0.5f * s);
                    g.DrawLine(bottomCatch, rect.Left, rect.Bottom - 0.8f * s, rect.Right, rect.Bottom - 0.8f * s);
                    using (LinearGradientBrush leftRecess = new LinearGradientBrush(
                        new RectangleF(rect.Left, rect.Y, 3.5f * s, rect.Height),
                        Color.FromArgb(34, 15, 23, 42), Color.FromArgb(0, 15, 23, 42), LinearGradientMode.Horizontal))
                        g.FillRectangle(leftRecess, rect.Left, rect.Y + 1f * s, 3.5f * s, rect.Height - 2f * s);
                    using (LinearGradientBrush rightRecess = new LinearGradientBrush(
                        new RectangleF(rect.Right - 3.5f * s, rect.Y, 3.5f * s, rect.Height),
                        Color.FromArgb(0, 15, 23, 42), Color.FromArgb(34, 15, 23, 42), LinearGradientMode.Horizontal))
                        g.FillRectangle(rightRecess, rect.Right - 3.5f * s, rect.Y + 1f * s, 3.5f * s, rect.Height - 2f * s);
                }
            }
        }

        private static void DrawUnselectedBevels(Graphics g, RectangleF rect, float radius, int index, float s)
        {
            using (Pen topLight = new Pen(AluPalette.ScopeShellLip, 1.1f * s))
            using (Pen botDark = new Pen(Color.FromArgb(52, 0, 0, 0), 1.5f * s))
            {
                topLight.StartCap = LineCap.Round;
                topLight.EndCap = LineCap.Round;
                botDark.StartCap = LineCap.Round;
                botDark.EndCap = LineCap.Round;

                if (index == 0)
                {
                    using (GraphicsPath tp = AluSurface.LeftTopArcPath(rect, radius, 0.8f * s))
                        g.DrawPath(topLight, tp);
                    using (GraphicsPath bp = AluSurface.LeftBottomArcPath(rect, radius, 0.9f * s))
                        g.DrawPath(botDark, bp);
                }
                else if (index == 2)
                {
                    using (GraphicsPath tp = AluSurface.RightTopArcPath(rect, radius, 0.8f * s))
                        g.DrawPath(topLight, tp);
                    using (GraphicsPath bp = AluSurface.RightBottomArcPath(rect, radius, 0.9f * s))
                        g.DrawPath(botDark, bp);
                }
                else
                {
                    g.DrawLine(topLight, rect.Left, rect.Y + 0.8f * s, rect.Right, rect.Y + 0.8f * s);
                    g.DrawLine(botDark, rect.Left, rect.Bottom - 0.9f * s, rect.Right, rect.Bottom - 0.9f * s);
                }
            }
        }

        /// <summary>禁用段：只留极浅的顶缘与柔和底影，避免看起来仍可按下的高对比凸起。</summary>
        private static void DrawDisabledBevels(Graphics g, RectangleF rect, float radius, int index, float s)
        {
            using (Pen topLight = new Pen(AluPalette.ScopeDisabledShadow, 0.9f * s))
            using (Pen botSoft = new Pen(Color.FromArgb(20, 0, 0, 0), 1f * s))
            {
                topLight.StartCap = LineCap.Round;
                topLight.EndCap = LineCap.Round;
                botSoft.StartCap = LineCap.Round;
                botSoft.EndCap = LineCap.Round;

                if (index == 0)
                {
                    using (GraphicsPath tp = AluSurface.LeftTopArcPath(rect, radius, 0.8f * s))
                        g.DrawPath(topLight, tp);
                    using (GraphicsPath bp = AluSurface.LeftBottomArcPath(rect, radius, 0.9f * s))
                        g.DrawPath(botSoft, bp);
                }
                else
                {
                    using (GraphicsPath tp = AluSurface.RightTopArcPath(rect, radius, 0.8f * s))
                        g.DrawPath(topLight, tp);
                    using (GraphicsPath bp = AluSurface.RightBottomArcPath(rect, radius, 0.9f * s))
                        g.DrawPath(botSoft, bp);
                }
            }
        }

        private static void DrawDividers(Graphics g, RectangleF track, float s)
        {
            float segW = track.Width / 3f;
            using (SolidBrush dark = new SolidBrush(Color.FromArgb(160, 82, 90, 102)))
            using (SolidBrush light = new SolidBrush(Color.FromArgb(145, 255, 255, 255)))
            {
                for (int i = 1; i < 3; i++)
                {
                    float x = track.Left + i * segW;
                    g.FillRectangle(dark, x - 0.5f * s, track.Top + 1f * s, 1f * s, track.Height - 2f * s);
                    g.FillRectangle(light, x + 0.5f * s, track.Top + 1f * s, 1f * s, track.Height - 2f * s);
                }
            }
        }

        private static void DrawSegmentContent(Graphics g, AluFonts fonts,
            RectangleF rect, int index, bool selected, bool disabled, AluPanelState state, float s)
        {
            string label = SegmentLabel(index);
            RectangleF textRect = rect;

            if (selected)
            {
                RectangleF dotRect;
                ComputeSelectedLayout(g, fonts, rect, label, s, out dotRect, out textRect);

                Color dotColor = state == AluPanelState.Locked
                    ? AluPalette.ScopeDotRed
                    : (state == AluPanelState.Unavailable ? AluPalette.RingAmber : AluPalette.ScopeDotGreen);

                AluSurface.DrawGlow(g, dotRect, dotColor, 0.44, 1.25f);
                DrawDotCore(g, dotRect, dotColor, s);
            }
            else if (disabled)
            {
                // 前置「不可用」圆形斜杠标记：与可切换的凸起缎面键形成一眼可辨的差别。
                float glyphSize = 8.4f * s;
                float glyphGap = 4.6f * s;
                float labelW = AluText.MeasureWidth(g, label, fonts.ScopeLabel, 0f);
                float groupW = glyphSize + glyphGap + labelW;
                float left = rect.Left + (rect.Width - groupW) / 2f;
                RectangleF glyphRect = new RectangleF(left, rect.Top + (rect.Height - glyphSize) / 2f,
                    glyphSize, glyphSize);
                DrawUnavailableGlyph(g, glyphRect, s);
                textRect = new RectangleF(glyphRect.Right + glyphGap, rect.Top, labelW + 2f * s, rect.Height);
            }

            Color textColor = selected
                ? AluPalette.ScopeTextSelected
                : (disabled ? AluPalette.ScopeTextDisabled : AluPalette.ScopeTextUnselected);
            Color shadow = selected
                ? Color.FromArgb(200, 255, 255, 255)
                : (disabled ? AluPalette.ScopeDisabledShadow : AluPalette.DialTextShadow);

            AluText.Draw(g, label, fonts.ScopeLabel, textColor, textRect,
                (selected || disabled) ? AluTextAlign.Left : AluTextAlign.Center, 0f, shadow, 1f * s);
        }

        /// <summary>禁用段的小圆斜杠标记：柔和、低对比，不抢「全部」选中态的视觉重心。</summary>
        private static void DrawUnavailableGlyph(Graphics g, RectangleF rect, float s)
        {
            using (Pen pen = new Pen(AluPalette.ScopeDisabledGlyph, 1.15f * s))
            {
                g.DrawEllipse(pen, rect);
                float inset = rect.Width * 0.24f;
                g.DrawLine(pen,
                    rect.Left + inset, rect.Bottom - inset,
                    rect.Right - inset, rect.Top + inset);
            }
        }

        private static void DrawDotCore(Graphics g, RectangleF dotRect, Color dotColor, float s)
        {
            using (SolidBrush dot = new SolidBrush(dotColor))
                g.FillEllipse(dot, dotRect);

            float specSize = Math.Max(1.2f, dotRect.Width * 0.30f);
            using (SolidBrush spec = new SolidBrush(Color.FromArgb(205, 255, 255, 255)))
                g.FillEllipse(spec, dotRect.Left + dotRect.Width * 0.20f,
                    dotRect.Top + dotRect.Height * 0.18f, specSize, specSize * 0.78f);

            using (Pen dotRim = new Pen(Color.FromArgb(120, 255, 255, 255), 0.75f * s))
                g.DrawEllipse(dotRim, dotRect);
        }

        private static void ComputeSelectedLayout(Graphics g, AluFonts fonts, RectangleF rect,
            string label, float s, out RectangleF dotRect, out RectangleF textRect)
        {
            float dotSize = 6.2f * s;
            float dotGap = 5.5f * s;
            float labelW = AluText.MeasureWidth(g, label, fonts.ScopeLabel, 0f);
            float groupW = dotSize + dotGap + labelW;
            float left = rect.Left + (rect.Width - groupW) / 2f;

            dotRect = new RectangleF(left, rect.Top + (rect.Height - dotSize) / 2f, dotSize, dotSize);
            textRect = new RectangleF(dotRect.Right + dotGap, rect.Top, labelW + 2f * s, rect.Height);
        }

        private static string SegmentLabel(int index)
        {
            if (index == 0)
                return "内置";
            if (index == 2)
                return "外接";
            return "全部";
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
