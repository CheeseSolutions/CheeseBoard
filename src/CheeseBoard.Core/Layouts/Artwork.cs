using System.Collections.Immutable;
using CheeseBoard.Core.Geometry;

namespace CheeseBoard.Core.Layouts;

/// <summary>
/// A piece of a footprint's top-view drawing, in footprint-local hole pitches. Colours are the part's real colours
/// (<c>#rrggbb</c> or <c>#aarrggbb</c>; null for none), not theme colours: a blue electrolytic is blue in every theme.
/// </summary>
public abstract record Artwork;

/// <summary>A straight line with round caps.</summary>
public sealed record LineArt(Vec2 From, Vec2 To, double Width, string Color) : Artwork;

/// <summary>A rectangle, optionally with rounded corners.</summary>
public sealed record RectArt(Vec2 Min, Vec2 Max, string? Fill, string? Stroke = null, double StrokeWidth = 0.05, double CornerRadius = 0) : Artwork;

public sealed record CircleArt(Vec2 Center, double Radius, string? Fill, string? Stroke = null, double StrokeWidth = 0.05) : Artwork;

/// <summary>A closed polygon.</summary>
public sealed record PolygonArt(ImmutableArray<Vec2> Points, string? Fill, string? Stroke = null, double StrokeWidth = 0.05) : Artwork;

/// <summary>
/// Text centred on <see cref="Position"/>; <c>{ref}</c> and <c>{value}</c> stand for the designator and value. Renderers
/// keep it upright whatever the rotation, and shrink it to <see cref="MaxLength"/> (0: no limit).
/// </summary>
public sealed record TextArt(Vec2 Position, double Size, string Text, string Color, bool Vertical = false, double MaxLength = 0) : Artwork;

/// <summary>A resistor's colour bands, from its value, spread evenly from <see cref="From"/> to <see cref="To"/>.</summary>
public sealed record BandsArt(Vec2 From, Vec2 To, double Width) : Artwork;
