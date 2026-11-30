using System;
using System.Drawing;

namespace KeyboardLock.Alu
{
    /// <summary>
    /// 方案 B 面板字体集：像素单位，完全由布局缩放决定，保证 100% / 125% / 150% / 200% 等比。
    /// </summary>
    internal sealed class AluFonts : IDisposable
    {
        private const string UiFamily = "Microsoft YaHei UI";

        public readonly Font Title;         // 13px 粗体：恒定「键盘锁」
        public readonly Font DialLabel;     // 13.5px 粗体：点击锁定
        public readonly Font DialLocked;    // 15px 粗体：已锁定
        public readonly Font DialDisabled;  // 13.5px 粗体：不可用
        public readonly Font ScopeLabel;    // 10.5px 粗体：内置 / 全部 / 外接
        public readonly Font KeyLabel;      // 10.5px 粗体：Ctrl / Alt / U

        public AluFonts(float scale)
        {
            if (scale <= 0f)
                scale = 1f;

            Title = Make(UiFamily, 13f, FontStyle.Bold, scale);
            DialLabel = Make(UiFamily, 13.5f, FontStyle.Bold, scale);
            DialLocked = Make(UiFamily, 15f, FontStyle.Bold, scale);
            DialDisabled = Make(UiFamily, 13.5f, FontStyle.Bold, scale);
            ScopeLabel = Make(UiFamily, 10.5f, FontStyle.Bold, scale);
            KeyLabel = Make("Segoe UI", 10.5f, FontStyle.Bold, scale);
        }

        private static Font Make(string family, float cssPixels, FontStyle style, float scale)
        {
            return new Font(family, cssPixels * scale, style, GraphicsUnit.Pixel);
        }

        public void Dispose()
        {
            DisposeFont(Title);
            DisposeFont(DialLabel);
            DisposeFont(DialLocked);
            DisposeFont(DialDisabled);
            DisposeFont(ScopeLabel);
            DisposeFont(KeyLabel);
        }

        private static void DisposeFont(Font font)
        {
            if (font != null)
                font.Dispose();
        }
    }
}
