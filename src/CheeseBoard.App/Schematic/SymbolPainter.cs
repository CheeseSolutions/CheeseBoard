using System.Globalization;
using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using CheeseBoard.Core.Geometry;
using CheeseBoard.Core.Library;
using CorePoint = CheeseBoard.Core.Geometry.Point;
using Point = Avalonia.Point;
using Rect = Avalonia.Rect;
using Transform = CheeseBoard.Core.Geometry.Transform;

namespace CheeseBoard.App.Schematic;

/// <summary>
/// Draws schematic artwork in millimetres: the canvas pushes a world-to-screen matrix first, so pens and text scale with
/// the zoom like the drawing does.
/// </summary>
internal static class SymbolPainter
{
    /// <summary>The standard symbol line width, mm.</summary>
    public const double LineWidth = 0.2;

    /// <summary>The size of designators, values and labels, mm.</summary>
    public const double TextSize = 1.4;

    private static readonly Typeface Face = new("Inter");

    public static Point Mm(CorePoint p) => new(Units.ToMm(p.X), Units.ToMm(p.Y));

    public static double Mm(long nm) => Units.ToMm(nm);

    /// <summary>A symbol's artwork and pins, placed by <paramref name="placement"/>.</summary>
    /// <param name="pinColour">While simulating: the colour of a pin's voltage (null where it is unknown). Each pin is
    /// drawn in its own; a two-pin part's shapes take the colour of the pin they are nearer to (a capacitor's plates
    /// show which is positive), or the mix where they span both (a resistor's body).</param>
    /// <param name="conduction">While simulating a transistor: its two main pins (collector and emitter, drain and
    /// source) by name, and how open the path between them is, 0 to 1. The lines that belong to those pins are drawn
    /// in their voltage colours, hair-thin and faint while it is shut and heavy while it conducts.</param>
    public static void DrawSymbol(DrawingContext dc, Symbol symbol, Transform placement, IBrush line, IBrush body, IBrush muted, bool showPinNumbers = true, double lineWidth = LineWidth,
        Func<SymbolPin, Color?>? pinColour = null, (string First, string Second, double Open)? conduction = null)
    {
        var pen = new Pen(line, lineWidth, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round);
        var ends = pinColour is not null && symbol.Pins.Length == 2 && pinColour(symbol.Pins[0]) is { } first && pinColour(symbol.Pins[1]) is { } second
            ? (A: symbol.Pins[0].Inner, B: symbol.Pins[1].Inner, First: first, Second: second)
            : ((CorePoint A, CorePoint B, Color First, Color Second)?)null;
        foreach (var shape in symbol.Shapes)
        {
            if (conduction is { } path && pinColour is not null && shape is not CircleShape && Centre(shape) is { } middle)
            {
                // Each line belongs to the pin it lies nearest: the base's or gate's keep their weight, the main path's show the opening.
                var pin = symbol.Pins.MinBy(p => Math.Pow(p.Inner.X - middle.X, 2) + Math.Pow(p.Inner.Y - middle.Y, 2));
                if (pin is not null && pinColour(pin) is { } own)
                {
                    var main = pin.Name == path.First || pin.Name == path.Second;
                    var brush = new ImmutableSolidColorBrush(own, main ? 0.4 + 0.6 * path.Open : 1);
                    var width = main ? lineWidth * (0.55 + 2.2 * path.Open) : lineWidth;
                    DrawShape(dc, shape, placement, new Pen(brush, width, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round), brush, body);
                    continue;
                }
            }
            if (ends is { } e && Centre(shape) is { } centre)
            {
                // Where the shape lies between the two pins: near one, near the other, or across the middle.
                var (dx, dy) = ((double)(e.B.X - e.A.X), (double)(e.B.Y - e.A.Y));
                var t = ((centre.X - e.A.X) * dx + (centre.Y - e.A.Y) * dy) / Math.Max(dx * dx + dy * dy, 1);
                var mix = Math.Clamp((t - 0.42) / 0.16, 0, 1);
                var colour = Color.FromRgb((byte)(e.First.R + (e.Second.R - e.First.R) * mix), (byte)(e.First.G + (e.Second.G - e.First.G) * mix), (byte)(e.First.B + (e.Second.B - e.First.B) * mix));
                var brush = new ImmutableSolidColorBrush(colour);
                DrawShape(dc, shape, placement, new Pen(brush, lineWidth, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round), brush, body);
                continue;
            }
            DrawShape(dc, shape, placement, pen, line, body);
        }
        foreach (var pin in symbol.Pins)
        {
            var pinPen = pinColour?.Invoke(pin) is { } own ? new Pen(new ImmutableSolidColorBrush(own), lineWidth * 1.2, lineCap: PenLineCap.Round) : pen;
            dc.DrawLine(pinPen, Mm(placement.Apply(pin.Position)), Mm(placement.Apply(pin.Inner)));
            if (pin.NameVisible) DrawPinName(dc, pin, placement, line);
            if (showPinNumbers && symbol.ShowPinNumbers) DrawPinNumber(dc, pin, placement, muted);
        }
    }

    // The middle of a shape in the symbol's own coordinates; text has none (it keeps the line colour).
    private static CorePoint? Centre(Shape shape) => shape switch
    {
        PolylineShape { Points.Length: > 0 } poly => new((long)poly.Points.Average(p => p.X), (long)poly.Points.Average(p => p.Y)),
        RectShape rect => rect.Rect.Center,
        CircleShape circle => circle.Center,
        ArcShape arc => arc.Center,
        _ => null,
    };

