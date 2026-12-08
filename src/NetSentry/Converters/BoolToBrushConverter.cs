using System.Globalization;
using System.Windows.Data;
using System.Windows.Media;
using NetSentry.Ui;

namespace NetSentry.Converters;

public sealed class BoolToBrushConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
        value is true ? UiBrushes.Success : UiBrushes.TextMuted;

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        Binding.DoNothing;
}
