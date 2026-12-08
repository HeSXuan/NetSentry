using System.Globalization;
using System.Windows.Data;
using System.Windows.Media;
using NetSentry.Core.Models;
using NetSentry.Ui;

namespace NetSentry.Converters;

public sealed class SeverityToBrushConverter : IValueConverter
{
    public bool UseTint { get; set; }

    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        if (value is not FindingSeverity severity)
        {
            severity = FindingSeverity.Info;
        }

        return UseTint ? UiBrushes.ForSeverityTint(severity) : UiBrushes.ForSeverity(severity);
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        Binding.DoNothing;
}
