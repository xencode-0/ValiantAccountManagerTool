using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Windows.Media.Imaging;

namespace ValiantAccountManager.Services;

/// <summary>
/// Small live thumbnail of a client window using PrintWindow (works even when the window is covered).
/// A minimized window cannot be drawn, so the caller keeps the last picture.
/// </summary>
public static class PreviewService
{
    public enum Result { Ok, Minimized, Unavailable }

    [DllImport("user32.dll")] private static extern bool PrintWindow(IntPtr hwnd, IntPtr hdc, uint flags);
    [DllImport("user32.dll")] private static extern bool GetClientRect(IntPtr hwnd, out NativeRect rect);
    [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr hwnd);

    [StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    private struct NativeRect { public int Left, Top, Right, Bottom; }

    private const uint PW_CLIENTONLY = 1;
    private const uint PW_RENDERFULLCONTENT = 2;

    public static Result Capture(IntPtr hwnd, int thumbW, int thumbH, out BitmapSource? image)
    {
        image = null;
        if (hwnd == IntPtr.Zero) return Result.Unavailable;
        if (IsIconic(hwnd)) return Result.Minimized;
        if (!GetClientRect(hwnd, out var rc)) return Result.Unavailable;

        int w = rc.Right - rc.Left, h = rc.Bottom - rc.Top;
        if (w < 64 || h < 64) return Result.Unavailable;

        using var full = new Bitmap(w, h, PixelFormat.Format32bppRgb);
        using (var g = Graphics.FromImage(full))
        {
            var hdc = g.GetHdc();
            try
            {
                if (!PrintWindow(hwnd, hdc, PW_CLIENTONLY | PW_RENDERFULLCONTENT))
                    PrintWindow(hwnd, hdc, PW_RENDERFULLCONTENT);
            }
            finally { g.ReleaseHdc(hdc); }
        }

        using var thumb = new Bitmap(thumbW, thumbH, PixelFormat.Format32bppRgb);
        using (var g = Graphics.FromImage(thumb))
        {
            g.InterpolationMode = InterpolationMode.HighQualityBilinear;
            g.DrawImage(full, new Rectangle(0, 0, thumbW, thumbH));
        }

        var data = thumb.LockBits(new Rectangle(0, 0, thumbW, thumbH), ImageLockMode.ReadOnly, PixelFormat.Format32bppRgb);
        try
        {
            var bytes = new byte[data.Stride * thumbH];
            Marshal.Copy(data.Scan0, bytes, 0, bytes.Length);
            if (IsBlank(bytes)) return Result.Unavailable;   // some windows come back fully black

            var bs = BitmapSource.Create(thumbW, thumbH, 96, 96, System.Windows.Media.PixelFormats.Bgr32, null, bytes, data.Stride);
            bs.Freeze();   // lets it cross from the worker thread to the UI thread
            image = bs;
            return Result.Ok;
        }
        finally { thumb.UnlockBits(data); }
    }

    private static bool IsBlank(byte[] bytes)
    {
        for (var i = 0; i + 3 < bytes.Length; i += 4 * 97)
            if ((bytes[i] | bytes[i + 1] | bytes[i + 2]) != 0) return false;
        return true;
    }
}
