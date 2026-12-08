using System.Globalization;
using System.Windows.Data;
using NetSentry.Ui;

namespace NetSentry.Converters;

public sealed class CategoryToBrushConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
        UiBrushes.ForCategory(value as string);

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        Binding.DoNothing;
}
