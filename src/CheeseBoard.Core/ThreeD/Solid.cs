using System.Collections.Immutable;

namespace CheeseBoard.Core.ThreeD;

/// <summary>
/// The exact shape behind a piece of a mesh, in the same coordinates: a cylinder where the mesh has facets. CAD formats
/// (STEP) are written from these; rounded and bevelled edges that only serve the look are left square.
/// </summary>
public abstract record Solid3;

/// <summary>
/// A body of revolution along <paramref name="From"/> → <paramref name="To"/>: the radius at each fraction of the length,
/// fractions rising from 0 to 1, with straight flanks between. Radii are above 0.
/// </summary>
public sealed record RevolvedSolid(Vec3 From, Vec3 To, ImmutableArray<(double At, double Radius)> Profile) : Solid3;

/// <summary>A corner of an outline, and the centre of the arc to the next one (null: a straight edge).</summary>
public readonly record struct OutlinePoint(Vec3 At, Vec3? ArcCentre = null);

/// <summary>
/// A flat outline pushed along <paramref name="Sweep"/> (square to it), with round holes all the way through. Arcs bulge
/// outwards.
/// </summary>
public sealed record ExtrudedSolid(ImmutableArray<OutlinePoint> Outline, Vec3 Sweep) : Solid3
{
    /// <summary>The holes: centres in the outline's plane.</summary>
    public ImmutableArray<(Vec3 Centre, double Radius)> Holes { get; init; } = [];

    /// <summary>Holes that matter from outside (for screws): kept where <see cref="Holes"/> are left out as detail.</summary>
    public ImmutableArray<(Vec3 Centre, double Radius)> ScrewHoles { get; init; } = [];
}
