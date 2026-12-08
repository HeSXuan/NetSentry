using System.Collections.Specialized;
using System.Windows;
using System.Windows.Media;
using NetSentry.Models;

namespace NetSentry.Controls;

/// <summary>
/// Lightweight donut chart for the dashboard. It intentionally has no
/// interaction or animation dependencies so the background snapshots can
/// replace the slice collection without fighting the UI thread.
/// </summary>
public sealed class DonutChart : FrameworkElement
{
    public static readonly DependencyProperty SlicesProperty = DependencyProperty.Register(
        nameof(Slices), typeof(IEnumerable<ChartSlice>), typeof(DonutChart),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender, OnSlicesChanged));

    public static readonly DependencyProperty TrackBrushProperty = DependencyProperty.Register(
        nameof(TrackBrush), typeof(Brush), typeof(DonutChart),
        new FrameworkPropertyMetadata(new SolidColorBrush(Color.FromRgb(0x1B, 0x27, 0x40)),
            FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty RingThicknessProperty = DependencyProperty.Register(
        nameof(RingThickness), typeof(double), typeof(DonutChart),
        new FrameworkPropertyMetadata(16d, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty GapDegreesProperty = DependencyProperty.Register(
        nameof(GapDegrees), typeof(double), typeof(DonutChart),
        new FrameworkPropertyMetadata(2.5d, FrameworkPropertyMetadataOptions.AffectsRender));

    private INotifyCollectionChanged? _observed;

    public DonutChart()
    {
        Loaded += (_, _) => Attach(Slices);
        Unloaded += (_, _) => Detach();
        SnapsToDevicePixels = true;
    }

    public IEnumerable<ChartSlice>? Slices
    {
        get => (IEnumerable<ChartSlice>?)GetValue(SlicesProperty);
        set => SetValue(SlicesProperty, value);
    }

    public Brush TrackBrush
    {
        get => (Brush)GetValue(TrackBrushProperty);
        set => SetValue(TrackBrushProperty, value);
    }

    public double RingThickness
    {
        get => (double)GetValue(RingThicknessProperty);
        set => SetValue(RingThicknessProperty, value);
    }

    public double GapDegrees
    {
        get => (double)GetValue(GapDegreesProperty);
        set => SetValue(GapDegreesProperty, value);
    }

    private static void OnSlicesChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var chart = (DonutChart)d;
        chart.Detach();
        if (chart.IsLoaded)
        {
            chart.Attach(e.NewValue as IEnumerable<ChartSlice>);
        }
    }

    private void Attach(IEnumerable<ChartSlice>? slices)
    {
        Detach();
        if (slices is INotifyCollectionChanged notifier)
        {
            _observed = notifier;
            _observed.CollectionChanged += OnCollectionChanged;
        }

        InvalidateVisual();
    }

    private void Detach()
    {
        if (_observed is not null)
        {
            _observed.CollectionChanged -= OnCollectionChanged;
            _observed = null;
        }
    }

    private void OnCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e) => InvalidateVisual();

    protected override void OnRender(DrawingContext drawingContext)
    {
        base.OnRender(drawingContext);

        var width = ActualWidth;
        var height = ActualHeight;
        var thickness = Math.Max(4, RingThickness);
        var radius = Math.Max(0, Math.Min(width, height) / 2 - thickness / 2 - 2);
        if (radius <= 0)
        {
            return;
        }

        var center = new Point(width / 2, height / 2);
        drawingContext.DrawEllipse(null, new Pen(TrackBrush, thickness), center, radius, radius);

        var slices = Slices?.Where(s => s.Value > 0 && s.Brush is not null).ToList() ?? new List<ChartSlice>();
        var total = slices.Sum(s => s.Value);
        if (total <= 0)
        {
            return;
        }

        var startAngle = -90d;
        var gap = Math.Clamp(GapDegrees, 0, 12);
        foreach (var slice in slices)
        {
            var sweep = slice.Value / total * 360d;
            var visibleSweep = Math.Max(0, sweep - gap);
            if (visibleSweep <= 0.05)
            {
                startAngle += sweep;
                continue;
            }

            var pen = new Pen(slice.Brush, thickness)
            {
                StartLineCap = PenLineCap.Round,
                EndLineCap = PenLineCap.Round
            };

            if (visibleSweep >= 359.5)
            {
                drawingContext.DrawEllipse(null, pen, center, radius, radius);
            }
            else
            {
                var geometry = new StreamGeometry();
                using (var context = geometry.Open())
                {
                    var start = PointOnCircle(center, radius, startAngle);
                    var end = PointOnCircle(center, radius, startAngle + visibleSweep);
                    context.BeginFigure(start, false, false);
                    context.ArcTo(end, new Size(radius, radius), 0, visibleSweep > 180,
                        SweepDirection.Clockwise, true, false);
                }

                geometry.Freeze();
                drawingContext.DrawGeometry(null, pen, geometry);
            }

            startAngle += sweep;
        }
    }

    private static Point PointOnCircle(Point center, double radius, double angleDegrees)
    {
        var radians = angleDegrees * Math.PI / 180d;
        return new Point(center.X + radius * Math.Cos(radians), center.Y + radius * Math.Sin(radians));
    }
}
