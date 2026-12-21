using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;

namespace WinMacShell.Core.Interop;

internal sealed record DisplayMonitorInfo(
    IntPtr Handle,
    string DeviceName,
    bool IsPrimary,
    NativeMethods.RECT Bounds,
    NativeMethods.RECT WorkArea,
    double DpiScaleX,
    double DpiScaleY);

internal static class DwmHelper
{
    public static void ConfigureShellOverlayWindow(Window window, bool enableAcrylic, bool noActivate = false)
    {
        var hwnd = new WindowInteropHelper(window).Handle;
        if (hwnd == IntPtr.Zero) return;

        int exStyle = NativeMethods.GetWindowLong(hwnd, NativeMethods.GWL_EXSTYLE);
        int targetStyle = exStyle | NativeMethods.WS_EX_TOOLWINDOW;
        if (noActivate)
        {
            targetStyle |= NativeMethods.WS_EX_NOACTIVATE;
        }
        NativeMethods.SetWindowLong(hwnd, NativeMethods.GWL_EXSTYLE, targetStyle);

        // Disable DWM non-client frame, corner rounding, and backdrop on the outer transparent HWND
        // so Windows 11 24H2 does not draw an unwanted outer border/gray box around transparent WPF regions.
        int ncrp = NativeMethods.DWMNCRP_DISABLED;
        NativeMethods.DwmSetWindowAttribute(hwnd, NativeMethods.DWMWA_NCRENDERING_POLICY, ref ncrp, sizeof(int));

        int darkMode = 1;
        NativeMethods.DwmSetWindowAttribute(hwnd, NativeMethods.DWMWA_USE_IMMERSIVE_DARK_MODE, ref darkMode, sizeof(int));

        int cornerPref = NativeMethods.DWMWCP_DONOTROUND;
        NativeMethods.DwmSetWindowAttribute(hwnd, NativeMethods.DWMWA_WINDOW_CORNER_PREFERENCE, ref cornerPref, sizeof(int));

        int borderNone = NativeMethods.DWMWA_COLOR_NONE;
        NativeMethods.DwmSetWindowAttribute(hwnd, NativeMethods.DWMWA_BORDER_COLOR, ref borderNone, sizeof(int));

        int backdropNone = NativeMethods.DWMSBT_NONE;
        NativeMethods.DwmSetWindowAttribute(hwnd, NativeMethods.DWMWA_SYSTEMBACKDROP_TYPE, ref backdropNone, sizeof(int));

        _ = enableAcrylic;
    }

