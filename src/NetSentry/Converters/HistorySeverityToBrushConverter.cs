using System.Globalization;
using System.Windows.Data;
using NetSentry.Ui;

namespace NetSentry.Converters;

public sealed class HistorySeverityToBrushConverter : IValueConverter
{
    public bool UseTint { get; set; }

    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        var key = value as string ?? "info";
        return UseTint ? UiBrushes.ForRiskTint(key) : UiBrushes.ForRisk(key);
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        Binding.DoNothing;
}
