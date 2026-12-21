using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace WinMacShell.Core.Interop;

public sealed class WindowTracker : IDisposable
{
    // Pinned delegate field so GC never collects the WinEvent callback (AGENT.md §2.2)
    private readonly NativeMethods.WinEventDelegate _winEventDelegate;
    private GCHandle _delegateHandle;
    private readonly List<IntPtr> _hooks = new();
    private readonly HashSet<IntPtr> _ignoredHandles = new();
    private readonly Dictionary<string, bool> _overlapByDisplay = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, bool> _fullscreenByDisplay = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, IntPtr> _fullscreenHwndByDisplay = new(StringComparer.OrdinalIgnoreCase);
    private bool _disposed;
    private bool _lastOverlapState;
    private bool _lastFullscreenState;
    private string _activeDisplayDeviceName = string.Empty;
    private IntPtr _lastForegroundHwnd;

    public string ActiveDisplayDeviceName => _activeDisplayDeviceName;

    public event EventHandler<bool>? DockOverlapChanged;
    public event EventHandler<bool>? FullscreenChanged;
    public event EventHandler<string>? ActiveDisplayChanged;
    public event EventHandler<(string DeviceName, bool IsFullscreen)>? DisplayFullscreenChanged;
    public event EventHandler<(string DeviceName, bool IsOverlap)>? DisplayOverlapChanged;
    public event EventHandler<IntPtr>? ForegroundChanged;
    public event EventHandler<IntPtr>? WindowLocationEnforceRequested;
    public event EventHandler? SystemNotificationWindowShown;

    public bool IsDisplayFullscreen(string? deviceName)
    {
        if (string.IsNullOrWhiteSpace(deviceName)) return false;
        return _fullscreenByDisplay.TryGetValue(deviceName, out bool fs) && fs;
    }

    public bool IsDisplayOverlapped(string? deviceName)
    {
        if (string.IsNullOrWhiteSpace(deviceName)) return false;
        return _overlapByDisplay.TryGetValue(deviceName, out bool ov) && ov;
    }

    public WindowTracker()
    {
        _winEventDelegate = OnWinEventProc;
        _delegateHandle = GCHandle.Alloc(_winEventDelegate);
    }

    public void AddIgnoredWindow(IntPtr hwnd)
    {
        if (hwnd != IntPtr.Zero)
        {
            _ignoredHandles.Add(hwnd);
        }
    }

    public bool IsIgnoredWindow(IntPtr hwnd) => _ignoredHandles.Contains(hwnd);

    public void Start()
    {
        if (_hooks.Count > 0) return;

        uint flags = NativeMethods.WINEVENT_OUTOFCONTEXT | NativeMethods.WINEVENT_SKIPOWNPROCESS;

        AddHook(NativeMethods.EVENT_SYSTEM_FOREGROUND, NativeMethods.EVENT_SYSTEM_FOREGROUND, flags);
        AddHook(NativeMethods.EVENT_SYSTEM_MOVESIZEEND, NativeMethods.EVENT_SYSTEM_MOVESIZEEND, flags);
        AddHook(NativeMethods.EVENT_SYSTEM_MINIMIZESTART, NativeMethods.EVENT_SYSTEM_MINIMIZEEND, flags);
        AddHook(NativeMethods.EVENT_OBJECT_CREATE, NativeMethods.EVENT_OBJECT_CREATE, flags);
        AddHook(NativeMethods.EVENT_OBJECT_SHOW, NativeMethods.EVENT_OBJECT_SHOW, flags);
        AddHook(NativeMethods.EVENT_OBJECT_LOCATIONCHANGE, NativeMethods.EVENT_OBJECT_LOCATIONCHANGE, flags);

        EvaluateForegroundState();
    }

    private void AddHook(uint eventMin, uint eventMax, uint flags)
    {
        IntPtr hook = NativeMethods.SetWinEventHook(
            eventMin,
            eventMax,
            IntPtr.Zero,
            _winEventDelegate,
            0,
            0,
            flags);

        if (hook != IntPtr.Zero)
        {
            _hooks.Add(hook);
        }
    }

