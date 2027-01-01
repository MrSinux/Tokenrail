using System.Windows;
using System.Windows.Media;
using Tokenrail.Rendering;

namespace Tokenrail.Views;

/// <summary>
/// A usage ring with the provider's logo in the middle. One value draws a single ring; several
/// draw concentric rings (outermost first), like the plan's session and weekly limits. Arcs
/// spring to new values, and the ring swells slightly while highlighted.
/// </summary>
public sealed class RingControl : FrameworkElement
{
    public static readonly DependencyProperty ValuesProperty = DependencyProperty.Register(
        nameof(Values), typeof(IReadOnlyList<double>), typeof(RingControl), new PropertyMetadata(null, (d, _) => ((RingControl)d).OnValuesChanged()));
    public static readonly DependencyProperty ColorsProperty = DependencyProperty.Register(
        nameof(Colors), typeof(IReadOnlyList<Color>), typeof(RingControl), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty LogoProperty = DependencyProperty.Register(
        nameof(Logo), typeof(Geometry), typeof(RingControl), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty LogoBrushProperty = DependencyProperty.Register(
        nameof(LogoBrush), typeof(Brush), typeof(RingControl), new FrameworkPropertyMetadata(Brushes.White, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty TrackProperty = DependencyProperty.Register(
        nameof(Track), typeof(Brush), typeof(RingControl), new FrameworkPropertyMetadata(Brushes.Gray, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty HighlightProperty = DependencyProperty.Register(
        nameof(Highlight), typeof(bool), typeof(RingControl), new PropertyMetadata(false, (d, _) => ((RingControl)d).OnHighlightChanged()));
    public static readonly DependencyProperty DimProperty = DependencyProperty.Register(
        nameof(Dim), typeof(bool), typeof(RingControl), new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsRender));

    public IReadOnlyList<double>? Values { get => (IReadOnlyList<double>?)GetValue(ValuesProperty); set => SetValue(ValuesProperty, value); }
    public IReadOnlyList<Color>? Colors { get => (IReadOnlyList<Color>?)GetValue(ColorsProperty); set => SetValue(ColorsProperty, value); }
    public Geometry? Logo { get => (Geometry?)GetValue(LogoProperty); set => SetValue(LogoProperty, value); }
    public Brush LogoBrush { get => (Brush)GetValue(LogoBrushProperty); set => SetValue(LogoBrushProperty, value); }
    /// <summary>The thin full circle each arc runs along.</summary>
    public Brush Track { get => (Brush)GetValue(TrackProperty); set => SetValue(TrackProperty, value); }
    public bool Highlight { get => (bool)GetValue(HighlightProperty); set => SetValue(HighlightProperty, value); }
    public bool Dim { get => (bool)GetValue(DimProperty); set => SetValue(DimProperty, value); }

    private readonly List<Spring> _arcs = [];
    private readonly Spring _swell = new(0, 26, 0.55, 0.002);
    private readonly Func<double, bool> _frame;

    public RingControl()
    {
        _frame = Frame;
        Loaded += (_, _) => AnimationLoop.Run(_frame);
    }

    private void OnValuesChanged()
    {
        var values = Values ?? Array.Empty<double>();
        while (_arcs.Count > values.Count) _arcs.RemoveAt(_arcs.Count - 1);
        while (_arcs.Count < values.Count) _arcs.Add(new Spring(0, 9, 0.92, 0.0005));
        for (var i = 0; i < values.Count; i++) _arcs[i].Target = Math.Clamp(values[i], 0, 1);
        AnimationLoop.Run(_frame);
        InvalidateVisual();
    }

    private void OnHighlightChanged()
    {
        _swell.Target = Highlight ? 1 : 0;
        AnimationLoop.Run(_frame);
    }

    private bool Frame(double dt)
    {
        var moving = _swell.Step(dt);
        foreach (var a in _arcs) moving |= a.Step(dt);
        InvalidateVisual();
        return moving;
    }

    protected override void OnRender(DrawingContext dc)
    {
        var size = Math.Min(ActualWidth, ActualHeight);
        if (size <= 0) return;
        var c = new Point(ActualWidth / 2, ActualHeight / 2);
        var swell = 1 + 0.08 * _swell.Value;
        dc.PushTransform(new ScaleTransform(swell, swell, c.X, c.Y));
        if (Dim) dc.PushOpacity(0.5);

        var count = Math.Max(1, _arcs.Count);
        var stroke = count == 1 ? 4.0 : 2.8;
        var step = stroke + 1.3;
        var outer = size / 2 - stroke / 2;
        var track = new Pen(Track, 1);
        for (var i = 0; i < count; i++)
        {
            var r = outer - i * step;
            if (r <= stroke) break;
            dc.DrawEllipse(null, track, c, r, r);
            if (i >= _arcs.Count) continue;
            var fraction = Math.Clamp(_arcs[i].Value, 0, 1);
            if (fraction <= 0.002) continue;
            var color = Colors is { Count: > 0 } cs ? cs[Math.Min(i, cs.Count - 1)] : System.Windows.Media.Colors.White;
            var pen = new Pen(new SolidColorBrush(color), stroke) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
            if (fraction >= 0.999)
            {
                dc.DrawEllipse(null, pen, c, r, r);
                continue;
            }
            var angle = fraction * 2 * Math.PI;
            var start = new Point(c.X, c.Y - r);
            var end = new Point(c.X + r * Math.Sin(angle), c.Y - r * Math.Cos(angle));
            var g = new StreamGeometry();
            using (var ctx = g.Open())
            {
                ctx.BeginFigure(start, false, false);
                ctx.ArcTo(end, new Size(r, r), 0, fraction > 0.5, SweepDirection.Clockwise, true, false);
            }
            dc.DrawGeometry(null, pen, g);
        }

        if (Logo is { } logo)
        {
            var inner = outer - (count - 1) * step - stroke / 2;
            var logoSize = count == 1 ? size * 0.42 : Math.Max(8, inner * 2 * 0.8);
            var k = logoSize / 24.0;
            dc.PushTransform(new MatrixTransform(k, 0, 0, k, c.X - logoSize / 2, c.Y - logoSize / 2));
            dc.DrawGeometry(LogoBrush, null, logo);
            dc.Pop();
        }

        if (Dim) dc.Pop();
        dc.Pop();
    }
}
