using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;
using NetSentry.Ui;

namespace NetSentry.Controls;

public sealed class ScoreRing : FrameworkElement
{
    public static readonly DependencyProperty ScoreProperty = DependencyProperty.Register(
        nameof(Score), typeof(double), typeof(ScoreRing),
        new FrameworkPropertyMetadata(0d, FrameworkPropertyMetadataOptions.AffectsRender, OnScoreChanged));

    public static readonly DependencyProperty RingBrushProperty = DependencyProperty.Register(
        nameof(RingBrush), typeof(Brush), typeof(ScoreRing),
        new FrameworkPropertyMetadata(UiBrushes.Accent, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty TrackBrushProperty = DependencyProperty.Register(
        nameof(TrackBrush), typeof(Brush), typeof(ScoreRing),
        new FrameworkPropertyMetadata(UiBrushes.Create("#FF1C2942"), FrameworkPropertyMetadataOptions.AffectsRender));

    private static readonly DependencyProperty DisplayedScoreProperty = DependencyProperty.Register(
        nameof(DisplayedScore), typeof(double), typeof(ScoreRing),
        new FrameworkPropertyMetadata(0d, FrameworkPropertyMetadataOptions.AffectsRender));

    public ScoreRing()
    {
        Loaded += (_, _) => AnimateTo(Score);
        UseLayoutRounding = true;
    }

    public double Score
    {
        get => (double)GetValue(ScoreProperty);
        set => SetValue(ScoreProperty, value);
    }

    public Brush RingBrush
    {
        get => (Brush)GetValue(RingBrushProperty);
        set => SetValue(RingBrushProperty, value);
    }

    public Brush TrackBrush
    {
        get => (Brush)GetValue(TrackBrushProperty);
        set => SetValue(TrackBrushProperty, value);
    }

    public double DisplayedScore
    {
        get => (double)GetValue(DisplayedScoreProperty);
        private set => SetValue(DisplayedScoreProperty, value);
    }

    private static void OnScoreChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is ScoreRing ring)
        {
            ring.AnimateTo((double)e.NewValue);
        }
    }

    private void AnimateTo(double target)
    {
        var from = DisplayedScore;
        BeginAnimation(DisplayedScoreProperty, null);
        if (Math.Abs(from - target) < 0.1)
        {
            BeginAnimation(DisplayedScoreProperty, new DoubleAnimation(target, TimeSpan.FromMilliseconds(1)));
            return;
        }

        var animation = new DoubleAnimation(from, target, TimeSpan.FromMilliseconds(720))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
            FillBehavior = FillBehavior.HoldEnd
        };
        BeginAnimation(DisplayedScoreProperty, animation);
    }

    protected override void OnRender(DrawingContext drawingContext)
    {
        base.OnRender(drawingContext);
        var size = Math.Min(ActualWidth, ActualHeight);
        if (size < 20)
        {
            return;
        }

        var center = new Point(ActualWidth / 2, ActualHeight / 2);
        var thickness = Math.Max(8, size * 0.058);
        var radius = size / 2 - thickness * 1.75;
        var trackPen = new Pen(TrackBrush, thickness)
        {
            StartLineCap = PenLineCap.Round,
            EndLineCap = PenLineCap.Round
        };
        drawingContext.DrawEllipse(null, trackPen, center, radius, radius);

        // Tick marks along the 270-degree gauge.
        var tickPen = new Pen(TrackBrush, 1.2) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
        for (var i = 0; i <= 36; i++)
        {
            var angle = 135 + 270d * i / 36;
            var outer = PointOnCircle(center, radius + thickness * 1.1, angle);
            var inner = PointOnCircle(center, radius + thickness * 1.42, angle);
            drawingContext.DrawLine(tickPen, inner, outer);
        }

        var percentage = Math.Clamp(DisplayedScore / 100d, 0, 1);
        if (percentage <= 0.002)
        {
            return;
        }

        var sweep = 270d * percentage;
        var start = PointOnCircle(center, radius, 135);
        var end = PointOnCircle(center, radius, 135 + sweep);
        var geometry = BuildArc(center, radius, start, end, sweep);
        if (geometry is null)
        {
            return;
        }

        drawingContext.PushOpacity(0.18);
        drawingContext.DrawGeometry(null, new Pen(RingBrush, thickness * 2.1)
        {
            StartLineCap = PenLineCap.Round,
            EndLineCap = PenLineCap.Round
        }, geometry);
        drawingContext.Pop();

        drawingContext.DrawGeometry(null, new Pen(RingBrush, thickness)
        {
            StartLineCap = PenLineCap.Round,
            EndLineCap = PenLineCap.Round
        }, geometry);
        drawingContext.DrawEllipse(RingBrush, null, end, thickness * 0.55, thickness * 0.55);
    }

    protected override void OnRenderSizeChanged(SizeChangedInfo sizeInfo)
    {
        base.OnRenderSizeChanged(sizeInfo);
        InvalidateVisual();
    }

    private static StreamGeometry? BuildArc(Point center, double radius, Point start, Point end, double sweep)
    {
        if (sweep <= 0.01)
        {
            return null;
        }

        var geometry = new StreamGeometry();
        using (var context = geometry.Open())
        {
            context.BeginFigure(start, false, false);
            context.ArcTo(end, new Size(radius, radius), 0, sweep > 180,
                SweepDirection.Clockwise, true, false);
        }

        geometry.Freeze();
        return geometry;
    }

    private static Point PointOnCircle(Point center, double radius, double angleDegrees)
    {
        var radians = angleDegrees * Math.PI / 180d;
        return new Point(center.X + radius * Math.Cos(radians), center.Y + radius * Math.Sin(radians));
    }
}
