using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using WinMacShell.Core.Interop;
using WinMacShell.Core.Services;
using WinMacShell.Models;
using WinMacShell.Persistence;

namespace WinMacShell.Views;

public partial class SettingsWindow : Window
{
    private readonly ConfigManager _configManager;
    private readonly NotificationService _notificationService;
    private bool _loading;

    public SettingsWindow(ConfigManager configManager, NotificationService notificationService)
    {
        _configManager = configManager;
        _notificationService = notificationService;

        InitializeComponent();
        LoadFromConfig();
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        IntPtr hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd != IntPtr.Zero)
        {
            int darkMode = 1;
            NativeMethods.DwmSetWindowAttribute(hwnd, NativeMethods.DWMWA_USE_IMMERSIVE_DARK_MODE, ref darkMode, sizeof(int));
            int ncrp = NativeMethods.DWMNCRP_DISABLED;
            NativeMethods.DwmSetWindowAttribute(hwnd, NativeMethods.DWMWA_NCRENDERING_POLICY, ref ncrp, sizeof(int));
            int cornerPref = NativeMethods.DWMWCP_DONOTROUND;
            NativeMethods.DwmSetWindowAttribute(hwnd, NativeMethods.DWMWA_WINDOW_CORNER_PREFERENCE, ref cornerPref, sizeof(int));
            int borderNone = NativeMethods.DWMWA_COLOR_NONE;
            NativeMethods.DwmSetWindowAttribute(hwnd, NativeMethods.DWMWA_BORDER_COLOR, ref borderNone, sizeof(int));
        }
    }

    private void LoadFromConfig()
    {
        _loading = true;
        TopBarLeftConfig cfg = _configManager.Config.TopBarLeft;

        ToggleExplorer.IsChecked = cfg.ShowExplorerShortcut;
        ToggleSettings.IsChecked = cfg.ShowSettingsShortcut;
        ToggleTaskManager.IsChecked = cfg.ShowTaskManagerShortcut;
        ToggleTerminal.IsChecked = cfg.ShowTerminalShortcut;
        ToggleCpu.IsChecked = cfg.ShowCpuUsage;
        ToggleRam.IsChecked = cfg.ShowRamUsage;
        ToggleGpu.IsChecked = cfg.ShowGpuUsage;
        ToggleStatusDots.IsChecked = cfg.ShowStatusDots;
        ToggleMenuBarAllDisplays.IsChecked = _configManager.Config.Displays.MenuBarOnAllDisplays;
        ToggleDockFollowsCursor.IsChecked = _configManager.Config.Displays.DockFollowsCursor;

        _loading = false;
        UpdatePreview(cfg);
    }

    private void SettingToggle_Click(object sender, RoutedEventArgs e)
    {
        if (_loading) return;

        TopBarLeftConfig cfg = _configManager.Config.TopBarLeft;
        cfg.ShowExplorerShortcut = ToggleExplorer.IsChecked == true;
        cfg.ShowSettingsShortcut = ToggleSettings.IsChecked == true;
        cfg.ShowTaskManagerShortcut = ToggleTaskManager.IsChecked == true;
        cfg.ShowTerminalShortcut = ToggleTerminal.IsChecked == true;
        cfg.ShowCpuUsage = ToggleCpu.IsChecked == true;
        cfg.ShowRamUsage = ToggleRam.IsChecked == true;
        cfg.ShowGpuUsage = ToggleGpu.IsChecked == true;
        cfg.ShowStatusDots = ToggleStatusDots.IsChecked == true;

        DisplaysConfig displays = _configManager.Config.Displays;
        displays.MenuBarOnAllDisplays = ToggleMenuBarAllDisplays.IsChecked == true;
        displays.DockFollowsCursor = ToggleDockFollowsCursor.IsChecked == true;

        UpdatePreview(cfg);
        _configManager.Save();
    }

    private void UpdatePreview(TopBarLeftConfig cfg)
    {
        bool anyShortcut = cfg.ShowExplorerShortcut || cfg.ShowSettingsShortcut ||
                           cfg.ShowTaskManagerShortcut || cfg.ShowTerminalShortcut;
        bool anyMonitor = cfg.ShowCpuUsage || cfg.ShowRamUsage || cfg.ShowGpuUsage;

        PreviewShortcutsSep.Visibility = anyShortcut ? Visibility.Visible : Visibility.Collapsed;
        PreviewExplorerIcon.Visibility = cfg.ShowExplorerShortcut ? Visibility.Visible : Visibility.Collapsed;
        PreviewSettingsIcon.Visibility = cfg.ShowSettingsShortcut ? Visibility.Visible : Visibility.Collapsed;
        PreviewTaskMgrIcon.Visibility = cfg.ShowTaskManagerShortcut ? Visibility.Visible : Visibility.Collapsed;
        PreviewTerminalIcon.Visibility = cfg.ShowTerminalShortcut ? Visibility.Visible : Visibility.Collapsed;

        PreviewMonitorsSep.Visibility = anyMonitor ? Visibility.Visible : Visibility.Collapsed;
        PreviewCpuGroup.Visibility = cfg.ShowCpuUsage ? Visibility.Visible : Visibility.Collapsed;
        PreviewRamGroup.Visibility = cfg.ShowRamUsage ? Visibility.Visible : Visibility.Collapsed;
        PreviewGpuGroup.Visibility = cfg.ShowGpuUsage ? Visibility.Visible : Visibility.Collapsed;

        PreviewSepCpuRam.Visibility = (cfg.ShowCpuUsage && (cfg.ShowRamUsage || cfg.ShowGpuUsage))
            ? Visibility.Visible
            : Visibility.Collapsed;
        PreviewSepRamGpu.Visibility = (cfg.ShowRamUsage && cfg.ShowGpuUsage)
            ? Visibility.Visible
            : Visibility.Collapsed;

        Visibility dotVis = cfg.ShowStatusDots ? Visibility.Visible : Visibility.Collapsed;
        PreviewCpuDot.Visibility = dotVis;
        PreviewRamDot.Visibility = dotVis;
        PreviewGpuDot.Visibility = dotVis;

        ToggleStatusDots.IsEnabled = anyMonitor;
    }

    private void ResetDefaults_Click(object sender, RoutedEventArgs e)
    {
        _configManager.Config.TopBarLeft.ResetDefaults();
        _configManager.Config.Displays.ResetDefaults();
        LoadFromConfig();
        _configManager.Save();
    }

    private void SendTestNotification_Click(object sender, RoutedEventArgs e)
    {
        _notificationService.TriggerTestNotification();
    }

    private void Header_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState == MouseButtonState.Pressed)
        {
            DragMove();
        }
    }

    private void Window_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            Close();
        }
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();
}
