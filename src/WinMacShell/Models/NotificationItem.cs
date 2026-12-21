using System.Globalization;
using System.Windows.Media;

namespace WinMacShell.Models;

public sealed class NotificationItem
{
    public uint Id { get; init; }
    public string AppId { get; init; } = string.Empty;
    public string AppName { get; init; } = string.Empty;
    public string Title { get; init; } = string.Empty;
    public string Body { get; init; } = string.Empty;
    public DateTimeOffset Timestamp { get; init; }
    public string TimeText => Timestamp.LocalDateTime.ToString("HH:mm", CultureInfo.InvariantCulture);
    public string DateGroup
    {
        get
        {
            DateTime date = Timestamp.LocalDateTime.Date;
            DateTime today = DateTime.Now.Date;
            if (date == today) return "Today";
            if (date == today.AddDays(-1)) return "Yesterday";
            return date.ToString("d MMM", CultureInfo.InvariantCulture);
        }
    }
    public bool HasBody => !string.IsNullOrWhiteSpace(Body);
    public ImageSource? AppIcon { get; init; }
    public bool IsAlarm { get; init; }
    public string LaunchUri { get; set; } = string.Empty;
}
