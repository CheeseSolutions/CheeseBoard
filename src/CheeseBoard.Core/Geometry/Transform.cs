namespace CheeseBoard.Core.Geometry;

/// <summary>
/// Places a local shape (a symbol, a footprint): mirror left/right first (X → −X), then rotate, then move to
/// <paramref name="Offset"/>.
/// </summary>
public readonly record struct Transform(Point Offset, Rotation Rotation = Rotation.R0, bool Mirrored = false)
{
    public static Transform Identity => default;

    /// <summary>A local point in the parent's coordinates.</summary>
    public Point Apply(Point local) => Offset + Rotation.Apply(Mirrored ? local with { X = -local.X } : local);

    /// <summary>A parent point in local coordinates (the inverse of <see cref="Apply(Point)"/>).</summary>
    public Point Unapply(Point world)
    {
        var p = Rotation.Inverse().Apply(world - Offset);
        return Mirrored ? p with { X = -p.X } : p;
    }

    /// <summary>A local rectangle in the parent's coordinates.</summary>
    public Rect Apply(Rect local) => Rect.FromCorners(Apply(local.Min), Apply(local.Max));
}
