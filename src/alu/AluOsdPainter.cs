using System;
using System.Drawing;
using System.Drawing.Drawing2D;

namespace KeyboardLock.Alu
{
    /// <summary>顶部胶囊的数据模型：锁定态、钩子可用性、生效范围与悬停/呼吸相位。</summary>
    internal sealed class AluOsdModel
    {
        public bool Locked;
        public bool HookAvailable = true;
        public string ScopeLabel = "全部键盘";
        public bool HoverButton;
        public float LedBreath;

        public AluOsdModel()
        {
            Locked = false;
            HookAvailable = true;
            HoverButton = false;
            LedBreath = 0f;
        }
    }

    /// <summary>OSD 字体集：按 DPI 创建一次，随窗体释放，不在每帧分配。</summary>
    internal sealed class AluOsdFonts : IDisposable
    {
        private const string Family = "Microsoft YaHei UI";

        public readonly Font Main;
        public readonly Font Tag;
        public readonly Font Button;
        public readonly Font Mini;
        public readonly Font MiniButton;

        public AluOsdFonts(float scale)
        {
            if (scale <= 0f)
                scale = 1f;

            Main = new Font(Family, 13f * scale, FontStyle.Bold, GraphicsUnit.Pixel);
            Tag = new Font(Family, 10f * scale, FontStyle.Regular, GraphicsUnit.Pixel);
            Button = new Font(Family, 11f * scale, FontStyle.Bold, GraphicsUnit.Pixel);
            Mini = new Font(Family, 11.5f * scale, FontStyle.Bold, GraphicsUnit.Pixel);
            MiniButton = new Font(Family, 10f * scale, FontStyle.Bold, GraphicsUnit.Pixel);
        }

        public void Dispose()
        {
            Main.Dispose();
            Tag.Dispose();
            Button.Dispose();
            Mini.Dispose();
            MiniButton.Dispose();
        }
    }

    /// <summary>
    /// 顶部悬浮胶囊绘制：磨砂银灰阳极展开态（272×44dp）与烟熏迷你常驻态（196×34dp）。
    /// 全部圆角走抗锯齿路径 + 预乘 Alpha 位图，四角严格透明；投影只在预留的 12dp 外扩区内。
    /// </summary>
    internal static class AluOsdPainter
    {
        public const float ShadowMargin = 12f;
        public const float ScreenTopInset = 12f;
        public const float ExpandedWidth = 272f;
        public const float ExpandedHeight = 44f;
        public const float MiniWidth = 196f;
        public const float MiniHeight = 34f;

        private const float ExpandedButtonWidth = 78f;
        private const float ExpandedButtonHeight = 28f;
        private const float MiniButtonWidth = 42f;
        private const float MiniButtonHeight = 26f;

        /// <summary>
        /// 纯函数：计算分层窗口左上角的屏幕坐标（支持负坐标副屏与任意 DPI）。
        /// slideOffsetPx 为收起/滑出动画的垂直偏移（0 = 完全展开）。
        /// </summary>
        public static Point WindowOrigin(Rectangle workArea, Size bitmapSize, float scale, int slideOffsetPx)
        {
            if (scale <= 0f)
                scale = 1f;

            int x = workArea.Left + (workArea.Width - bitmapSize.Width) / 2;
            int y = workArea.Top
                + (int)Math.Round(ScreenTopInset * scale)
                - (int)Math.Round(ShadowMargin * scale)
                + slideOffsetPx;
            return new Point(x, y);
        }

        public static Size BitmapSize(bool mini, float scale)
        {
            float width = (mini ? MiniWidth : ExpandedWidth) + ShadowMargin * 2f;
            float height = (mini ? MiniHeight : ExpandedHeight) + ShadowMargin * 2f;
            return new Size((int)Math.Ceiling(width * scale), (int)Math.Ceiling(height * scale));
        }

        public static RectangleF CapsuleBounds(bool mini, float scale)
        {
            return new RectangleF(
                ShadowMargin * scale,
                ShadowMargin * scale,
                (mini ? MiniWidth : ExpandedWidth) * scale,
                (mini ? MiniHeight : ExpandedHeight) * scale);
        }

        public static RectangleF ButtonBounds(bool mini, float scale)
        {
            RectangleF capsule = CapsuleBounds(mini, scale);
            if (mini)
            {
                return new RectangleF(
                    capsule.Right - (8f + MiniButtonWidth) * scale,
                    capsule.Top + (MiniHeight - MiniButtonHeight) / 2f * scale,
                    MiniButtonWidth * scale,
                    MiniButtonHeight * scale);
            }

            return new RectangleF(
                capsule.Right - (12f + ExpandedButtonWidth) * scale,
                capsule.Top + (ExpandedHeight - ExpandedButtonHeight) / 2f * scale,
                ExpandedButtonWidth * scale,
                ExpandedButtonHeight * scale);
        }

