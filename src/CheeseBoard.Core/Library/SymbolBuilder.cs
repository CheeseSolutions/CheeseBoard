using System.Collections.Immutable;
using CheeseBoard.Core.Geometry;

namespace CheeseBoard.Core.Library;

/// <summary>
/// Draws symbols in 100 mil units (two schematic grid steps), Y down. Pin ends must land on the 50 mil grid.
/// </summary>
public sealed class SymbolBuilder
{
    /// <summary>One drawing unit: 100 mil.</summary>
    public const long U = 2 * Units.SchematicGrid;

    /// <summary>A thick line, for capacitor plates and the like.</summary>
    public const double Thick = 0.14;

    private readonly ImmutableArray<SymbolPin>.Builder _pins = ImmutableArray.CreateBuilder<SymbolPin>();
    private readonly ImmutableArray<Shape>.Builder _shapes = ImmutableArray.CreateBuilder<Shape>();

    /// <summary>A point in drawing units.</summary>
    public static Point P(double x, double y) => new((long)Math.Round(x * U), (long)Math.Round(y * U));

    /// <summary>
    /// A pin whose end is at (<paramref name="x"/>, <paramref name="y"/>) and whose line runs <paramref name="length"/>
    /// units towards the body, in the direction (<paramref name="dx"/>, <paramref name="dy"/>).
    /// </summary>
    public SymbolBuilder Pin(string number, string name, double x, double y, int dx, int dy, double length, PinType type = PinType.Passive, bool nameVisible = false)
    {
        var end = P(x, y);
        if (end.X % Units.SchematicGrid != 0 || end.Y % Units.SchematicGrid != 0)
        {
            throw new ArgumentException($"pin {number} at ({x}, {y}) is off the schematic grid");
        }
        _pins.Add(new(number, name, end, P(x + dx * length, y + dy * length), type, nameVisible));
        return this;
    }

    public SymbolBuilder Line(double x1, double y1, double x2, double y2, double width = 0) =>
        Add(new PolylineShape([P(x1, y1), P(x2, y2)], Fill.None, (long)Math.Round(width * U)));

    public SymbolBuilder Polyline(Fill fill, params ReadOnlySpan<(double X, double Y)> points)
    {
        var list = ImmutableArray.CreateBuilder<Point>(points.Length);
        foreach (var (x, y) in points)
        {
            list.Add(P(x, y));
        }
        return Add(new PolylineShape(list.MoveToImmutable(), fill));
    }

    /// <summary>A closed polygon (the first point repeated at the end).</summary>
    public SymbolBuilder Polygon(Fill fill, params ReadOnlySpan<(double X, double Y)> points) =>
        Polyline(fill, [.. points, points[0]]);

    public SymbolBuilder Rect(double x1, double y1, double x2, double y2, Fill fill = Fill.None) =>
        Add(new RectShape(Geometry.Rect.FromCorners(P(x1, y1), P(x2, y2)), fill));

    public SymbolBuilder Circle(double x, double y, double r, Fill fill = Fill.None) => Add(new CircleShape(P(x, y), (long)Math.Round(r * U), fill));

    public SymbolBuilder Arc(double x, double y, double r, double startDegrees, double sweepDegrees) =>
        Add(new ArcShape(P(x, y), (long)Math.Round(r * U), startDegrees, sweepDegrees));

    public SymbolBuilder Text(double x, double y, string text, double size = 0.6) => Add(new TextShape(P(x, y), text, (long)Math.Round(size * U)));

    /// <summary>A filled arrow head at <paramref name="at"/> of the way from one point to another, pointing to the second.</summary>
    public SymbolBuilder Arrow(double x1, double y1, double x2, double y2, double at = 1, double size = 0.3)
    {
        var dx = x2 - x1;
        var dy = y2 - y1;
        var len = Math.Sqrt(dx * dx + dy * dy);
        var (ux, uy) = (dx / len, dy / len);
        var tip = (X: x1 + dx * at, Y: y1 + dy * at);
        var back = (X: tip.X - ux * size, Y: tip.Y - uy * size);
        var half = size * 0.45;
        return Polygon(Fill.Solid, tip, (back.X - uy * half, back.Y + ux * half), (back.X + uy * half, back.Y - ux * half));
    }

    public SymbolBuilder Add(Shape shape)
    {
        _shapes.Add(shape);
        return this;
    }

    /// <summary>The symbol, with its body (for hit testing and text placement) in drawing units.</summary>
    public Symbol Build(double x1, double y1, double x2, double y2, bool showPinNumbers = false) =>
        new(_pins.ToImmutable(), Geometry.Rect.FromCorners(P(x1, y1), P(x2, y2)), _shapes.ToImmutable(), showPinNumbers);
}
