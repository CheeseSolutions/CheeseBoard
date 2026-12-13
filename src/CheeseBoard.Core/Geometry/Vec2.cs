namespace CheeseBoard.Core.Geometry;

/// <summary>A fractional position in hole pitches (grid units), for footprint bodies and artwork.</summary>
public readonly record struct Vec2(double X, double Y)
{
    public static Vec2 Zero => default;

    public static Vec2 operator +(Vec2 a, Vec2 b) => new(a.X + b.X, a.Y + b.Y);

    public static Vec2 operator -(Vec2 a, Vec2 b) => new(a.X - b.X, a.Y - b.Y);

    public static Vec2 operator *(Vec2 a, double k) => new(a.X * k, a.Y * k);

    public static Vec2 operator /(Vec2 a, double k) => new(a.X / k, a.Y / k);

    public double Length => Math.Sqrt(X * X + Y * Y);

    /// <summary>The nearest hole.</summary>
    public GridPoint Round() => new((int)Math.Round(X, MidpointRounding.AwayFromZero), (int)Math.Round(Y, MidpointRounding.AwayFromZero));

    /// <summary>Rotates around the origin (clockwise quarter turns, Y down).</summary>
    public Vec2 Rotate(Rotation rotation) => rotation switch
    {
        Rotation.R90 => new(-Y, X),
        Rotation.R180 => new(-X, -Y),
        Rotation.R270 => new(Y, -X),
        _ => this,
    };

    public static implicit operator Vec2(GridPoint p) => new(p.X, p.Y);

    public override string ToString() => FormattableString.Invariant($"({X:0.###}, {Y:0.###})");
}

/// <summary>An axis-aligned rectangle in hole pitches.</summary>
public readonly record struct Rect2(Vec2 Min, Vec2 Max)
{
    public double Width => Max.X - Min.X;

    public double Height => Max.Y - Min.Y;

    public Vec2 Center => (Min + Max) / 2;

    public static Rect2 FromPoints(Vec2 a, Vec2 b) => new(new(Math.Min(a.X, b.X), Math.Min(a.Y, b.Y)), new(Math.Max(a.X, b.X), Math.Max(a.Y, b.Y)));

    public static Rect2 FromCenter(Vec2 center, double width, double height) =>
        new(new(center.X - width / 2, center.Y - height / 2), new(center.X + width / 2, center.Y + height / 2));

    public bool Contains(Vec2 p) => p.X >= Min.X && p.X <= Max.X && p.Y >= Min.Y && p.Y <= Max.Y;

    /// <summary>True if the insides overlap (touching edges do not count).</summary>
    public bool Overlaps(Rect2 other, double epsilon = 1e-6) =>
        Min.X < other.Max.X - epsilon && other.Min.X < Max.X - epsilon && Min.Y < other.Max.Y - epsilon && other.Min.Y < Max.Y - epsilon;

    public Rect2 Union(Rect2 other) =>
        new(new(Math.Min(Min.X, other.Min.X), Math.Min(Min.Y, other.Min.Y)), new(Math.Max(Max.X, other.Max.X), Math.Max(Max.Y, other.Max.Y)));

    public Rect2 Inflate(double amount) => new(new(Min.X - amount, Min.Y - amount), new(Max.X + amount, Max.Y + amount));
}
