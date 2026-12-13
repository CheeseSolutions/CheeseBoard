using System.Collections.Immutable;
using System.Text.Json.Serialization;
using CheeseBoard.Core.Geometry;

namespace CheeseBoard.Core.Library;

/// <summary>How a closed shape is filled. Colours come from the theme at drawing time, never from the document.</summary>
public enum Fill
{
    None,

    /// <summary>The body background (an IC box).</summary>
    Background,

    /// <summary>The line colour (a diode's triangle, an arrow head).</summary>
    Solid,
}

/// <summary>A piece of symbol artwork, in symbol-local nanometres.</summary>
[JsonPolymorphic(TypeDiscriminatorPropertyName = "kind")]
[JsonDerivedType(typeof(PolylineShape), "polyline")]
[JsonDerivedType(typeof(RectShape), "rect")]
[JsonDerivedType(typeof(CircleShape), "circle")]
[JsonDerivedType(typeof(ArcShape), "arc")]
[JsonDerivedType(typeof(TextShape), "text")]
public abstract record Shape;

/// <summary>An open polyline (a closed one repeats its first point).</summary>
/// <param name="Width">The line width, or 0 for the standard symbol line.</param>
public sealed record PolylineShape(ImmutableArray<Point> Points, Fill Fill = Fill.None, long Width = 0) : Shape;

/// <summary>An axis-aligned rectangle.</summary>
public sealed record RectShape(Rect Rect, Fill Fill = Fill.None) : Shape;

/// <summary>A circle.</summary>
public sealed record CircleShape(Point Center, long Radius, Fill Fill = Fill.None) : Shape;

/// <summary>An arc: <paramref name="SweepDegrees"/> clockwise (Y down) from <paramref name="StartDegrees"/>, 0° pointing right.</summary>
public sealed record ArcShape(Point Center, long Radius, double StartDegrees, double SweepDegrees) : Shape;

/// <summary>A fixed text, like the "+" of an electrolytic capacitor.</summary>
public sealed record TextShape(Point Position, string Text, long Size) : Shape;
