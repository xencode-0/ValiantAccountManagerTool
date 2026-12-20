using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;

namespace ValiantAccountManager.Services;

public enum LayoutKind { Grid, Columns, Rows, Cascade, Focus, TinyStrip }

/// <summary>Show / minimize / arrange the Roblox client windows (plain Win32 calls on the official client).</summary>
public static class WindowService
{
    private const int SW_MINIMIZE = 6;
    private const int SW_RESTORE = 9;
    private const uint SWP_NOZORDER = 0x0004;
    private const uint SWP_NOACTIVATE = 0x0010;
    private const uint SWP_SHOWWINDOW = 0x0040;

    [DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr hWnd);
    [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr hWnd);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr hWnd, IntPtr after, int x, int y, int cx, int cy, uint flags);

    public static IntPtr GetHandle(int pid)
    {
        try
        {
            using var p = Process.GetProcessById(pid);
            p.Refresh();
            return p.MainWindowHandle;
        }
        catch { return IntPtr.Zero; }
    }

    public static void Show(int pid)
    {
        var h = GetHandle(pid);
        if (h == IntPtr.Zero) return;
        ShowWindow(h, SW_RESTORE);
        SetForegroundWindow(h);
    }

    public static void Minimize(int pid)
    {
        var h = GetHandle(pid);
        if (h != IntPtr.Zero) ShowWindow(h, SW_MINIMIZE);
    }

    public static void Restore(int pid)
    {
        var h = GetHandle(pid);
        if (h != IntPtr.Zero && IsIconic(h)) ShowWindow(h, SW_RESTORE);
    }

    /// <summary>Arranges the windows inside <paramref name="area"/> (physical pixels) in the chosen layout.</summary>
    public static void Arrange(LayoutKind kind, IReadOnlyList<int> pids, Rect area)
    {
        var n = pids.Count;
        if (n == 0) return;

        var slots = new List<(int X, int Y, int W, int H)>();
        void Add(double x, double y, double w, double h) =>
            slots.Add(((int)Math.Round(x), (int)Math.Round(y), (int)Math.Round(w), (int)Math.Round(h)));

        switch (kind)
        {
            case LayoutKind.Grid:
            {
                var cols = (int)Math.Ceiling(Math.Sqrt(n));
                var rows = (int)Math.Ceiling(n / (double)cols);
                double w = area.Width / cols, h = area.Height / rows;
                for (var i = 0; i < n; i++) Add(area.X + (i % cols) * w, area.Y + (i / cols) * h, w, h);
                break;
            }
            case LayoutKind.Columns:
            {
                var w = area.Width / n;
                for (var i = 0; i < n; i++) Add(area.X + i * w, area.Y, w, area.Height);
                break;
            }
            case LayoutKind.Rows:
            {
                var h = area.Height / n;
                for (var i = 0; i < n; i++) Add(area.X, area.Y + i * h, area.Width, h);
                break;
            }
            case LayoutKind.Cascade:
            {
                double w = area.Width * 0.62, h = area.Height * 0.62;
                double stepX = n > 1 ? Math.Min(48, (area.Width - w) / (n - 1)) : 0;
                double stepY = n > 1 ? Math.Min(48, (area.Height - h) / (n - 1)) : 0;
                for (var i = 0; i < n; i++) Add(area.X + i * stepX, area.Y + i * stepY, w, h);
                break;
            }
            case LayoutKind.Focus:   // first window big on the left, the rest stacked on the right
            {
                if (n == 1) { Add(area.X, area.Y, area.Width, area.Height); break; }
                var bigW = area.Width * 0.7;
                var sideW = area.Width - bigW;
                var sideH = area.Height / (n - 1);
                Add(area.X, area.Y, bigW, area.Height);
                for (var i = 1; i < n; i++) Add(area.X + bigW, area.Y + (i - 1) * sideH, sideW, sideH);
                break;
            }
            case LayoutKind.TinyStrip:   // small windows in a row along the bottom edge
            {
                var w = Math.Min(420, area.Width / n);
                var h = w * 9 / 16;
                for (var i = 0; i < n; i++) Add(area.X + i * w, area.Bottom - h, w, h);
                break;
            }
        }

        for (var i = 0; i < n; i++)
        {
            var handle = GetHandle(pids[i]);
            if (handle == IntPtr.Zero) continue;
            ShowWindow(handle, SW_RESTORE);
            var s = slots[i];
            SetWindowPos(handle, IntPtr.Zero, s.X, s.Y, s.W, s.H, SWP_NOZORDER | SWP_NOACTIVATE | SWP_SHOWWINDOW);
        }
    }
}
