using System.Collections.Immutable;
using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using CheeseBoard.Core.Values;
using CheeseSolutions.Avalonia;

namespace CheeseBoard.App.Schematic;

/// <summary>
/// The Analysis panel's chart: gain over frequency (logarithmic), with the phase in a plot of its own beside it, or
/// output over input voltage. A family of curves is one hue from light to full. Hovering reads the curves off.
/// </summary>
public sealed class ChartView : Control
{
    public static readonly StyledProperty<ChartData?> DataProperty = AvaloniaProperty.Register<ChartView, ChartData?>(nameof(Data));

    private static readonly double[] Steps = [1, 2, 5, 10];
    private Point? _pointer;

    static ChartView() => AffectsRender<ChartView>(DataProperty);

    public ChartView()
    {
        ActualThemeVariantChanged += (_, _) => InvalidateVisual();
        ClipToBounds = true;
    }

    public ChartData? Data
    {
        get => GetValue(DataProperty);
        set => SetValue(DataProperty, value);
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        _pointer = e.GetPosition(this);
        InvalidateVisual();
    }

    protected override void OnPointerExited(PointerEventArgs e)
    {
        base.OnPointerExited(e);
        _pointer = null;
        InvalidateVisual();
    }

    private IBrush Brush(string key) => this.TryFindResource(key, ActualThemeVariant, out var v) && v is IBrush b ? b : Brushes.Gray;

    public override void Render(DrawingContext context)
    {
        // The whole area takes the pointer.
        context.FillRectangle(Brushes.Transparent, new Rect(Bounds.Size));
        if (Data is not { Curves.Length: > 0 } data) return;
        var log = data.Kind == AnalysisKind.Response;
        if (data.Phase is not { } phase)
        {
            Plot(context, new Rect(Bounds.Size), log, log ? "Gain, dB" : "Output over input", data.Curves, log ? "dB" : "V");
            return;
        }
        var width = Bounds.Width * 0.6;
        Plot(context, new Rect(0, 0, width, Bounds.Height), log, "Gain, dB", data.Curves, "dB");
        Plot(context, new Rect(width + 12, 0, Bounds.Width - width - 12, Bounds.Height), log, "Phase, degrees", [phase], "°");
    }

    private void Plot(DrawingContext dc, Rect area, bool log, string title, ImmutableArray<ChartCurve> curves, string unit)
    {
        var muted = Brush(ThemeKeys.TextMuted);
        var plot = new Rect(area.X + 46, area.Y + 18, Math.Max(10, area.Width - 56), Math.Max(10, area.Height - 38));
        var grid = new Pen(Brush(ThemeKeys.Border), 1);
        Text(dc, title, new Point(plot.Left, area.Y), muted);
        dc.FillRectangle(Brush(ThemeKeys.Background), plot);

        double Scale(double x) => log ? Math.Log10(x) : x;
        var (x0, x1) = (Scale(curves[0].X[0]), Scale(curves[0].X[^1]));
        // A dead net's −200 dB would squash everything else.
        var top = curves.Max(c => c.Y.Max());
        var bottom = curves.Min(c => c.Y.Min());
        if (unit == "dB") bottom = Math.Max(bottom, top - 100);
        var least = unit == "V" ? 1e-3 : 6;
        if (top - bottom < least) (bottom, top) = ((top + bottom - least) / 2, (top + bottom + least) / 2);
        var step = unit switch
        {
            "°" => new[] { 15.0, 30, 45, 90, 180, 360 }.FirstOrDefault(s => (top - bottom) / s <= 5, 720),
            _ => Nice((top - bottom) / 4),
        };
        (bottom, top) = (Math.Floor(bottom / step - 0.05) * step, Math.Ceiling(top / step + 0.05) * step);
        double X(double x) => plot.Left + (Scale(x) - x0) / (x1 - x0) * plot.Width;
        double Y(double y) => plot.Bottom - (y - bottom) / (top - bottom) * plot.Height;

        // Labels only where there is room for them.
        var skip = (int)Math.Ceiling(14 / Math.Max(1, plot.Height * step / (top - bottom)));
        for (var i = 0; bottom + i * step <= top + step / 1000; ++i)
        {
            var y = bottom + i * step;
            dc.DrawLine(grid, new Point(plot.Left, Y(y)), new Point(plot.Right, Y(y)));
            if (i % skip == 0) Text(dc, unit == "V" ? ValueText.Format(Math.Abs(y) < step / 1000 ? 0 : y, Unit.Volt) : Number(y), new Point(plot.Left - 5, Y(y) - 7), muted, right: true);
        }
        if (log)
        {
            for (var decade = Math.Pow(10, Math.Ceiling(x0 - 1e-9)); Scale(decade) <= x1 + 1e-9; decade *= 10)
            {
                dc.DrawLine(grid, new Point(X(decade), plot.Top), new Point(X(decade), plot.Bottom));
                Text(dc, ValueText.Format(decade, Unit.Hertz), new Point(X(decade), plot.Bottom + 3), muted, centre: true, limit: area.Right);
            }
        }
        else
        {
            var across = Nice((x1 - x0) / 5);
            for (var x = Math.Ceiling(x0 / across - 1e-9) * across; x <= x1 + across / 1000; x += across)
            {
                dc.DrawLine(grid, new Point(X(x), plot.Top), new Point(X(x), plot.Bottom));
                Text(dc, ValueText.Format(Math.Abs(x) < across / 1000 ? 0 : x, Unit.Volt), new Point(X(x), plot.Bottom + 3), muted, centre: true, limit: area.Right);
            }
        }

        var colour = Brush(ThemeKeys.Accent);
        using (dc.PushClip(plot))
        {
            for (var k = 0; k < curves.Length; ++k)
            {
                var geometry = new StreamGeometry();
                using (var g = geometry.Open())
                {
                    for (var i = 0; i < curves[k].X.Length; ++i)
                    {
                        var p = new Point(X(curves[k].X[i]), Math.Clamp(Y(curves[k].Y[i]), plot.Top - 1e4, plot.Bottom + 1e4));
                        if (i == 0) g.BeginFigure(p, false);
                        else g.LineTo(p);
                    }
                    g.EndFigure(false);
                }
                using (dc.PushOpacity(AnalysisViewModel.Strength(k, curves.Length))) dc.DrawGeometry(null, new Pen(colour, 2, lineJoin: PenLineJoin.Round), geometry);
            }
        }
        if (_pointer is { } pointer && area.Contains(pointer)) Readout(dc, plot, pointer, log, curves, unit, X, Y, colour);
    }

