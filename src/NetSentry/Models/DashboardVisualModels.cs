using System.Windows.Media;

namespace NetSentry.Models;

public sealed class ChartSlice
{
    public string Label { get; set; } = string.Empty;
    public double Value { get; set; }
    public Brush Brush { get; set; } = System.Windows.Media.Brushes.Transparent;
    public string ValueText => Value.ToString("0");
}

public sealed class ProcessBar
{
    public string Name { get; set; } = string.Empty;
    public int Count { get; set; }
    public double BarWidth { get; set; }
    public Brush Brush { get; set; } = System.Windows.Media.Brushes.Transparent;
    public string CountText => Count.ToString();
}
