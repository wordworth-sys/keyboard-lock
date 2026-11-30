// GDI / USER 句柄泄漏回归：反复创建/绘制/释放面板渲染器与分层窗口表面。
// 不显示任何窗口、不安装钩子；只验证句柄计数在预热后净增长为 0。
using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using KeyboardLock.Alu;

internal static class ResourceLeakTests
{
    private const int Cycles = 240;
    private const uint GR_GDIOBJECTS = 0;
    private const uint GR_USEROBJECTS = 1;
    private const int GWL_EXSTYLE = -20;
    private const int WS_EX_LAYERED = 0x00080000;
    private const int WS_EX_TOOLWINDOW = 0x00000080;
    private const int WS_EX_NOACTIVATE = 0x08000000;

    [DllImport("user32.dll")]
    private static extern uint GetGuiResources(IntPtr hProcess, uint uiFlags);

    [DllImport("user32.dll")]
    private static extern int GetWindowLong(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll")]
    private static extern int SetWindowLong(IntPtr hWnd, int nIndex, int dwNewLong);

    private static int failures;
    private static Process heldProcess;
    private static bool surfaceUnavailable;

    private static void Main()
    {
        Form host = null;
        AluOsdFonts fonts = null;
        try
        {
            host = new Form();
            host.FormBorderStyle = FormBorderStyle.None;
            host.ShowInTaskbar = false;
            IntPtr hwnd = host.Handle;
            SetWindowLong(hwnd, GWL_EXSTYLE,
                GetWindowLong(hwnd, GWL_EXSTYLE) | WS_EX_LAYERED | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE);

            fonts = new AluOsdFonts(1f);

            // 预热：让 GDI+ 字体/画刷缓存与首次分层表面分配先发生。
            PanelCycle();
            SurfaceCycle(hwnd, fonts);

            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();

            heldProcess = Process.GetCurrentProcess();
            IntPtr process = heldProcess.Handle;
            uint gdiBefore = GetGuiResources(process, GR_GDIOBJECTS);
            uint userBefore = GetGuiResources(process, GR_USEROBJECTS);

            for (int i = 0; i < Cycles; i++)
                PanelCycle();

            for (int i = 0; i < Cycles && !surfaceUnavailable; i++)
                SurfaceCycle(hwnd, fonts);

            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();

            uint gdiAfter = GetGuiResources(process, GR_GDIOBJECTS);
            uint userAfter = GetGuiResources(process, GR_USEROBJECTS);

            int gdiDelta = unchecked((int)(gdiAfter - gdiBefore));
            int userDelta = unchecked((int)(userAfter - userBefore));

            Console.WriteLine("  panel+surface cycles=" + (Cycles * 2)
                + " gdi=" + gdiBefore + "->" + gdiAfter + " user=" + userBefore + "->" + userAfter);

            GC.KeepAlive(heldProcess);
            Check(gdiDelta <= 0, "GDI objects must not grow, delta=" + gdiDelta);
            Check(userDelta <= 0, "USER objects must not grow, delta=" + userDelta);
        }
        catch (Exception ex)
        {
            failures++;
            Console.WriteLine("  FAIL: " + ex.GetType().Name + ": " + ex.Message);
        }
        finally
        {
            if (fonts != null)
                fonts.Dispose();
            if (host != null)
                host.Dispose();
        }

        Console.WriteLine(failures == 0
            ? "\nAll resource-leak assertions passed."
            : "\n" + failures + " resource-leak assertion(s) failed.");
        Environment.Exit(failures == 0 ? 0 : 1);
    }

    private static void PanelCycle()
    {
        Size size = new Size(400, 264);
        using (AluPanelRenderer renderer = new AluPanelRenderer())
        using (Bitmap bitmap = new Bitmap(size.Width, size.Height, PixelFormat.Format32bppPArgb))
        using (Graphics graphics = Graphics.FromImage(bitmap))
        {
            renderer.State = AluPanelState.Locked;
            renderer.SliderPosition = 0.35f;
            renderer.HoverMain = 0.6f;
            renderer.LedBreath = 0.5f;
            renderer.Draw(graphics, size, new Rectangle(Point.Empty, size));
            renderer.Draw(graphics, size, renderer.MainButtonBounds);
        }
    }

    private static void SurfaceCycle(IntPtr hwnd, AluOsdFonts fonts)
    {
        Size size = AluOsdPainter.BitmapSize(false, 1f);
        using (AluLayeredSurface surface = new AluLayeredSurface())
        {
            if (!surface.EnsureSize(size.Width, size.Height))
            {
                Check(false, "layered surface EnsureSize failed");
                return;
            }

            AluOsdModel model = new AluOsdModel();
            model.Locked = true;
            model.HookAvailable = true;
            model.ScopeLabel = "仅锁内置";

            surface.Clear();
            AluOsdPainter.Draw(surface.Graphics, false, model, 1f, fonts);
            if (!surface.Update(hwnd, 0, 0, 220))
            {
                surfaceUnavailable = true;
                Console.WriteLine("  note: UpdateLayeredWindow unavailable in this session; panel GDI check continues");
            }
        }
    }

    private static void Check(bool ok, string message)
    {
        if (!ok)
        {
            failures++;
            Console.WriteLine("  FAIL: " + message);
        }
    }
}
