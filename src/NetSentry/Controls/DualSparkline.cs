using System.Collections.Specialized;
using System.Windows;
using System.Windows.Media;
using NetSentry.Ui;

namespace NetSentry.Controls;

public sealed class DualSparkline : FrameworkElement
{
    public static readonly DependencyProperty DownloadValuesProperty = DependencyProperty.Register(
        nameof(DownloadValues), typeof(IEnumerable<double>), typeof(DualSparkline),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender, OnSeriesChanged));

    public static readonly DependencyProperty UploadValuesProperty = DependencyProperty.Register(
        nameof(UploadValues), typeof(IEnumerable<double>), typeof(DualSparkline),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender, OnSeriesChanged));

    public static readonly DependencyProperty DownloadBrushProperty = DependencyProperty.Register(
        nameof(DownloadBrush), typeof(Brush), typeof(DualSparkline),
        new FrameworkPropertyMetadata(UiBrushes.Accent, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty UploadBrushProperty = DependencyProperty.Register(
        nameof(UploadBrush), typeof(Brush), typeof(DualSparkline),
        new FrameworkPropertyMetadata(UiBrushes.AccentBlue, FrameworkPropertyMetadataOptions.AffectsRender));

    public DualSparkline()
    {
        ClipToBounds = true;
        SnapsToDevicePixels = true;
        Loaded += (_, _) => AttachSeries();
        Unloaded += (_, _) => DetachSeries();
    }

    public IEnumerable<double>? DownloadValues
    {
        get => (IEnumerable<double>?)GetValue(DownloadValuesProperty);
        set => SetValue(DownloadValuesProperty, value);
    }

    public IEnumerable<double>? UploadValues
    {
        get => (IEnumerable<double>?)GetValue(UploadValuesProperty);
        set => SetValue(UploadValuesProperty, value);
    }

    public Brush DownloadBrush
    {
        get => (Brush)GetValue(DownloadBrushProperty);
        set => SetValue(DownloadBrushProperty, value);
    }

    public Brush UploadBrush
    {
        get => (Brush)GetValue(UploadBrushProperty);
        set => SetValue(UploadBrushProperty, value);
    }

    private static void OnSeriesChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not DualSparkline chart)
        {
            return;
        }

        if (e.OldValue is INotifyCollectionChanged oldCollection)
        {
            oldCollection.CollectionChanged -= chart.OnCollectionChanged;
        }

        if (e.NewValue is INotifyCollectionChanged newCollection)
        {
            newCollection.CollectionChanged += chart.OnCollectionChanged;
        }

        chart.InvalidateVisual();
    }

    private void AttachSeries()
    {
        if (DownloadValues is INotifyCollectionChanged download)
        {
            download.CollectionChanged -= OnCollectionChanged;
            download.CollectionChanged += OnCollectionChanged;
        }

        if (UploadValues is INotifyCollectionChanged upload)
        {
            upload.CollectionChanged -= OnCollectionChanged;
            upload.CollectionChanged += OnCollectionChanged;
        }
    }

    private void DetachSeries()
    {
        if (DownloadValues is INotifyCollectionChanged download)
        {
            download.CollectionChanged -= OnCollectionChanged;
        }

        if (UploadValues is INotifyCollectionChanged upload)
        {
            upload.CollectionChanged -= OnCollectionChanged;
        }
    }

    private void OnCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext drawingContext)
    {
        base.OnRender(drawingContext);

        var width = ActualWidth;
        var height = ActualHeight;
        if (width < 20 || height < 20)
        {
            return;
        }

        var download = DownloadValues?.ToArray() ?? Array.Empty<double>();
        var upload = UploadValues?.ToArray() ?? Array.Empty<double>();
        var max = Math.Max(download.DefaultIfEmpty(0).Max(), upload.DefaultIfEmpty(0).Max());
        if (max <= 0)
        {
            max = 1;
        }

        max *= 1.18;
        var left = 2d;
        var right = width - 4;
        var top = 8d;
        var bottom = height - 10;

        var gridPen = new Pen(UiBrushes.Create("#FF1B2740"), 1)
        {
            DashStyle = new DashStyle(new double[] { 2, 5 }, 0)
        };
        for (var i = 0; i < 3; i++)
        {
            var y = top + (bottom - top) * i / 2d;
            drawingContext.DrawLine(gridPen, new Point(left, y), new Point(right, y));
        }

        DrawSeries(drawingContext, download, left, right, top, bottom, max, DownloadBrush, true);
        DrawSeries(drawingContext, upload, left, right, top, bottom, max, UploadBrush, false);
    }

    private static void DrawSeries(
        DrawingContext dc,
        double[] values,
        double left,
        double right,
        double top,
        double bottom,
        double max,
        Brush brush,
        bool fill)
    {
        if (values.Length == 0)
        {
            return;
        }

        var chartWidth = right - left;
        var chartHeight = bottom - top;
        var points = new Point[values.Length];
        var step = values.Length == 1 ? 0 : chartWidth / (values.Length - 1);
        for (var i = 0; i < values.Length; i++)
        {
            var normalized = Math.Clamp(values[i] / max, 0, 1);
            var x = values.Length == 1 ? right : left + step * i;
            var y = bottom - normalized * chartHeight;
            points[i] = new Point(x, y);
        }

        if (fill && values.Length > 1 && brush is SolidColorBrush solid)
        {
            var area = new StreamGeometry();
            using (var context = area.Open())
            {
                context.BeginFigure(new Point(points[0].X, bottom), true, true);
                context.LineTo(points[0], true, false);
                AddSmoothCurve(context, points);
                context.LineTo(new Point(points[^1].X, bottom), true, false);
            }

            area.Freeze();
            var fillBrush = new LinearGradientBrush(
                Color.FromArgb(58, solid.Color.R, solid.Color.G, solid.Color.B),
                Color.FromArgb(0, solid.Color.R, solid.Color.G, solid.Color.B),
                new Point(0, 0),
                new Point(0, 1));
            fillBrush.Freeze();
            dc.DrawGeometry(fillBrush, null, area);
        }

        if (points.Length > 1)
        {
            var line = new StreamGeometry();
            using (var context = line.Open())
            {
                context.BeginFigure(points[0], false, false);
                AddSmoothCurve(context, points);
            }

            line.Freeze();
            var pen = new Pen(brush, fill ? 2.2 : 1.6)
            {
                StartLineCap = PenLineCap.Round,
                EndLineCap = PenLineCap.Round,
                LineJoin = PenLineJoin.Round
            };
            dc.DrawGeometry(null, pen, line);
        }

        var last = points[^1];
        if (brush is SolidColorBrush lastSolid)
        {
            var glow = new SolidColorBrush(Color.FromArgb(40, lastSolid.Color.R, lastSolid.Color.G, lastSolid.Color.B));
            glow.Freeze();
            dc.DrawEllipse(glow, null, last, 6, 6);
        }

        dc.DrawEllipse(brush, null, last, 3, 3);
    }

    private static void AddSmoothCurve(StreamGeometryContext context, Point[] points)
    {
        if (points.Length < 2)
        {
            return;
        }

        for (var i = 1; i < points.Length; i++)
        {
            var p0 = points[Math.Max(i - 2, 0)];
            var p1 = points[i - 1];
            var p2 = points[i];
            var p3 = points[Math.Min(i + 1, points.Length - 1)];
            var control1 = new Point(p1.X + (p2.X - p0.X) / 6, p1.Y + (p2.Y - p0.Y) / 6);
            var control2 = new Point(p2.X - (p3.X - p1.X) / 6, p2.Y - (p3.Y - p1.Y) / 6);
            context.BezierTo(control1, control2, p2, true, false);
        }
    }
}
