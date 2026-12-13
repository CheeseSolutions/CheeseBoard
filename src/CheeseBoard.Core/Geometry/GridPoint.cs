namespace CheeseBoard.Core.Geometry;

/// <summary>
/// A hole on a grid board (perfboard, stripboard, breadboard): whole pitches from the board's origin hole. X grows to the
/// right and Y downwards (top view).
/// </summary>
public readonly record struct GridPoint(int X, int Y)
{
    public static GridPoint Zero => default;

    public static GridPoint operator +(GridPoint a, GridPoint b) => new(a.X + b.X, a.Y + b.Y);

    public static GridPoint operator -(GridPoint a, GridPoint b) => new(a.X - b.X, a.Y - b.Y);

    public static GridPoint operator -(GridPoint a) => new(-a.X, -a.Y);

    public static GridPoint operator *(GridPoint a, int k) => new(a.X * k, a.Y * k);

    public static int DistanceSquared(GridPoint a, GridPoint b) => (a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y);

    public static double Distance(GridPoint a, GridPoint b) => Math.Sqrt(DistanceSquared(a, b));

    /// <summary>The Manhattan (taxicab) distance in holes.</summary>
    public static int Manhattan(GridPoint a, GridPoint b) => Math.Abs(a.X - b.X) + Math.Abs(a.Y - b.Y);

    /// <summary>The position of this hole for a grid with the given pitch.</summary>
    public Point ToPoint(long pitch) => new(X * pitch, Y * pitch);

    /// <summary>The nearest hole to a position, for a grid with the given pitch.</summary>
    public static GridPoint Nearest(Point p, long pitch) =>
        new((int)(Units.Snap(p.X, pitch) / pitch), (int)(Units.Snap(p.Y, pitch) / pitch));

    /// <summary>
    /// Every hole on the straight (orthogonal or 45°) segment from <paramref name="a"/> to <paramref name="b"/>, both
    /// inclusive.
    /// </summary>
    /// <exception cref="ArgumentException">The segment is neither orthogonal nor diagonal.</exception>
    public static IEnumerable<GridPoint> Line(GridPoint a, GridPoint b)
    {
        var d = b - a;
        if (d.X != 0 && d.Y != 0 && Math.Abs(d.X) != Math.Abs(d.Y))
        {
            throw new ArgumentException($"segment {a} -> {b} is neither orthogonal nor diagonal");
        }
        var steps = Math.Max(Math.Abs(d.X), Math.Abs(d.Y));
        var step = new GridPoint(Math.Sign(d.X), Math.Sign(d.Y));
        for (var i = 0; i <= steps; ++i)
        {
            yield return a + step * i;
        }
    }

    public override string ToString() => $"({X}, {Y})";
}
