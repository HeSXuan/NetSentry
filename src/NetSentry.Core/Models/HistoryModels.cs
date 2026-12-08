using System.Text.Json.Serialization;

namespace NetSentry.Core.Models;

public sealed class HistoryEvent
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public DateTime Timestamp { get; set; } = DateTime.Now;
    public string Category { get; set; } = "监测";
    public string Severity { get; set; } = "info";
    public string Title { get; set; } = string.Empty;
    public string Detail { get; set; } = string.Empty;

    [JsonIgnore]
    public string TimeText => Timestamp.ToString("HH:mm:ss");

    [JsonIgnore]
    public string DateText => Timestamp.ToString("yyyy-MM-dd");

    [JsonIgnore]
    public string DateTimeText => Timestamp.ToString("yyyy-MM-dd HH:mm:ss");

    [JsonIgnore]
    public string SeverityText => Severity switch
    {
        "critical" => "严重",
        "high" => "高",
        "medium" => "中",
        "low" => "低",
        _ => "提示"
    };
}

public sealed class AppSettings
{
    public int RefreshSeconds { get; set; } = 3;
    public bool StartMonitoringOnLaunch { get; set; } = true;
    public bool MinimizeToTray { get; set; } = true;
    public bool AutoEgressCheck { get; set; } = false;
    public int EgressCheckMinutes { get; set; } = 10;
    public bool NotifyOnChange { get; set; } = true;
    public bool ShowInformationalFindings { get; set; } = true;
    public bool BackgroundGuard { get; set; } = false;
    public bool BackgroundGuardConfigured { get; set; } = false;
}
