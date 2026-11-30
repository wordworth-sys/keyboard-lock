using System;
using System.Drawing;
using System.Drawing.Drawing2D;

namespace KeyboardLock.Alu
{
    /// <summary>
    /// 状态显示窗：黑曜石玻璃面板（静态层）+ 宝石级 LED 与中文状态（动态层）。
    /// 玻璃反光改为柔和斜向镀膜渐变，不再有水平硬切线；英文副标已彻底移除。
    /// </summary>
    internal static class AluStatusPainter
    {
        private static readonly PointF LensFocus = new PointF(0.5f, 0.62f);

        // 面板内的车削灯座：比 OSD 的深色灯座更亮，才能在黑玻璃上显出银灰金属圈。
        private static readonly Color[] PanelBezelStops =
        {
            ColorTranslator.FromHtml("#C9D0D9"),
            ColorTranslator.FromHtml("#7A838F"),
            ColorTranslator.FromHtml("#363C45")
        };
        private static readonly Color[] SpecularOuter = { Color.FromArgb(0, 255, 255, 255) };

        public static void DrawGlass(Graphics g, AluMetrics m)
        {
            RectangleF window = m.StatusWindow;
            float s = m.Scale;

            AluSurface.FillRoundedVerticalGradient(g, window, m.StatusRadiusPx,
                AluPalette.StatusStops, AluPalette.TwoStopPositions);

            // 斜向玻璃镀膜反光：10% 白从左上柔和过渡到 0%，无任何截断线。
            AluSurface.FillRoundedAngleGradient(g, window, m.StatusRadiusPx,
                AluPalette.StatusGlassSpecular, AluPalette.StatusGlassSpecularEnd, 112f);

            // 玻璃左上一小块柔和车削高光，完全落在窗体内，不溢出圆角。
            AluSurface.FillRadialHighlight(g,
                window.Left + window.Width * 0.36f,
                window.Top + window.Height * 0.30f,
                window.Width * 0.30f,
                window.Height * 0.20f,
                Color.FromArgb(22, 255, 255, 255), SpecularOuter);

            AluSurface.DrawInnerShadowTop(g, window, m.StatusRadiusPx, AluPalette.ShadowStrong, 6f * s);
            AluSurface.DrawInnerTopLight(g, window, m.StatusRadiusPx, Color.FromArgb(48, 255, 255, 255), 1f * s);

            using (Pen pen = new Pen(AluPalette.StatusBorder, 1f))
                AluSurface.DrawRounded(g, window, m.StatusRadiusPx, pen);

            DrawBezel(g, m);
        }

        /// <summary>车削金属灯座（静态与动态各画一次：动态层先铺光晕，再用灯座盖住内圈）。</summary>
        public static void DrawBezel(Graphics g, AluMetrics m)
        {
            RectangleF bezel = m.LedBezel;
            float radius = bezel.Width / 2f;
            float s = m.Scale;

            // 外侧 1px 深色压线，把银灰灯座从玻璃里"挖"出来。
            using (Pen outline = new Pen(Color.FromArgb(150, 0, 0, 0), 1f))
                g.DrawEllipse(outline, bezel.Left + 0.5f, bezel.Top + 0.5f, bezel.Width - 1f, bezel.Height - 1f);

            AluSurface.FillRoundedVerticalGradient(g, bezel, radius, PanelBezelStops,
                AluPalette.LedLensPositions);
            AluSurface.DrawInnerShadowTop(g, bezel, radius, AluPalette.LedBezelInnerShadow, 2.5f * s);

            // 金属灯座上沿的一圈受光弧线（左上 120°），让灯座呈车削圆环而非平涂圆片。
            using (Pen rim = new Pen(Color.FromArgb(150, 255, 255, 255), 1f))
            {
                rim.StartCap = LineCap.Round;
                rim.EndCap = LineCap.Round;
                g.DrawArc(rim, bezel.Left + 1.2f * s, bezel.Top + 1f * s,
                    bezel.Width - 2.4f * s, bezel.Height - 2.2f * s, 190f, 120f);
            }

            // 下沿受光弧线。
            using (Pen rim = new Pen(AluPalette.LedBezelHighlight, 1f))
            {
                rim.StartCap = LineCap.Round;
                rim.EndCap = LineCap.Round;
                g.DrawArc(rim, bezel.Left + 0.5f, bezel.Top + 0.5f,
                    bezel.Width - 1f, bezel.Height - 1f, 18f, 144f);
            }
        }

