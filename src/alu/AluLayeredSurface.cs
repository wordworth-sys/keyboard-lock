using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace KeyboardLock.Alu
{
    /// <summary>
    /// 分层窗口绘制表面：复用一张 32bpp 预乘 Alpha 位图与一个内存 DC，
    /// 每帧只创建/删除一次 HBITMAP（GetHbitmap → SelectObject → UpdateLayeredWindow → DeleteObject），
    /// 不会每帧泄漏 GDI 句柄，也没有每帧托管大对象分配。
    /// </summary>
    internal sealed class AluLayeredSurface : IDisposable
    {
        private const byte AC_SRC_OVER = 0x00;
        private const byte AC_SRC_ALPHA = 0x01;
        private const uint ULW_ALPHA = 0x02;

        [StructLayout(LayoutKind.Sequential)]
        private struct POINT
        {
            public int X;
            public int Y;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct SIZE
        {
            public int Width;
            public int Height;
        }

        [StructLayout(LayoutKind.Sequential, Pack = 1)]
        private struct BLENDFUNCTION
        {
            public byte BlendOp;
            public byte BlendFlags;
            public byte SourceConstantAlpha;
            public byte AlphaFormat;
        }

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool UpdateLayeredWindow(IntPtr hwnd, IntPtr hdcDst,
            ref POINT pptDst, ref SIZE psize, IntPtr hdcSrc, ref POINT pptSrc,
            uint crKey, ref BLENDFUNCTION pblend, uint dwFlags);

        [DllImport("user32.dll")]
        private static extern IntPtr GetDC(IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern int ReleaseDC(IntPtr hWnd, IntPtr hDC);

        [DllImport("gdi32.dll")]
        private static extern IntPtr CreateCompatibleDC(IntPtr hdc);

        [DllImport("gdi32.dll")]
        private static extern bool DeleteDC(IntPtr hdc);

        [DllImport("gdi32.dll")]
        private static extern IntPtr SelectObject(IntPtr hdc, IntPtr hObject);

        [DllImport("gdi32.dll")]
        private static extern bool DeleteObject(IntPtr hObject);

        private Bitmap bitmap;
        private Graphics graphics;
        private IntPtr memoryDc;
        private int width;
        private int height;
        private bool disposed;

        public Size Size
        {
            get { return new Size(width, height); }
        }

        /// <summary>当前帧的绘制画布（已设置抗锯齿）。</summary>
        public Graphics Graphics
        {
            get { return graphics; }
        }

        /// <summary>确保位图与尺寸一致；尺寸变化时重建位图与内存 DC。</summary>
        public bool EnsureSize(int newWidth, int newHeight)
        {
            if (disposed || newWidth <= 0 || newHeight <= 0)
                return false;

            if (bitmap != null && width == newWidth && height == newHeight)
                return true;

            Release();

            width = newWidth;
            height = newHeight;

            try
            {
                bitmap = new Bitmap(width, height, PixelFormat.Format32bppPArgb);
                graphics = Graphics.FromImage(bitmap);
                graphics.SmoothingMode = SmoothingMode.AntiAlias;
                graphics.PixelOffsetMode = PixelOffsetMode.HighQuality;
                graphics.CompositingQuality = CompositingQuality.Default;
                graphics.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
                memoryDc = CreateCompatibleDC(IntPtr.Zero);
            }
            catch (Exception)
            {
                Release();
                return false;
            }

            return memoryDc != IntPtr.Zero;
        }

        public void Clear()
        {
            if (graphics != null)
                graphics.Clear(Color.Transparent);
        }

        /// <summary>把当前位图以逐像素 Alpha 合成到分层窗口的指定屏幕位置。</summary>
        public bool Update(IntPtr hwnd, int x, int y, byte constantAlpha)
        {
            if (disposed || hwnd == IntPtr.Zero || bitmap == null || memoryDc == IntPtr.Zero)
                return false;

            IntPtr screenDc = GetDC(IntPtr.Zero);
            if (screenDc == IntPtr.Zero)
                return false;

            IntPtr hBitmap = IntPtr.Zero;
            try
            {
                // 第 0 色作为透明掩码；写回位图时 GDI+ 保留每像素 Alpha。
                hBitmap = bitmap.GetHbitmap(Color.FromArgb(0));
                if (hBitmap == IntPtr.Zero)
                    return false;

                IntPtr previous = SelectObject(memoryDc, hBitmap);
                try
                {
                    POINT destination;
                    destination.X = x;
                    destination.Y = y;

                    SIZE size;
                    size.Width = width;
                    size.Height = height;

                    POINT source;
                    source.X = 0;
                    source.Y = 0;

                    BLENDFUNCTION blend;
                    blend.BlendOp = AC_SRC_OVER;
                    blend.BlendFlags = 0;
                    blend.SourceConstantAlpha = constantAlpha;
                    blend.AlphaFormat = AC_SRC_ALPHA;

                    return UpdateLayeredWindow(hwnd, screenDc, ref destination, ref size,
                        memoryDc, ref source, 0, ref blend, ULW_ALPHA);
                }
                finally
                {
                    SelectObject(memoryDc, previous);
                }
            }
            catch (Exception)
            {
                return false;
            }
            finally
            {
                if (hBitmap != IntPtr.Zero)
                    DeleteObject(hBitmap);
                ReleaseDC(IntPtr.Zero, screenDc);
            }
        }

        private void Release()
        {
            if (graphics != null)
            {
                graphics.Dispose();
                graphics = null;
            }
            if (bitmap != null)
            {
                bitmap.Dispose();
                bitmap = null;
            }
            if (memoryDc != IntPtr.Zero)
            {
                DeleteDC(memoryDc);
                memoryDc = IntPtr.Zero;
            }
            width = 0;
            height = 0;
        }

        public void Dispose()
        {
            if (disposed)
                return;
            disposed = true;
            Release();
        }
    }
}
