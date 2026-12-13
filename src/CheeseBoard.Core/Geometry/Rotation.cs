namespace CheeseBoard.Core.Geometry;

/// <summary>A rotation in quarter turns, clockwise in the top view (Y pointing down).</summary>
public enum Rotation
{
    R0 = 0,
    R90 = 1,
    R180 = 2,
    R270 = 3,
}

/// <summary>Operations on <see cref="Rotation"/>.</summary>
public static class RotationExtensions
{
    /// <summary>A further quarter turn clockwise.</summary>
    public static Rotation Clockwise(this Rotation rotation) => (Rotation)(((int)rotation + 1) & 3);

    /// <summary>A further quarter turn counter-clockwise.</summary>
    public static Rotation CounterClockwise(this Rotation rotation) => (Rotation)(((int)rotation + 3) & 3);

    /// <summary>The sum of two rotations.</summary>
    public static Rotation Then(this Rotation rotation, Rotation other) => (Rotation)(((int)rotation + (int)other) & 3);

    /// <summary>The rotation that undoes this one.</summary>
    public static Rotation Inverse(this Rotation rotation) => (Rotation)((4 - (int)rotation) & 3);

    /// <summary>The angle in degrees, clockwise.</summary>
    public static int Degrees(this Rotation rotation) => (int)rotation * 90;

    /// <summary>Rotates a point around the origin.</summary>
    public static Point Apply(this Rotation rotation, Point p) => rotation switch
    {
        Rotation.R0 => p,
        Rotation.R90 => new(-p.Y, p.X),
        Rotation.R180 => new(-p.X, -p.Y),
        Rotation.R270 => new(p.Y, -p.X),
        _ => throw new ArgumentOutOfRangeException(nameof(rotation)),
    };

    /// <summary>Rotates a hole offset around the origin.</summary>
    public static GridPoint Apply(this Rotation rotation, GridPoint p) => rotation switch
    {
        Rotation.R0 => p,
        Rotation.R90 => new(-p.Y, p.X),
        Rotation.R180 => new(-p.X, -p.Y),
        Rotation.R270 => new(p.Y, -p.X),
        _ => throw new ArgumentOutOfRangeException(nameof(rotation)),
    };
}
