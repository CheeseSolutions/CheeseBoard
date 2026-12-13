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