    private static void DrawShape(DrawingContext dc, Shape shape, Transform t, Pen pen, IBrush line, IBrush body)
    {
        IBrush? FillOf(Fill fill) => fill switch
        {
            Fill.Solid => line,
            Fill.Background => body,
            _ => null,
        };
        switch (shape)
        {
            case PolylineShape poly:
                var geometry = new StreamGeometry();
                using (var g = geometry.Open())
                {
                    g.BeginFigure(Mm(t.Apply(poly.Points[0])), poly.Fill != Fill.None);
                    for (var i = 1; i < poly.Points.Length; ++i)
                    {
                        g.LineTo(Mm(t.Apply(poly.Points[i])));
                    }
                    g.EndFigure(poly.Fill != Fill.None && poly.Points[0] == poly.Points[^1]);
                }
                var p = poly.Width > 0 ? new Pen(line, Mm(poly.Width), lineCap: PenLineCap.Flat) : pen;
                dc.DrawGeometry(FillOf(poly.Fill), p, geometry);
                break;
            case RectShape rect:
                var r = t.Apply(rect.Rect);
                dc.DrawRectangle(FillOf(rect.Fill), pen, new Rect(Mm(r.Min), Mm(r.Max)));
                break;
            case CircleShape circle:
                var radius = Mm(circle.Radius);
                dc.DrawEllipse(FillOf(circle.Fill), pen, Mm(t.Apply(circle.Center)), radius, radius);
                break;
            case ArcShape arc:
                DrawArc(dc, arc, t, pen);
                break;
            case TextShape text:
                DrawText(dc, text.Text, Mm(t.Apply(text.Position)), Mm(text.Size), line, TextAnchor.Center);
                break;
        }
    }

    private static void DrawArc(DrawingContext dc, ArcShape arc, Transform t, Pen pen)
    {
        // Sample the arc in symbol space, then transform: mirroring and rotation then come for free.
        var steps = Math.Max(4, (int)Math.Ceiling(Math.Abs(arc.SweepDegrees) / 10));
        var geometry = new StreamGeometry();
        using (var g = geometry.Open())
        {
            for (var i = 0; i <= steps; ++i)
            {
                var a = (arc.StartDegrees + arc.SweepDegrees * i / steps) * Math.PI / 180;
                var local = new CorePoint(arc.Center.X + (long)Math.Round(arc.Radius * Math.Cos(a)), arc.Center.Y + (long)Math.Round(arc.Radius * Math.Sin(a)));
                var p = Mm(t.Apply(local));
                if (i == 0) g.BeginFigure(p, false);
                else g.LineTo(p);
            }
            g.EndFigure(false);
        }
        dc.DrawGeometry(null, pen, geometry);
    }

    private static void DrawPinName(DrawingContext dc, SymbolPin pin, Transform t, IBrush brush)
    {
        var inner = Mm(t.Apply(pin.Inner));
        var outer = Mm(t.Apply(pin.Position));
        var dir = inner - outer;
        var length = Math.Sqrt(dir.X * dir.X + dir.Y * dir.Y);
        var at = inner + dir / length * 0.6;
        var anchor = Math.Abs(dir.X) > Math.Abs(dir.Y) ? (dir.X > 0 ? TextAnchor.Left : TextAnchor.Right) : (dir.Y > 0 ? TextAnchor.Top : TextAnchor.Bottom);
        DrawText(dc, pin.Name, at, TextSize * 0.8, brush, anchor);
    }

    private static void DrawPinNumber(DrawingContext dc, SymbolPin pin, Transform t, IBrush brush)
    {
        var inner = Mm(t.Apply(pin.Inner));
        var outer = Mm(t.Apply(pin.Position));
        var mid = (inner + outer) / 2;
        var horizontal = Math.Abs(inner.X - outer.X) > Math.Abs(inner.Y - outer.Y);
        DrawText(dc, pin.Number, horizontal ? mid + new Point(0, -0.25) : mid + new Point(0.3, 0), TextSize * 0.65, brush, horizontal ? TextAnchor.Bottom : TextAnchor.Left);
    }

    /// <summary>Where a text sits relative to its point.</summary>
    public enum TextAnchor
    {
        Center,
        Left,
        Right,
        Top,
        Bottom,
        BottomLeft,
        TopLeft,
        BottomRight,
        TopRight,
    }

    /// <summary>Draws upright text of a size (mm) anchored at a point.</summary>
    public static Rect DrawText(DrawingContext dc, string text, Point at, double size, IBrush brush, TextAnchor anchor)
    {
        var formatted = new FormattedText(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, Face, size, brush);
        var w = formatted.Width;
        var h = formatted.Height;
        var origin = anchor switch
        {
            TextAnchor.Left => new Point(at.X, at.Y - h / 2),
            TextAnchor.Right => new Point(at.X - w, at.Y - h / 2),
            TextAnchor.Top => new Point(at.X - w / 2, at.Y),
            TextAnchor.Bottom => new Point(at.X - w / 2, at.Y - h),
            TextAnchor.BottomLeft => new Point(at.X, at.Y - h),
            TextAnchor.TopLeft => at,
            TextAnchor.BottomRight => new Point(at.X - w, at.Y - h),
            TextAnchor.TopRight => new Point(at.X - w, at.Y),
            _ => new Point(at.X - w / 2, at.Y - h / 2),
        };
        dc.DrawText(formatted, origin);
        return new Rect(origin, new Size(w, h));
    }
}