        public static void Draw(Graphics g, bool mini, AluOsdModel model, float scale, AluOsdFonts fonts)
        {
            if (g == null || model == null || fonts == null)
                return;

            if (scale <= 0f)
                scale = 1f;

            RectangleF capsule = CapsuleBounds(mini, scale);
            float radius = capsule.Height / 2f;

            // 柔和的向下环境阴影：只落在 12dp 预留区里，不会污染四角透明像素。
            AluSurface.DrawDropShadow(g, capsule, radius, Color.FromArgb(58, 0, 0, 0),
                3f * scale, 8f * scale);

            if (mini)
                DrawMiniShell(g, capsule, radius, scale);
            else
                DrawExpandedShell(g, capsule, radius, scale);

            DrawLed(g, capsule, mini, model, scale);
            DrawTexts(g, capsule, mini, model, scale, fonts);

            if (!mini && model.HookAvailable)
                DrawExpandedButton(g, capsule, model, scale, fonts);
            if (mini)
                DrawMiniButton(g, capsule, model, scale, fonts);
        }

        private static void DrawExpandedShell(Graphics g, RectangleF capsule, float radius, float scale)
        {
            AluSurface.FillRoundedVerticalGradient(g, capsule, radius, AluPalette.OsdShellStops,
                AluPalette.TwoStopPositions);

            AluSurface.DrawInnerTopLight(g, capsule, radius, AluPalette.OsdInnerEdge, 1.6f * scale);
            AluSurface.DrawInnerBottomEdge(g, capsule, radius, Color.FromArgb(70, 255, 255, 255), 1.2f * scale);

            using (Pen pen = new Pen(AluPalette.OsdShellEdge, 1f * scale))
                AluSurface.DrawRounded(g, capsule, radius, pen);
        }

        private static void DrawMiniShell(Graphics g, RectangleF capsule, float radius, float scale)
        {
            AluSurface.FillRoundedVerticalGradient(g, capsule, radius, AluPalette.OsdMiniStops,
                AluPalette.TwoStopPositions);

            AluSurface.DrawInnerTopLight(g, capsule, radius, Color.FromArgb(52, 255, 255, 255), 1.2f * scale);
            using (Pen pen = new Pen(AluPalette.OsdMiniEdge, 1f * scale))
                AluSurface.DrawRounded(g, capsule, radius, pen);
        }

        private static void DrawLed(Graphics g, RectangleF capsule, bool mini, AluOsdModel model, float scale)
        {
            Color[] lensStops;
            Color glow;
            if (!model.HookAvailable)
            {
                lensStops = AluPalette.LedAmberStops;
                glow = AluPalette.LedLensAmberMid;
            }
            else if (model.Locked)
            {
                lensStops = AluPalette.LedRedStops;
                glow = AluPalette.LedLensRedMid;
            }
            else
            {
                lensStops = AluPalette.LedGreenStops;
                glow = AluPalette.LedLensGreenMid;
            }

            float cx = capsule.Left + (mini ? 17f : 22f) * scale;
            float cy = capsule.Top + capsule.Height / 2f;
            float bezelSize = (mini ? 13f : 16f) * scale;
            float lensSize = (mini ? 8f : 10f) * scale;

            RectangleF bezel = new RectangleF(cx - bezelSize / 2f, cy - bezelSize / 2f, bezelSize, bezelSize);
            RectangleF lens = new RectangleF(cx - lensSize / 2f, cy - lensSize / 2f, lensSize, lensSize);

            double breath = model.LedBreath < 0f ? 0.0 : (model.LedBreath > 1f ? 1.0 : model.LedBreath);
            AluSurface.DrawGlow(g, lens, glow, 0.30 + 0.30 * breath, 1.5f);

            using (SolidBrush rim = new SolidBrush(Color.FromArgb(68, 255, 255, 255)))
                g.FillEllipse(rim, bezel.X, bezel.Y + 1f * scale, bezel.Width, bezel.Height);

            AluSurface.FillRoundedVerticalGradient(g, bezel, bezel.Width / 2f,
                AluPalette.LedBezelStops, AluPalette.TwoStopPositions);
            AluSurface.DrawInnerShadowTop(g, bezel, bezel.Width / 2f, AluPalette.LedBezelInnerShadow, 2.5f * scale);

            AluSurface.FillRadialGradient(g, lens, new PointF(0.5f, 0.62f), lensStops,
                AluPalette.LedLensPositions);

            float highlightWidth = lens.Width * 0.42f;
            float highlightHeight = lens.Height * 0.26f;
            RectangleF highlight = new RectangleF(
                lens.Left + lens.Width * 0.16f,
                lens.Top + lens.Height * 0.14f,
                highlightWidth,
                highlightHeight);
            using (SolidBrush brush = new SolidBrush(AluPalette.LedHighlight))
                AluSurface.FillRounded(g, highlight, highlightHeight / 2f, brush);
        }

