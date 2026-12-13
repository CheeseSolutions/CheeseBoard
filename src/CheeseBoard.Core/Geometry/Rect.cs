namespace CheeseBoard.Core.Geometry;

/// <summary>An axis-aligned rectangle; <see cref="Min"/> is the top-left corner, <see cref="Max"/> the bottom-right.</summary>
public readonly record struct Rect(Point Min, Point Max)
{
    public long Width => Max.X - Min.X;

    public long Height => Max.Y - Min.Y;

    public Point Center => new(Min.X + Width / 2, Min.Y + Height / 2);

    /// <summary>The rectangle spanned by two opposite corners in any order.</summary>
    public static Rect FromCorners(Point a, Point b) =>
        new(new(Math.Min(a.X, b.X), Math.Min(a.Y, b.Y)), new(Math.Max(a.X, b.X), Math.Max(a.Y, b.Y)));

    /// <summary>The smallest rectangle holding every point, or null for none.</summary>
    public static Rect? Bounding(IEnumerable<Point> points)
    {
        Rect? r = null;
        foreach (var p in points)
        {
            r = r is { } b ? b.Include(p) : new Rect(p, p);
        }
        return r;
    }

    /// <summary>True if the point is inside or on the edge.</summary>
    public bool Contains(Point p) => p.X >= Min.X && p.X <= Max.X && p.Y >= Min.Y && p.Y <= Max.Y;

    /// <summary>True if the rectangles overlap with a positive area (touching edges do not count).</summary>
    public bool Overlaps(Rect o) => Min.X < o.Max.X && o.Min.X < Max.X && Min.Y < o.Max.Y && o.Min.Y < Max.Y;

    /// <summary>The rectangle grown to include a point.</summary>
    public Rect Include(Point p) =>
        new(new(Math.Min(Min.X, p.X), Math.Min(Min.Y, p.Y)), new(Math.Max(Max.X, p.X), Math.Max(Max.Y, p.Y)));

    /// <summary>The smallest rectangle holding both.</summary>
    public Rect Union(Rect o) => Include(o.Min).Include(o.Max);

    /// <summary>The rectangle grown by <paramref name="margin"/> on every side (shrunk if negative).</summary>
    public Rect Inflate(long margin) =>
        new(new(Min.X - margin, Min.Y - margin), new(Max.X + margin, Max.Y + margin));
}
