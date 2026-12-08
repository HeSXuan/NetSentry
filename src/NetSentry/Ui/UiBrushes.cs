using System.Windows.Media;
using NetSentry.Core.Models;

namespace NetSentry.Ui;

public static class UiBrushes
{
    public static readonly Brush Accent = Create("#4EE1C1");
    public static readonly Brush AccentBlue = Create("#6C8CFF");
    public static readonly Brush TextPrimary = Create("#F2F6FF");
    public static readonly Brush TextSecondary = Create("#94A3C0");
    public static readonly Brush TextMuted = Create("#647392");
    public static readonly Brush Safe = Create("#43D9A3");
    public static readonly Brush Success = Safe;
    public static readonly Brush Low = Create("#57C7FF");
    public static readonly Brush Medium = Create("#FFB454");
    public static readonly Brush Warning = Medium;
    public static readonly Brush High = Create("#FF8A5C");
    public static readonly Brush Critical = Create("#FF5C7A");
    public static readonly Brush Border = Create("#243149");
    public static readonly Brush Purple = Create("#A78BFA");

    public static Brush ForRisk(string? key) => key switch
    {
        "safe" => Safe,
        "low" => Low,
        "medium" => Medium,
        "high" => High,
        "critical" => Critical,
        _ => TextSecondary
    };

    public static Brush ForRiskTint(string? key)
    {
        var color = ((SolidColorBrush)ForRisk(key)).Color;
        return Create(Color.FromArgb(30, color.R, color.G, color.B));
    }

    public static Brush ForSeverity(FindingSeverity severity) => severity switch
    {
        FindingSeverity.Critical => Critical,
        FindingSeverity.High => High,
        FindingSeverity.Medium => Medium,
        FindingSeverity.Low => Low,
        _ => TextSecondary
    };

    public static Brush ForSeverityTint(FindingSeverity severity)
    {
        var color = ((SolidColorBrush)ForSeverity(severity)).Color;
        return Create(Color.FromArgb(30, color.R, color.G, color.B));
    }

    public static Brush ForCategory(string? key) => key switch
    {
        "vpn" => AccentBlue,
        "mesh" => Purple,
        "corporate" => Medium,
        "anonym" => High,
        "debug" => Low,
        "booster" => Create("#F8A5C2"),
        _ => Accent
    };

    public static Brush ForState(string? state) => state switch
    {
        "ESTABLISHED" => Safe,
        "LISTEN" => AccentBlue,
        "TIME_WAIT" => TextMuted,
        "SYN_SENT" => Medium,
        "CLOSE_WAIT" => High,
        _ => TextSecondary
    };

    public static Brush Create(string hex)
    {
        var color = (Color)ColorConverter.ConvertFromString(hex);
        return Create(color);
    }

    public static Brush Create(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }
}
