using System;
using System.Drawing;
using System.Drawing.Text;

namespace KeyboardLock.Alu
{
    internal enum AluTextAlign
    {
        Left,
        Center,
        Right
    }

    /// <summary>
    /// 文字绘制：GDI+ 排版，支持 CSS 的 letter-spacing 与 text-shadow。
    ///
    /// 度量与绘制必须使用同一套 StringFormat：
    ///   · 整串绘制使用 GenericDefault 派生格式——它对中文的字形推进与 MeasureString 完全一致；
    ///   · 只有需要逐字字间距的拉丁铭文（FREE / HOLD / LOCK）才走 GenericTypographic 逐字排版。
    /// 旧实现全部用 GenericTypographic，测中文时宽度偏小，导致胶囊标签文字被挤压/截断。
    /// </summary>
    internal static class AluText
    {
        // 面板上最长的文字不到 16 个字；只在 UI 线程上绘制，暂存区按线程隔离即可。
        private const int ScratchCapacity = 64;

        [ThreadStatic] private static string[] glyphScratch;
        [ThreadStatic] private static float[] widthScratch;
        [ThreadStatic] private static StringFormat wholeFormatScratch;
        [ThreadStatic] private static StringFormat glyphFormatScratch;

        /// <summary>测量一段文字的排版宽度（含字间距）。</summary>
        public static float MeasureWidth(Graphics g, string text, Font font, float letterSpacing)
        {
            if (string.IsNullOrEmpty(text))
                return 0f;

            if (letterSpacing == 0f)
                return g.MeasureString(text, font, int.MaxValue, WholeFormat(AluTextAlign.Left)).Width;

            string[] glyphs;
            float[] widths;
            return Measure(g, text, font, letterSpacing, GlyphFormat(AluTextAlign.Left), out glyphs, out widths);
        }

        /// <summary>
        /// 在矩形里排版一段文字：垂直居中，水平按 align 对齐，可选投影。
        /// 字间距为 0 时直接整串绘制（零切分分配、零逐字测量）；非零字间距时才走逐字排版。
        /// </summary>
        public static void Draw(Graphics g, string text, Font font, Color color, RectangleF rect,
            AluTextAlign align, float letterSpacing, Color shadowColor, float shadowOffsetY)
        {
            if (string.IsNullOrEmpty(text) || font == null)
                return;

            TextRenderingHint previousHint = g.TextRenderingHint;
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;

            if (letterSpacing == 0f)
            {
                StringFormat wholeFormat = WholeFormat(align);
                using (SolidBrush brush = new SolidBrush(shadowColor.A > 0 ? shadowColor : color))
                {
                    if (shadowColor.A > 0)
                    {
                        RectangleF shadowRect = new RectangleF(rect.X, rect.Y + shadowOffsetY, rect.Width, rect.Height);
                        g.DrawString(text, font, brush, shadowRect, wholeFormat);
                        brush.Color = color;
                    }
                    g.DrawString(text, font, brush, rect, wholeFormat);
                }

                g.TextRenderingHint = previousHint;
                return;
            }

            StringFormat glyphFormat = GlyphFormat(AluTextAlign.Left);
            string[] glyphs;
            float[] widths;
            float width = Measure(g, text, font, letterSpacing, glyphFormat, out glyphs, out widths);

            float startX;
            if (align == AluTextAlign.Center)
                startX = rect.Left + (rect.Width - width) / 2f;
            else if (align == AluTextAlign.Right)
                startX = rect.Right - width;
            else
                startX = rect.Left;

            using (SolidBrush brush = new SolidBrush(shadowColor.A > 0 ? shadowColor : color))
            {
                if (shadowColor.A > 0)
                {
                    DrawRun(g, text.Length, glyphs, widths, font, brush, startX, rect.Top + shadowOffsetY, rect.Height, letterSpacing, glyphFormat);
                    brush.Color = color;
                }
                DrawRun(g, text.Length, glyphs, widths, font, brush, startX, rect.Top, rect.Height, letterSpacing, glyphFormat);
            }

            g.TextRenderingHint = previousHint;
        }

        private static void DrawRun(Graphics g, int count, string[] glyphs, float[] widths, Font font, Brush brush,
            float x, float top, float height, float letterSpacing, StringFormat format)
        {
            for (int i = 0; i < count; i++)
            {
                g.DrawString(glyphs[i], font, brush, new RectangleF(x, top, widths[i] + 1f, height), format);
                x += widths[i] + letterSpacing;
            }
        }

        /// <summary>逐字测量，结果写入暂存区并返回总宽（含字间距）。</summary>
        private static float Measure(Graphics g, string text, Font font, float letterSpacing, StringFormat format,
            out string[] glyphs, out float[] widths)
        {
            int n = text.Length;
            if (n <= ScratchCapacity)
            {
                if (glyphScratch == null)
                {
                    glyphScratch = new string[ScratchCapacity];
                    widthScratch = new float[ScratchCapacity];
                }
                glyphs = glyphScratch;
                widths = widthScratch;
            }
            else
            {
                glyphs = new string[n];
                widths = new float[n];
            }

            float total = 0f;
            for (int i = 0; i < n; i++)
            {
                string ch = text[i].ToString();
                glyphs[i] = ch;
                widths[i] = g.MeasureString(ch, font, int.MaxValue, format).Width;
                total += widths[i];
            }
            if (n > 1)
                total += letterSpacing * (n - 1);
            return total;
        }

        /// <summary>整串绘制格式：中文宽度与 MeasureString 严格一致。</summary>
        private static StringFormat WholeFormat(AluTextAlign align)
        {
            if (wholeFormatScratch == null)
            {
                wholeFormatScratch = new StringFormat();
                wholeFormatScratch.FormatFlags = StringFormatFlags.NoWrap
                    | StringFormatFlags.MeasureTrailingSpaces
                    | StringFormatFlags.NoClip;
                wholeFormatScratch.LineAlignment = StringAlignment.Center;
                wholeFormatScratch.Trimming = StringTrimming.None;
            }

            wholeFormatScratch.Alignment = ToAlignment(align);
            return wholeFormatScratch;
        }

        /// <summary>逐字排版格式：拉丁铭文的字间距精确到亚像素。</summary>
        private static StringFormat GlyphFormat(AluTextAlign align)
        {
            if (glyphFormatScratch == null)
            {
                glyphFormatScratch = new StringFormat(StringFormat.GenericTypographic);
                glyphFormatScratch.FormatFlags = StringFormatFlags.NoWrap
                    | StringFormatFlags.MeasureTrailingSpaces
                    | StringFormatFlags.NoClip;
                glyphFormatScratch.LineAlignment = StringAlignment.Center;
            }

            glyphFormatScratch.Alignment = ToAlignment(align);
            return glyphFormatScratch;
        }

        private static StringAlignment ToAlignment(AluTextAlign align)
        {
            if (align == AluTextAlign.Center)
                return StringAlignment.Center;
            if (align == AluTextAlign.Right)
                return StringAlignment.Far;
            return StringAlignment.Near;
        }
    }
}
