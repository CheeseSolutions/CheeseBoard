using System.Collections.Immutable;
using CheeseBoard.Core.Geometry;

namespace CheeseBoard.Core.Layouts;

public enum PadShape
{
    Round,

    /// <summary>Square: marks pin 1 (or the + of an electrolytic).</summary>
    Square,
}

/// <summary>
/// A lead through a hole. Pads of one footprint that share a name are connected inside the part (a tactile switch's
/// legs).
/// </summary>
/// <param name="Name">The pad name, matched against the symbol's pin numbers.</param>
/// <param name="Offset">The hole, relative to the footprint's origin.</param>
/// <param name="Aliases">Pin names that also match (K and A for a diode, + and − for an electrolytic).</param>
public sealed record Pad(string Name, GridPoint Offset, ImmutableArray<string> Aliases, PadShape Shape = PadShape.Round)
{
    public bool Matches(string pin) =>
        string.Equals(Name, pin, StringComparison.OrdinalIgnoreCase) || Aliases.Any(a => string.Equals(a, pin, StringComparison.OrdinalIgnoreCase));
}

/// <summary>
/// The holes a part's leads go through on a grid board, and how it looks from above. Coordinates are in hole pitches
/// from the origin (a hole, usually pad 1). Footprints are generated from their id (<see cref="Footprints.Find"/>), so
/// files store only the id.
/// </summary>
/// <param name="Id">A unique, stable id; parametric footprints encode their parameters (<c>axial-r-4</c>).</param>
/// <param name="Body">The space the body takes above the board: bodies of different parts should not overlap.</param>
/// <param name="Height">The body's height above the board, in millimetres (for 3D and clearance).</param>
public sealed record Footprint(string Id, string Name, string Category, ImmutableArray<Pad> Pads, Rect2 Body, ImmutableArray<Artwork> Artwork, string Description = "")
{
    public double Height { get; init; } = 5;

    /// <summary>The side that faces out over the board's edge (a pot's shaft), as a step in the footprint's frame; null if none does.</summary>
    public GridPoint? Front { get; init; }

    /// <summary>What sticks out over the board in front of the body, above it (a shaft): best kept free.</summary>
    public Rect2? Overhang { get; init; }

    /// <summary>Whether a part is in the way of a shaft over it: taller than what fits under it, or a wire, which goes up.</summary>
    public bool BlocksShaft => IsWires || Height > 5.5;

    /// <summary>Whether these are the holes for an off-board part's wires: each can be anywhere (<see cref="BoardPlacement.Leads"/>).</summary>
    public bool IsWires => Id.StartsWith(Footprints.WiresPrefix, StringComparison.Ordinal);

    /// <summary>The space taken, piece by piece: <see cref="Body"/>, or a spot round each of an off-board part's wires.</summary>
    public ImmutableArray<Rect2> Bodies => IsWires ? [.. Pads.Select(p => Rect2.FromCenter(p.Offset, 0.8, 0.8))] : [Body];

    /// <summary>The space other parts keep clear of, piece by piece: <see cref="Bounds"/>, or a spot round each wire.</summary>
    public ImmutableArray<Rect2> Spaces => IsWires ? Bodies : [Bounds];

    /// <summary>The footprint as placed: an off-board part's wires at their own holes.</summary>
    public Footprint At(BoardPlacement placement) =>
        IsWires && (placement.Leads ?? []) is var leads && leads.Length == Pads.Length - 1 ? FootprintGenerators.Spread(this, [GridPoint.Zero, .. leads]) : this;

    /// <summary>The pads a symbol pin goes to: by pad name first (the pin number), else by alias (the pin name).</summary>
    public IReadOnlyList<Pad> PadsFor(string pinNumber, string? pinName = null)
    {
        var byName = Pads.Where(p => string.Equals(p.Name, pinNumber, StringComparison.OrdinalIgnoreCase)).ToList();
        if (byName.Count > 0) return byName;
        return Pads.Where(p => p.Matches(pinNumber) || (pinName is not null && p.Matches(pinName))).ToList();
    }

    /// <summary>The bounds of the body and pads.</summary>
    public Rect2 Bounds => Pads.Aggregate(Body, (r, p) => r.Union(Rect2.FromCenter(p.Offset, 0.8, 0.8)));
}
