namespace WinMacShell.Models;

public sealed class PinnedAppItem
{
    public string Name { get; set; } = string.Empty;
    public string ExecutablePath { get; set; } = string.Empty;
    public string Arguments { get; set; } = string.Empty;
    public string AppUserModelId { get; set; } = string.Empty;
    public string ShortcutPath { get; set; } = string.Empty;
}

public sealed class TopBarLeftConfig
{
    public bool ShowExplorerShortcut { get; set; } = true;
    public bool ShowSettingsShortcut { get; set; } = true;
    public bool ShowTaskManagerShortcut { get; set; } = true;
    public bool ShowTerminalShortcut { get; set; } = true;
    public bool ShowCpuUsage { get; set; } = true;
    public bool ShowRamUsage { get; set; } = true;
    public bool ShowGpuUsage { get; set; } = true;
    public bool ShowStatusDots { get; set; } = true;

    public void ResetDefaults()
    {
        ShowExplorerShortcut = true;
        ShowSettingsShortcut = true;
        ShowTaskManagerShortcut = true;
        ShowTerminalShortcut = true;
        ShowCpuUsage = true;
        ShowRamUsage = true;
        ShowGpuUsage = true;
        ShowStatusDots = true;
    }
}

public sealed class DisplaysConfig
{
    public bool MenuBarOnAllDisplays { get; set; } = true;
    public bool DockFollowsCursor { get; set; } = true;

    public void ResetDefaults()
    {
        MenuBarOnAllDisplays = true;
        DockFollowsCursor = true;
    }
}

public sealed class AppConfig
{
    public List<PinnedAppItem> PinnedApps { get; set; } = new();
    public bool AutoHideDock { get; set; } = true;
    public bool HasImportedTaskbarPins { get; set; }
    public TopBarLeftConfig TopBarLeft { get; set; } = new();
    public DisplaysConfig Displays { get; set; } = new();
}