    private void OnWinEventProc(
        IntPtr hWinEventHook,
        uint eventType,
        IntPtr hwnd,
        int idObject,
        int idChild,
        uint dwEventThread,
        uint dwmsEventTime)
    {
        if (_disposed) return;

        if (eventType is NativeMethods.EVENT_OBJECT_CREATE or NativeMethods.EVENT_OBJECT_SHOW)
        {
            if (idObject == NativeMethods.OBJID_WINDOW && hwnd != IntPtr.Zero && !_ignoredHandles.Contains(hwnd))
            {
                string cls = GetWindowClassName(hwnd);
                if (IsNativeToastBannerWindow(hwnd, cls))
                {
                    SuppressNativeToastBanner(hwnd);
                    SystemNotificationWindowShown?.Invoke(this, EventArgs.Empty);
                }
                else if (cls is "Windows.UI.Core.CoreWindow" or "Xaml_WindowedPopupClass" or "ApplicationFrameWindow")
                {
                    SystemNotificationWindowShown?.Invoke(this, EventArgs.Empty);
                }
            }
            return;
        }

        if (eventType == NativeMethods.EVENT_SYSTEM_MOVESIZEEND)
        {
            if (idObject == NativeMethods.OBJID_WINDOW && hwnd != IntPtr.Zero && !_ignoredHandles.Contains(hwnd))
            {
                WindowLocationEnforceRequested?.Invoke(this, hwnd);
                EvaluateForegroundState();
            }
            return;
        }

        if (eventType == NativeMethods.EVENT_OBJECT_LOCATIONCHANGE)
        {
            if (idObject != NativeMethods.OBJID_WINDOW || hwnd == IntPtr.Zero)
            {
                return;
            }

            if (!_ignoredHandles.Contains(hwnd))
            {
                string cls = GetWindowClassName(hwnd);
                if (IsNativeToastBannerWindow(hwnd, cls))
                {
                    SuppressNativeToastBanner(hwnd);
                    SystemNotificationWindowShown?.Invoke(this, EventArgs.Empty);
                    return;
                }
            }

            if (hwnd != NativeMethods.GetForegroundWindow())
            {
                return;
            }
        }

        if (eventType == NativeMethods.EVENT_SYSTEM_FOREGROUND)
        {
            _lastForegroundHwnd = hwnd;
            ForegroundChanged?.Invoke(this, hwnd);
        }

        EvaluateForegroundState();
    }