    // A line at the pointer, a dot on each curve, and their values in a box.
    private void Readout(DrawingContext dc, Rect plot, Point pointer, bool log, ImmutableArray<ChartCurve> curves, string unit, Func<double, double> x, Func<double, double> y, IBrush colour)
    {
        var at = Enumerable.Range(0, curves[0].X.Length).MinBy(i => Math.Abs(x(curves[0].X[i]) - pointer.X));
        var (position, line) = (curves[0].X[at], x(curves[0].X[at]));
        dc.DrawLine(new Pen(Brush(ThemeKeys.TextMuted), 1), new Point(line, plot.Top), new Point(line, plot.Bottom));
        var surface = Brush(ThemeKeys.Surface);
        foreach (var curve in curves)
        {
            var dot = new Point(line, y(curve.Y[at]));
            if (plot.Contains(dot)) dc.DrawEllipse(colour, new Pen(surface, 2), dot, 5, 5);
        }
        string Value(double v) => unit == "V" ? ValueText.Format(v, Unit.Volt) : FormattableString.Invariant($"{v:0.0}").Replace('-', '−') + (unit == "°" ? "°" : " dB");
        var lines = new List<FormattedText> { Formatted(ValueText.Format(log ? double.Parse(position.ToString("G3", CultureInfo.InvariantCulture), CultureInfo.InvariantCulture) : position, log ? Unit.Hertz : Unit.Volt), Brush(ThemeKeys.TextMuted)) };
        lines.AddRange(curves.Select(c => Formatted((c.Label.Length > 0 ? c.Label + ": " : "") + Value(c.Y[at]), Brush(ThemeKeys.Text))));
        var size = new Size(lines.Max(l => l.Width) + 16, lines.Sum(l => l.Height) + 10);
        var left = line + 10 + size.Width > plot.Right ? line - 10 - size.Width : line + 10;
        var box = new Rect(new Point(left, Math.Clamp(pointer.Y - size.Height / 2, 0, Math.Max(0, Bounds.Height - size.Height))), size);
        dc.DrawRectangle(surface, new Pen(Brush(ThemeKeys.Border), 1), box, 4, 4);
        var down = box.Top + 5;
        foreach (var l in lines)
        {
            dc.DrawText(l, new Point(box.Left + 8, down));
            down += l.Height;
        }
    }

    private static double Nice(double step)
    {
        var power = Math.Pow(10, Math.Floor(Math.Log10(step)));
        return Steps.First(s => s * power >= step * 0.999) * power;
    }

    private static string Number(double v) => (Math.Abs(v) < 1e-9 ? 0 : v).ToString("0.###", CultureInfo.InvariantCulture).Replace('-', '−');

    private static FormattedText Formatted(string text, IBrush brush) => new(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, Typeface.Default, 11, brush);

    private static void Text(DrawingContext dc, string text, Point at, IBrush brush, bool right = false, bool centre = false, double limit = double.MaxValue)
    {
        var formatted = Formatted(text, brush);
        var left = at.X - (right ? formatted.Width : centre ? formatted.Width / 2 : 0);
        dc.DrawText(formatted, new Point(Math.Min(left, limit - formatted.Width), at.Y));
    }
}
