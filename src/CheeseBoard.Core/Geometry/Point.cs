namespace CheeseBoard.Core.Geometry;

/// <summary>
/// A position or offset in nanometres. X grows to the right and Y grows downwards (screen and top-view convention).
/// </summary>
public readonly record struct Point(long X, long Y)
{
    public static Point Zero => default;

    public static Point operator +(Point a, Point b) => new(a.X + b.X, a.Y + b.Y);

    public static Point operator -(Point a, Point b) => new(a.X - b.X, a.Y - b.Y);

    public static Point operator -(Point a) => new(-a.X, -a.Y);

    public static Point operator *(Point a, long k) => new(a.X * k, a.Y * k);

    /// <summary>A point from millimetres.</summary>
    public static Point FromMm(double x, double y) => new(Units.FromMm(x), Units.FromMm(y));

    /// <summary>The Manhattan (taxicab) distance.</summary>
    public static long Manhattan(Point a, Point b) => Math.Abs(a.X - b.X) + Math.Abs(a.Y - b.Y);

    /// <summary>The Euclidean distance.</summary>
    public static double Distance(Point a, Point b)
    {
        var dx = (double)(a.X - b.X);
        var dy = (double)(a.Y - b.Y);
        return Math.Sqrt(dx * dx + dy * dy);
    }

    /// <summary>Both coordinates snapped to <paramref name="grid"/>.</summary>
    public Point Snap(long grid) => new(Units.Snap(X, grid), Units.Snap(Y, grid));

    public override string ToString() =>
        FormattableString.Invariant($"({Units.ToMm(X):0.######} mm, {Units.ToMm(Y):0.######} mm)");
}