        public static void DrawContent(Graphics g, AluMetrics m, AluFonts fonts, AluPanelState state,
            LockPolicy.LockScope scope, float breath)
        {
            if (breath < 0f)
                breath = 0f;
            if (breath > 1f)
                breath = 1f;

            Color[] lensStops;
            Color glow;
            if (state == AluPanelState.Locked)
            {
                lensStops = AluPalette.LedRedStops;
                glow = AluPalette.LedLensRedMid;
            }
            else if (state == AluPanelState.Unavailable)
            {
                lensStops = AluPalette.LedAmberStops;
                glow = AluPalette.LedLensAmberMid;
            }
            else
            {
                lensStops = AluPalette.LedGreenStops;
                glow = AluPalette.LedLensGreenMid;
            }

            // 先铺柔光，再用金属灯座盖住内圈：光只从灯座外沿自然溢出，不会把银灰灯座染成暗红色。
            double glowAlpha = state == AluPanelState.Locked ? 0.40 + 0.18 * breath : 0.28;
            AluSurface.DrawGlow(g, m.LedLens, glow, glowAlpha, 1.5f);
            DrawBezel(g, m);

            AluSurface.FillRadialGradient(g, m.LedLens, LensFocus, lensStops, AluPalette.LedLensPositions);

            using (Pen edge = new Pen(Color.FromArgb(120, 0, 0, 0), 1f))
                g.DrawEllipse(edge, m.LedLens.Left + 0.5f, m.LedLens.Top + 0.5f, m.LedLens.Width - 1f, m.LedLens.Height - 1f);

            // 偏心高光核：一颗柔光椭圆 + 一颗极小镜面点。
            RectangleF highlight = new RectangleF(
                m.LedLens.Left + 2.6f * m.Scale,
                m.LedLens.Top + 1.5f * m.Scale,
                3.6f * m.Scale,
                2.1f * m.Scale);
            using (SolidBrush brush = new SolidBrush(Color.FromArgb(215, 255, 255, 255)))
                AluSurface.FillRounded(g, highlight, highlight.Height / 2f, brush);

            float dotSize = 1.3f * m.Scale;
            using (SolidBrush dot = new SolidBrush(Color.FromArgb(245, 255, 255, 255)))
                g.FillEllipse(dot, m.LedLens.Left + 2.2f * m.Scale, m.LedLens.Top + 1.2f * m.Scale, dotSize, dotSize);

            DrawTexts(g, m, fonts, state, scope);
        }

        private static void DrawTexts(Graphics g, AluMetrics m, AluFonts fonts,
            AluPanelState state, LockPolicy.LockScope scope)
        {
            string main;
            string sub;
            Color subColor;

            if (state == AluPanelState.Locked)
            {
                main = "已锁定";
                sub = ScopeDescription(scope);
                subColor = AluPalette.StatusSubLocked;
            }
            else if (state == AluPanelState.Unavailable)
            {
                main = "不可用";
                sub = "请检查安全软件";
                subColor = AluPalette.StatusSubWarn;
            }
            else
            {
                main = "未锁定";
                sub = "键盘输入已放行";
                subColor = AluPalette.StatusSubUnlocked;
            }

            AluText.Draw(g, main, fonts.StatusCn, AluPalette.StatusText, m.StatusTextCn,
                AluTextAlign.Left, 0f, Color.Transparent, 0f);

            AluText.Draw(g, sub, fonts.StatusSub, subColor, m.StatusTextSub,
                AluTextAlign.Left, 0f, Color.Transparent, 0f);
        }

        private static string ScopeDescription(LockPolicy.LockScope scope)
        {
            if (scope == LockPolicy.LockScope.BuiltInOnly)
                return "仅锁内置键盘";
            if (scope == LockPolicy.LockScope.ExternalOnly)
                return "仅锁外接键盘";
            return "锁定全部键盘";
        }
    }
}