    public void EvaluateForegroundState()
    {
        IntPtr fg = NativeMethods.GetForegroundWindow();
        if (fg != IntPtr.Zero && fg != _lastForegroundHwnd && !_ignoredHandles.Contains(fg))
        {
            _lastForegroundHwnd = fg;
            ForegroundChanged?.Invoke(this, fg);
        }

        string? fgDevice = null;
        bool fgIsOverlap = false;
        bool fgIsFullscreen = false;

        if (fg != IntPtr.Zero && !_ignoredHandles.Contains(fg) &&
            NativeMethods.IsWindowVisible(fg) && !NativeMethods.IsIconic(fg) &&
            !IsShellOrOverlayWindow(fg))
        {
            DisplayMonitorInfo? fgMonitor = DwmHelper.GetMonitorFromWindow(fg);
            if (fgMonitor != null)
            {
                fgDevice = fgMonitor.DeviceName;
                if (!string.Equals(_activeDisplayDeviceName, fgDevice, StringComparison.OrdinalIgnoreCase))
                {
                    _activeDisplayDeviceName = fgDevice;
                    ActiveDisplayChanged?.Invoke(this, fgDevice);
                }

                (fgIsOverlap, fgIsFullscreen) = EvaluateWindowMetricsOnMonitor(fg, fgMonitor);
                UpdateDisplayOverlap(fgDevice, fgIsOverlap);
                UpdateDisplayFullscreen(fgDevice, fgIsFullscreen, fgIsFullscreen ? fg : IntPtr.Zero);
            }
        }
        else if (string.IsNullOrEmpty(_activeDisplayDeviceName))
        {
            DisplayMonitorInfo? primary = DwmHelper.GetPrimaryMonitor();
            if (primary != null)
            {
                _activeDisplayDeviceName = primary.DeviceName;
            }
        }

        // Re-check any other display that previously held a fullscreen window so macOS-style
        // independent Spaces work even after clicking onto another monitor.
        foreach (string device in _fullscreenHwndByDisplay.Keys.ToList())
        {
            if (fgDevice != null && string.Equals(device, fgDevice, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            IntPtr trackedHwnd = _fullscreenHwndByDisplay[device];
            DisplayMonitorInfo? mon = DwmHelper.GetMonitorByDeviceName(device);
            bool stillFs = false;
            if (trackedHwnd != IntPtr.Zero && mon != null &&
                NativeMethods.IsWindowVisible(trackedHwnd) && !NativeMethods.IsIconic(trackedHwnd) &&
                NativeMethods.GetWindowRect(trackedHwnd, out NativeMethods.RECT trackedRect))
            {
                var mi = new NativeMethods.MONITORINFO { cbSize = Marshal.SizeOf<NativeMethods.MONITORINFO>(), rcMonitor = mon.Bounds, rcWork = mon.WorkArea };
                stillFs = IsTrueBorderlessFullscreen(trackedHwnd, trackedRect, mi);
            }

            if (!stillFs)
            {
                UpdateDisplayFullscreen(device, false, IntPtr.Zero);
            }
        }

        // Keep primary legacy events accurate for any listener still consuming them
        string primaryKey = DwmHelper.GetPrimaryMonitor()?.DeviceName ?? string.Empty;
        bool primaryOverlap = IsDisplayOverlapped(primaryKey);
        bool primaryFullscreen = IsDisplayFullscreen(primaryKey);

        if (primaryOverlap != _lastOverlapState)
        {
            _lastOverlapState = primaryOverlap;
            DockOverlapChanged?.Invoke(this, primaryOverlap);
        }

        if (primaryFullscreen != _lastFullscreenState)
        {
            _lastFullscreenState = primaryFullscreen;
            FullscreenChanged?.Invoke(this, primaryFullscreen);
        }

        if (!fgIsFullscreen && fg != IntPtr.Zero && !_ignoredHandles.Contains(fg))
        {
            WindowLocationEnforceRequested?.Invoke(this, fg);
        }
    }

    private void UpdateDisplayFullscreen(string deviceName, bool isFullscreen, IntPtr hwnd)
    {
        bool prev = _fullscreenByDisplay.TryGetValue(deviceName, out bool existing) && existing;
        _fullscreenByDisplay[deviceName] = isFullscreen;
        if (isFullscreen && hwnd != IntPtr.Zero)
        {
            _fullscreenHwndByDisplay[deviceName] = hwnd;
        }
        else if (!isFullscreen)
        {
            _fullscreenHwndByDisplay.Remove(deviceName);
        }

        if (prev != isFullscreen)
        {
            DisplayFullscreenChanged?.Invoke(this, (deviceName, isFullscreen));
        }
    }

    private void UpdateDisplayOverlap(string deviceName, bool isOverlap)
    {
        bool prev = _overlapByDisplay.TryGetValue(deviceName, out bool existing) && existing;
        _overlapByDisplay[deviceName] = isOverlap;
        if (prev != isOverlap)
        {
            DisplayOverlapChanged?.Invoke(this, (deviceName, isOverlap));
        }
    }

    internal (bool DockOverlap, bool Fullscreen) EvaluateWindowMetricsOnMonitor(IntPtr hwnd, DisplayMonitorInfo monitor)
    {
        if (hwnd == IntPtr.Zero || _ignoredHandles.Contains(hwnd)) return (false, false);
        if (!NativeMethods.IsWindowVisible(hwnd) || NativeMethods.IsIconic(hwnd)) return (false, false);
        if (IsShellOrOverlayWindow(hwnd)) return (false, false);

        if (!NativeMethods.GetWindowRect(hwnd, out NativeMethods.RECT winRect))
        {
            return (false, false);
        }

        var mi = new NativeMethods.MONITORINFO
        {
            cbSize = Marshal.SizeOf<NativeMethods.MONITORINFO>(),
            rcMonitor = monitor.Bounds,
            rcWork = monitor.WorkArea
        };

        if (IsTrueBorderlessFullscreen(hwnd, winRect, mi))
        {
            return (true, true);
        }

        if (NativeMethods.IsZoomed(hwnd))
        {
            return (true, false);
        }

        double scaleY = monitor.DpiScaleY > 0 ? monitor.DpiScaleY : 1.0;
        int dockTopThreshold = mi.rcMonitor.Bottom - (int)Math.Ceiling(78.0 * scaleY);
        int centerMinX = mi.rcMonitor.Left + (mi.rcMonitor.Width / 4);
        int centerMaxX = mi.rcMonitor.Left + ((mi.rcMonitor.Width * 3) / 4);

        bool overlapsHorizontally = winRect.Right > centerMinX && winRect.Left < centerMaxX;
        bool overlapsVertically = winRect.Bottom >= dockTopThreshold && winRect.Top < mi.rcMonitor.Bottom;

        return (overlapsHorizontally && overlapsVertically, false);
    }

    internal static bool IsTrueBorderlessFullscreen(IntPtr hwnd, NativeMethods.RECT winRect, NativeMethods.MONITORINFO mi)
    {
        // Maximized desktop windows (WS_MAXIMIZE / IsZoomed) are never borderless fullscreen video/games
        if (NativeMethods.IsZoomed(hwnd))
        {
            return false;
        }

        int style = NativeMethods.GetWindowLong(hwnd, NativeMethods.GWL_STYLE);
        if ((style & NativeMethods.WS_CAPTION) != 0)
        {
            return false;
        }

        string cls = GetWindowClassName(hwnd);
        // WPF desktop apps (e.g. Affinity Designer / Photo / Publisher) and creative suites use custom WindowStyle.None chrome
        if (cls.StartsWith("HwndWrapper[", StringComparison.OrdinalIgnoreCase) ||
            cls.StartsWith("Owl.Window", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        string procName = GetProcessName(hwnd);
        if (IsDesktopProductivityOrCreativeApp(procName))
        {
            return false;
        }

        bool coversMonitor =
            winRect.Left <= mi.rcMonitor.Left &&
            winRect.Top <= mi.rcMonitor.Top &&
            winRect.Right >= mi.rcMonitor.Right &&
            winRect.Bottom >= mi.rcMonitor.Bottom;

        if (!coversMonitor)
        {
            return false;
        }

        bool hasNoThickFrame = (style & NativeMethods.WS_THICKFRAME) == 0;
        bool matchesExactMonitorBounds =
            winRect.Left == mi.rcMonitor.Left &&
            winRect.Top == mi.rcMonitor.Top &&
            winRect.Right == mi.rcMonitor.Right &&
            winRect.Bottom == mi.rcMonitor.Bottom;

        return hasNoThickFrame || matchesExactMonitorBounds;
    }

    private static bool IsDesktopProductivityOrCreativeApp(string procName)
    {
        if (string.IsNullOrEmpty(procName)) return false;
        return procName.Contains("Affinity", StringComparison.OrdinalIgnoreCase) ||
               procName.Equals("Designer", StringComparison.OrdinalIgnoreCase) ||
               procName.Equals("Photo", StringComparison.OrdinalIgnoreCase) ||
               procName.Equals("Publisher", StringComparison.OrdinalIgnoreCase) ||
               procName.Contains("Photoshop", StringComparison.OrdinalIgnoreCase) ||
               procName.Contains("Illustrator", StringComparison.OrdinalIgnoreCase) ||
               procName.Contains("Figma", StringComparison.OrdinalIgnoreCase) ||
               procName.Contains("Blender", StringComparison.OrdinalIgnoreCase) ||
               procName.Contains("CLIPStudio", StringComparison.OrdinalIgnoreCase) ||
               procName.Equals("Taskmgr", StringComparison.OrdinalIgnoreCase) ||
               procName.Equals("Code", StringComparison.OrdinalIgnoreCase) ||
               procName.Equals("devenv", StringComparison.OrdinalIgnoreCase);
    }

    // EvaluateWindowMetrics retained as internal helper using per-monitor logic
    private (bool DockOverlap, bool Fullscreen) EvaluateWindowMetrics(IntPtr hwnd)
    {
        DisplayMonitorInfo? monitor = DwmHelper.GetMonitorFromWindow(hwnd);
        if (monitor == null) return (false, false);
        return EvaluateWindowMetricsOnMonitor(hwnd, monitor);
    }

    internal static bool IsShellOrOverlayWindow(IntPtr hwnd)
    {
        string cls = GetWindowClassName(hwnd);
        if (cls is "Progman" or "WorkerW" or "Shell_TrayWnd" or "Shell_SecondaryTrayWnd"
            or "Windows.UI.Core.CoreWindow" or "XamlExplorerHostIslandWindow")
        {
            return true;
        }

        return IsWindowsShellOverlayProcess(hwnd);
    }

    private static bool IsNativeToastBannerWindow(IntPtr hwnd, string cls)
    {
        if (cls != "Windows.UI.Core.CoreWindow")
        {
            return false;
        }

        string title = GetWindowTitle(hwnd);
        return string.Equals(title, "New notification", StringComparison.OrdinalIgnoreCase) ||
               string.Equals(title, "Notifikasi baru", StringComparison.OrdinalIgnoreCase);
    }

    private static void SuppressNativeToastBanner(IntPtr hwnd)
    {
        NativeMethods.ShowWindow(hwnd, NativeMethods.SW_HIDE);
        NativeMethods.SetWindowPos(
            hwnd,
            IntPtr.Zero,
            -32000,
            -32000,
            0,
            0,
            NativeMethods.SWP_NOSIZE | NativeMethods.SWP_NOZORDER | NativeMethods.SWP_NOACTIVATE);
    }

    internal static bool IsStartMenuWindow(IntPtr hwnd)
    {
        string procName = GetProcessName(hwnd);
        return procName is "StartMenuExperienceHost" or "SearchHost";
    }

    internal static bool IsQuickSettingsWindow(IntPtr hwnd)
    {
        string procName = GetProcessName(hwnd);
        if (procName != "ShellExperienceHost")
        {
            return false;
        }

        string cls = GetWindowClassName(hwnd);
        return !IsNativeToastBannerWindow(hwnd, cls);
    }

    private static string GetWindowClassName(IntPtr hwnd)
    {
        var className = new StringBuilder(128);
        NativeMethods.GetClassName(hwnd, className, className.Capacity);
        return className.ToString();
    }

    private static string GetWindowTitle(IntPtr hwnd)
    {
        var title = new StringBuilder(256);
        NativeMethods.GetWindowText(hwnd, title, title.Capacity);
        return title.ToString();
    }

    private static string GetProcessName(IntPtr hwnd)
    {
        try
        {
            if (hwnd == IntPtr.Zero) return string.Empty;
            NativeMethods.GetWindowThreadProcessId(hwnd, out uint pid);
            if (pid == 0) return string.Empty;
            using Process proc = Process.GetProcessById((int)pid);
            return proc.ProcessName;
        }
        catch
        {
            return string.Empty;
        }
    }

    private static bool IsWindowsShellOverlayProcess(IntPtr hwnd)
    {
        string procName = GetProcessName(hwnd);
        return procName is "StartMenuExperienceHost" or "SearchHost" or "ShellExperienceHost";
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        foreach (IntPtr hook in _hooks)
        {
            NativeMethods.UnhookWinEvent(hook);
        }
        _hooks.Clear();

        if (_delegateHandle.IsAllocated)
        {
            _delegateHandle.Free();
        }
    }
}