        private static void DrawTexts(Graphics g, RectangleF capsule, bool mini, AluOsdModel model,
            float scale, AluOsdFonts fonts)
        {
            if (mini)
            {
                string label = MiniStatusLabel(model);
                RectangleF textRect = new RectangleF(
                    capsule.Left + 30f * scale,
                    capsule.Top,
                    capsule.Width - 30f * scale - (MiniButtonWidth + 18f) * scale,
                    capsule.Height);

                AluText.Draw(g, label, fonts.Mini,
                    model.Locked ? AluPalette.OsdMiniText : AluPalette.OsdMiniSub,
                    textRect, AluTextAlign.Left, 0f, Color.Transparent, 0f);
                return;
            }

            float textLeft = capsule.Left + 38f * scale;
            float buttonReserve = model.HookAvailable ? (ExpandedButtonWidth + 26f) * scale : 14f * scale;
            float available = capsule.Right - buttonReserve - textLeft;

            string main;
            string tag;
            Color tagColor;
            if (!model.HookAvailable)
            {
                main = "钩子异常";
                tag = "请检查安全软件";
                tagColor = AluPalette.OsdTagWarn;
            }
            else if (model.Locked)
            {
                main = "已锁定";
                tag = model.ScopeLabel;
                tagColor = AluPalette.OsdTagLocked;
            }
            else
            {
                main = "未锁定";
                tag = "键盘输入已放行";
                tagColor = AluPalette.OsdTagUnlocked;
            }

            float mainWidth = AluText.MeasureWidth(g, main, fonts.Main, 0f);
            float tagWidth = AluText.MeasureWidth(g, tag, fonts.Tag, 0f) + 24f * scale;
            float tagHeight = 18f * scale;

            RectangleF mainRect = new RectangleF(textLeft, capsule.Top, mainWidth + 2f * scale, capsule.Height);
            AluText.Draw(g, main, fonts.Main, AluPalette.OsdText, mainRect,
                AluTextAlign.Left, 0f, Color.Transparent, 0f);

            float tagLeft = mainRect.Right + 7f * scale;
            if (tagLeft + tagWidth > textLeft + available)
            {
                // 极窄空间（例如 150% DPI 下的长范围标签）：让标签收缩到可用宽度内。
                tagWidth = Math.Max(24f * scale, textLeft + available - tagLeft);
            }

            RectangleF tagRect = new RectangleF(tagLeft, capsule.Top + (capsule.Height - tagHeight) / 2f,
                tagWidth, tagHeight);
            using (SolidBrush tagBrush = new SolidBrush(AluPalette.OsdTagFill))
                AluSurface.FillRounded(g, tagRect, tagHeight / 2f, tagBrush);

            RectangleF tagTextRect = new RectangleF(tagRect.Left + 12f * scale, tagRect.Top,
                Math.Max(1f, tagRect.Width - 24f * scale), tagRect.Height);
            AluText.Draw(g, tag, fonts.Tag, tagColor, tagTextRect,
                AluTextAlign.Left, 0f, Color.Transparent, 0f);
        }

        private static void DrawExpandedButton(Graphics g, RectangleF capsule, AluOsdModel model,
            float scale, AluOsdFonts fonts)
        {
            RectangleF button = ButtonBounds(false, scale);
            Color[] stops = model.HoverButton ? AluPalette.OsdButtonHoverStops : AluPalette.OsdButtonStops;

            AluSurface.DrawDropShadow(g, button, button.Height / 2f, Color.FromArgb(34, 0, 0, 0),
                1f * scale, 2f * scale);
            AluSurface.FillRoundedVerticalGradient(g, button, button.Height / 2f, stops, AluPalette.ThreeStopPositions);
            AluSurface.DrawInnerTopLight(g, button, button.Height / 2f, Color.FromArgb(230, 255, 255, 255), 1f * scale);

            using (Pen pen = new Pen(AluPalette.OsdButtonBorder, 1f * scale))
                AluSurface.DrawRounded(g, button, button.Height / 2f, pen);

            Color color = model.Locked ? AluPalette.OsdUnlockText : AluPalette.OsdButtonText;
            AluText.Draw(g, model.Locked ? "点击解锁" : "重新锁定", fonts.Button, color, button,
                AluTextAlign.Center, 0f, Color.Transparent, 0f);
        }

        private static void DrawMiniButton(Graphics g, RectangleF capsule, AluOsdModel model,
            float scale, AluOsdFonts fonts)
        {
            RectangleF button = ButtonBounds(true, scale);

            if (model.HoverButton)
            {
                using (SolidBrush brush = new SolidBrush(AluPalette.OsdMiniButtonHover))
                    AluSurface.FillRounded(g, button, button.Height / 2f, brush);
            }

            using (Pen pen = new Pen(Color.FromArgb(model.HoverButton ? 60 : 34, 255, 255, 255), 1f * scale))
                AluSurface.DrawRounded(g, button, button.Height / 2f, pen);

            AluText.Draw(g, "解锁", fonts.MiniButton, AluPalette.OsdMiniText, button,
                AluTextAlign.Center, 0f, Color.Transparent, 0f);
        }

        private static string MiniStatusLabel(AluOsdModel model)
        {
            if (!model.HookAvailable)
                return "钩子异常";

            if (!model.Locked)
                return "未锁定";

            if (model.ScopeLabel == "仅锁内置")
                return "已锁内置";
            if (model.ScopeLabel == "仅锁外接")
                return "已锁外接";
            return "已锁全部";
        }
    }
}
