using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using CheeseBoard.Core.Values;
using CheeseBoard.Simulation;
using CheeseSolutions.Avalonia;

namespace CheeseBoard.App.Schematic;

/// <summary>
/// A rolling oscilloscope: the probes' traces over the last <see cref="Window"/> simulated seconds, newest at the right,
/// each in a lane of its own scaled to fit, in the theme's series colours (a probe's colour index picks the series).
/// </summary>
public sealed class ScopeView : Control
{
    public static readonly StyledProperty<ScopeTrace?> TraceProperty = AvaloniaProperty.Register<ScopeView, ScopeTrace?>(nameof(Trace));

    public static readonly StyledProperty<double> WindowProperty = AvaloniaProperty.Register<ScopeView, double>(nameof(Window), 5e-3);

    /// <summary>Each probe's colour index (the probe list), in trace order.</summary>
    public static readonly StyledProperty<IReadOnlyList<ProbeItem>?> ProbesProperty =
        AvaloniaProperty.Register<ScopeView, IReadOnlyList<ProbeItem>?>(nameof(Probes));

    static ScopeView() => AffectsRender<ScopeView>(TraceProperty, WindowProperty, ProbesProperty);

    public ScopeView() => ActualThemeVariantChanged += (_, _) => InvalidateVisual();

    public ScopeTrace? Trace
    {
        get => GetValue(TraceProperty);
        set => SetValue(TraceProperty, value);
    }

    public double Window
    {
        get => GetValue(WindowProperty);
        set => SetValue(WindowProperty, value);
    }

    public IReadOnlyList<ProbeItem>? Probes
    {
        get => GetValue(ProbesProperty);
        set => SetValue(ProbesProperty, value);
    }

    private IBrush Brush(string key) => this.TryFindResource(key, ActualThemeVariant, out var v) && v is IBrush b ? b : Brushes.Gray;

    /// <summary>The trace colour of a probe's colour index.</summary>
    public static string ColourKey(int index) => ThemeKeys.Series(index % 8);

    public override void Render(DrawingContext context)
    {
        var dc = context;
        var bounds = new Rect(Bounds.Size);
        var plot = new Rect(54, 6, Math.Max(10, bounds.Width - 60), Math.Max(10, bounds.Height - 24));
        var grid = new Pen(Brush(ThemeKeys.Border), 1);
        var muted = Brush(ThemeKeys.TextMuted);
        dc.FillRectangle(Brush(ThemeKeys.Background), plot);
        for (var i = 0; i <= 10; ++i)
        {
            var x = plot.Left + plot.Width * i / 10;
            dc.DrawLine(grid, new Point(x, plot.Top), new Point(x, plot.Bottom));
        }
        for (var i = 0; i <= 4; ++i)
        {
            var y = plot.Top + plot.Height * i / 4;
            dc.DrawLine(grid, new Point(plot.Left, y), new Point(plot.Right, y));
        }
        Text(dc, $"{ValueText.Format(Window / 10, Unit.Second)}/div", new Point(plot.Right, plot.Bottom + 3), muted, right: true);

        if (Trace is not { Times.Length: > 1 } trace)
        {
            Text(dc, "Run the simulation and click nets with Probe to see them here", new Point(plot.Left + 8, plot.Top + 6), muted);
            return;
        }
        // A lane per probe, each scaled to its own range (a 5 V bias and a 0.1 V signal both readable).
        var end = trace.Times[^1];
        var lanes = trace.Values.Length;
        for (var p = 0; p < lanes; ++p)
        {
            var lane = new Rect(plot.Left, plot.Top + plot.Height * p / lanes, plot.Width, plot.Height / lanes);
            if (p > 0) dc.DrawLine(new Pen(muted, 1), lane.TopLeft, lane.TopRight);
            var colour = Probes is { } probes && p < probes.Count ? probes[p].Index : p;
            var brush = Brush(ColourKey(colour));
            var finite = trace.Values[p].Where(double.IsFinite).ToList();
            if (finite.Count == 0) continue;
            var (min, max) = (finite.Min(), finite.Max());
            var pad = Math.Max((max - min) * 0.1, Math.Max(Math.Abs(max), 1) * 1e-3);
            (min, max) = (min - pad, max + pad);
            Text(dc, ValueText.Format(max, Unit.Volt), new Point(plot.Left - 4, lane.Top), brush, right: true);
            Text(dc, ValueText.Format(min, Unit.Volt), new Point(plot.Left - 4, lane.Bottom - 14), brush, right: true);
            using var clip = dc.PushClip(lane);
            var pen = new Pen(brush, 1.6, lineJoin: PenLineJoin.Round);
            var geometry = new StreamGeometry();
            using (var g = geometry.Open())
            {
                var started = false;
                for (var k = 0; k < trace.Times.Length; ++k)
                {
                    var v = trace.Values[p][k];
                    if (!double.IsFinite(v))
                    {
                        if (started) g.EndFigure(false);
                        started = false;
                        continue;
                    }
                    var point = new Point(lane.Right - (end - trace.Times[k]) / Window * lane.Width, lane.Bottom - (v - min) / (max - min) * lane.Height);
                    if (!started) g.BeginFigure(point, false);
                    else g.LineTo(point);
                    started = true;
                }
                if (started) g.EndFigure(false);
            }
            dc.DrawGeometry(null, pen, geometry);
        }
    }

    private static void Text(DrawingContext dc, string text, Point at, IBrush brush, bool right = false)
    {
        var formatted = new FormattedText(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, Typeface.Default, 11, brush);
        dc.DrawText(formatted, right ? at - new Point(formatted.Width, 0) : at);
    }
}

/// <summary>A probe's colour swatch (its trace colour, from the theme).</summary>
public sealed class ProbeSwatch : Control
{
    public static readonly StyledProperty<int> IndexProperty = AvaloniaProperty.Register<ProbeSwatch, int>(nameof(Index));

    static ProbeSwatch() => AffectsRender<ProbeSwatch>(IndexProperty);

    public ProbeSwatch() => ActualThemeVariantChanged += (_, _) => InvalidateVisual();

    public int Index
    {
        get => GetValue(IndexProperty);
        set => SetValue(IndexProperty, value);
    }

    public override void Render(DrawingContext context)
    {
        var brush = this.TryFindResource(ScopeView.ColourKey(Index), ActualThemeVariant, out var v) && v is IBrush b ? b : Brushes.Gray;
        var r = Math.Min(Bounds.Width, Bounds.Height) / 2;
        context.DrawEllipse(brush, null, new Point(Bounds.Width / 2, Bounds.Height / 2), r, r);
    }
}