    public static void EnableAcrylicBackdrop(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero) return;
        int backdropType = NativeMethods.DWMSBT_TRANSIENTWINDOW;
        NativeMethods.DwmSetWindowAttribute(hwnd, NativeMethods.DWMWA_SYSTEMBACKDROP_TYPE, ref backdropType, sizeof(int));
    }

    public static void EnsureTopmost(Window window)
    {
        var hwnd = new WindowInteropHelper(window).Handle;
        if (hwnd == IntPtr.Zero) return;

        NativeMethods.SetWindowPos(
            hwnd,
            NativeMethods.HWND_TOPMOST,
            0,
            0,
            0,
            0,
            NativeMethods.SWP_NOMOVE | NativeMethods.SWP_NOSIZE | NativeMethods.SWP_NOACTIVATE);
    }

    public static bool GetPrimaryMonitorRect(out NativeMethods.RECT rect)
    {
        IntPtr monitor = NativeMethods.MonitorFromPoint(
            new NativeMethods.POINT { X = 0, Y = 0 },
            NativeMethods.MONITOR_DEFAULTTOPRIMARY);

        var info = new NativeMethods.MONITORINFO
        {
            cbSize = Marshal.SizeOf<NativeMethods.MONITORINFO>()
        };

        if (monitor != IntPtr.Zero && NativeMethods.GetMonitorInfo(monitor, ref info))
        {
            rect = info.rcMonitor;
            return true;
        }

        rect = new NativeMethods.RECT
        {
            Left = 0,
            Top = 0,
            Right = (int)Math.Round(SystemParameters.PrimaryScreenWidth),
            Bottom = (int)Math.Round(SystemParameters.PrimaryScreenHeight)
        };
        return false;
    }

    public static bool GetPrimaryMonitorDpiScale(out double scaleX, out double scaleY)
    {
        try
        {
            IntPtr monitor = NativeMethods.MonitorFromPoint(
                new NativeMethods.POINT { X = 0, Y = 0 },
                NativeMethods.MONITOR_DEFAULTTOPRIMARY);

            if (monitor != IntPtr.Zero &&
                NativeMethods.GetDpiForMonitor(monitor, NativeMethods.MDT_EFFECTIVE_DPI, out uint dpiX, out uint dpiY) == 0 &&
                dpiX > 0 && dpiY > 0)
            {
                scaleX = dpiX / 96.0;
                scaleY = dpiY / 96.0;
                return true;
            }
        }
        catch
        {
            // Fallback on older builds without shcore.dll
        }

        scaleX = 1.0;
        scaleY = 1.0;
        return false;
    }

    public static void GetPrimaryMonitorDipBounds(
        Visual visual,
        out double left,
        out double top,
        out double width,
        out double height)
    {
        DpiScale dpi = VisualTreeHelper.GetDpi(visual);
        double scaleX = dpi.DpiScaleX > 0 ? dpi.DpiScaleX : 1.0;
        double scaleY = dpi.DpiScaleY > 0 ? dpi.DpiScaleY : 1.0;
        if (dpi.DpiScaleX <= 0 || dpi.DpiScaleY <= 0)
        {
            GetPrimaryMonitorDpiScale(out scaleX, out scaleY);
        }

        if (GetPrimaryMonitorRect(out NativeMethods.RECT rect))
        {
            left = rect.Left / scaleX;
            top = rect.Top / scaleY;
            width = (rect.Right - rect.Left) / scaleX;
            height = (rect.Bottom - rect.Top) / scaleY;
        }
        else
        {
            left = 0;
            top = 0;
            width = SystemParameters.PrimaryScreenWidth;
            height = SystemParameters.PrimaryScreenHeight;
        }
    }

    public static bool GetMonitorDpiScale(IntPtr monitor, out double scaleX, out double scaleY)
    {
        try
        {
            if (monitor != IntPtr.Zero &&
                NativeMethods.GetDpiForMonitor(monitor, NativeMethods.MDT_EFFECTIVE_DPI, out uint dpiX, out uint dpiY) == 0 &&
                dpiX > 0 && dpiY > 0)
            {
                scaleX = dpiX / 96.0;
                scaleY = dpiY / 96.0;
                return true;
            }
        }
        catch { }

        scaleX = 1.0;
        scaleY = 1.0;
        return false;
    }

    public static DisplayMonitorInfo? CreateMonitorInfo(IntPtr hMonitor)
    {
        if (hMonitor == IntPtr.Zero) return null;

        var info = new NativeMethods.MONITORINFOEX
        {
            cbSize = Marshal.SizeOf<NativeMethods.MONITORINFOEX>()
        };
        if (!NativeMethods.GetMonitorInfo(hMonitor, ref info))
        {
            return null;
        }

        GetMonitorDpiScale(hMonitor, out double scaleX, out double scaleY);
        string deviceName = string.IsNullOrWhiteSpace(info.szDevice)
            ? $"{info.rcMonitor.Left},{info.rcMonitor.Top},{info.rcMonitor.Right},{info.rcMonitor.Bottom}"
            : info.szDevice;

        return new DisplayMonitorInfo(
            hMonitor,
            deviceName,
            (info.dwFlags & NativeMethods.MONITORINFOF_PRIMARY) != 0,
            info.rcMonitor,
            info.rcWork,
            scaleX,
            scaleY);
    }

    public static List<DisplayMonitorInfo> GetAllMonitors()
    {
        var monitors = new List<DisplayMonitorInfo>();
        NativeMethods.EnumDisplayMonitors(
            IntPtr.Zero,
            IntPtr.Zero,
            (IntPtr hMonitor, IntPtr _, ref NativeMethods.RECT _, IntPtr _) =>
            {
                DisplayMonitorInfo? info = CreateMonitorInfo(hMonitor);
                if (info != null)
                {
                    monitors.Add(info);
                }
                return true;
            },
            IntPtr.Zero);

        if (monitors.Count == 0)
        {
            IntPtr primary = NativeMethods.MonitorFromPoint(
                new NativeMethods.POINT { X = 0, Y = 0 },
                NativeMethods.MONITOR_DEFAULTTOPRIMARY);
            DisplayMonitorInfo? info = CreateMonitorInfo(primary);
            if (info != null)
            {
                monitors.Add(info);
            }
        }

        return monitors
            .OrderByDescending(m => m.IsPrimary)
            .ThenBy(m => m.Bounds.Left)
            .ThenBy(m => m.Bounds.Top)
            .ToList();
    }

    public static DisplayMonitorInfo? GetPrimaryMonitor()
    {
        IntPtr primary = NativeMethods.MonitorFromPoint(
            new NativeMethods.POINT { X = 0, Y = 0 },
            NativeMethods.MONITOR_DEFAULTTOPRIMARY);
        return CreateMonitorInfo(primary) ?? GetAllMonitors().FirstOrDefault();
    }

    public static DisplayMonitorInfo? GetMonitorByDeviceName(string? deviceName)
    {
        if (string.IsNullOrWhiteSpace(deviceName))
        {
            return GetPrimaryMonitor();
        }

        return GetAllMonitors().FirstOrDefault(m =>
            string.Equals(m.DeviceName, deviceName, StringComparison.OrdinalIgnoreCase));
    }

    public static DisplayMonitorInfo? GetMonitorFromPoint(NativeMethods.POINT pt)
    {
        IntPtr monitor = NativeMethods.MonitorFromPoint(pt, NativeMethods.MONITOR_DEFAULTTONEAREST);
        return CreateMonitorInfo(monitor);
    }

    public static DisplayMonitorInfo? GetMonitorFromWindow(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero) return null;
        IntPtr monitor = NativeMethods.MonitorFromWindow(hwnd, NativeMethods.MONITOR_DEFAULTTONEAREST);
        return CreateMonitorInfo(monitor);
    }

    public static void PositionWindowOnMonitorPixels(
        Window window,
        int leftPx,
        int topPx,
        int widthPx,
        int heightPx,
        bool ensureTopmost = true)
    {
        IntPtr hwnd = new WindowInteropHelper(window).Handle;
        if (hwnd == IntPtr.Zero) return;

        uint flags = NativeMethods.SWP_NOACTIVATE;
        if (!ensureTopmost)
        {
            flags |= NativeMethods.SWP_NOZORDER;
        }

        NativeMethods.SetWindowPos(
            hwnd,
            ensureTopmost ? NativeMethods.HWND_TOPMOST : IntPtr.Zero,
            leftPx,
            topPx,
            widthPx,
            heightPx,
            flags);
    }
}
