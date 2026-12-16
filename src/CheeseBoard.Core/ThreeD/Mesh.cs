using System.Collections.Immutable;
using System.Globalization;

namespace CheeseBoard.Core.ThreeD;

/// <summary>A point or direction in millimetres; Z is up (out of the board's component side).</summary>
public readonly record struct Vec3(double X, double Y, double Z)
{
    public static Vec3 Zero => default;

    public static Vec3 operator +(Vec3 a, Vec3 b) => new(a.X + b.X, a.Y + b.Y, a.Z + b.Z);

    public static Vec3 operator -(Vec3 a, Vec3 b) => new(a.X - b.X, a.Y - b.Y, a.Z - b.Z);

    public static Vec3 operator -(Vec3 a) => new(-a.X, -a.Y, -a.Z);

    public static Vec3 operator *(Vec3 a, double k) => new(a.X * k, a.Y * k, a.Z * k);

    public static Vec3 operator /(Vec3 a, double k) => new(a.X / k, a.Y / k, a.Z / k);

    public double Length => Math.Sqrt(X * X + Y * Y + Z * Z);

    public Vec3 Normalized => Length > 1e-12 ? this / Length : new(0, 0, 1);

    public static double Dot(Vec3 a, Vec3 b) => a.X * b.X + a.Y * b.Y + a.Z * b.Z;

    public static Vec3 Cross(Vec3 a, Vec3 b) => new(a.Y * b.Z - a.Z * b.Y, a.Z * b.X - a.X * b.Z, a.X * b.Y - a.Y * b.X);

    public static Vec3 Min(Vec3 a, Vec3 b) => new(Math.Min(a.X, b.X), Math.Min(a.Y, b.Y), Math.Min(a.Z, b.Z));

    public static Vec3 Max(Vec3 a, Vec3 b) => new(Math.Max(a.X, b.X), Math.Max(a.Y, b.Y), Math.Max(a.Z, b.Z));

    // The record's own would print Normalized, itself a Vec3 with a Normalized, without end.
    public override string ToString() => string.Create(CultureInfo.InvariantCulture, $"({X:0.###}, {Y:0.###}, {Z:0.###})");
}

/// <summary>A colour with alpha (glass is see-through).</summary>
public readonly record struct Rgba(byte R, byte G, byte B, byte A = 255)
{
    /// <summary>From <c>#rrggbb</c> or <c>#aarrggbb</c>; grey if it is neither.</summary>
    public static Rgba Parse(string hex)
    {
        var h = hex.TrimStart('#');
        static byte At(string s, int i) => byte.Parse(s.AsSpan(i, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
        return h.Length switch
        {
            6 when IsHex(h) => new(At(h, 0), At(h, 2), At(h, 4)),
            8 when IsHex(h) => new(At(h, 2), At(h, 4), At(h, 6), At(h, 0)),
            _ => new(128, 128, 128),
        };
    }

    private static bool IsHex(string s) => s.All(Uri.IsHexDigit);

    /// <summary><c>#RRGGBB</c>, or <c>#RRGGBBAA</c> with transparency, as 3MF has it (<see cref="Parse"/> takes the alpha first).</summary>
    public string Hex => A == 255 ? $"#{R:X2}{G:X2}{B:X2}" : $"#{R:X2}{G:X2}{B:X2}{A:X2}";
}

/// <summary>
/// A triangle mesh of one colour: three corners per triangle, counter-clockwise seen from outside, in millimetres.
/// Flat shaded: <see cref="Normal"/> is the triangle's face normal.
/// </summary>
public sealed record Mesh3(string Name, Rgba Color, ImmutableArray<Vec3> Corners)
{
    /// <summary>The exact shapes the mesh approximates, for CAD formats; empty if it is only there for the look.</summary>
    public ImmutableArray<Solid3> Solids { get; init; } = [];

    /// <summary>Whether it is a detail (a lead, a colour band, solder) that an enclosure's design does without.</summary>
    public bool IsDetail { get; init; }

    public int TriangleCount => Corners.Length / 3;

    public Vec3 Normal(int triangle)
    {
        var (a, b, c) = (Corners[3 * triangle], Corners[3 * triangle + 1], Corners[3 * triangle + 2]);
        return Vec3.Cross(b - a, c - a).Normalized;
    }
}

/// <summary>A model: meshes, each with its own colour.</summary>
public sealed record Scene3(ImmutableArray<Mesh3> Meshes)
{
    public int TriangleCount => Meshes.Sum(m => m.TriangleCount);

    /// <summary>The bounding box of every corner (zero for an empty scene).</summary>
    public (Vec3 Min, Vec3 Max) Bounds
    {
        get
        {
            var corners = Meshes.SelectMany(m => m.Corners).ToList();
            if (corners.Count == 0) return (Vec3.Zero, Vec3.Zero);
            return (corners.Aggregate(Vec3.Min), corners.Aggregate(Vec3.Max));
        }
    }
}

/// <summary>
/// Builds a mesh from primitives given in a local frame and mapped through <see cref="Transform"/> (so a part is drawn
/// once and placed and turned anywhere). Each closed primitive turns its triangles to face away from its own centre, so
/// the winding is right whatever the transform does, mirroring included. Primitives must be convex (but see
/// <see cref="Triangle"/>).
/// </summary>
public sealed class MeshBuilder(string name, Rgba color, Func<Vec3, Vec3>? transform = null)
{
    private readonly List<Vec3> _corners = [];
    private readonly List<Solid3> _solids = [];

    public Func<Vec3, Vec3> Transform { get; } = transform ?? (v => v);

    public bool IsEmpty => _corners.Count == 0;

    /// <summary>Marks the mesh as <see cref="Mesh3.IsDetail"/>.</summary>
    public bool IsDetail { get; init; }

    public Mesh3 Build() => new(name, color, [.. _corners]) { Solids = [.. _solids], IsDetail = IsDetail };

    /// <summary>Records the exact shape of what is meshed some other way (the board), in the builder's own frame.</summary>
    public MeshBuilder Solid(IEnumerable<OutlinePoint> outline, Vec3 sweep, IEnumerable<(Vec3 Centre, double Radius)>? holes = null, IEnumerable<(Vec3 Centre, double Radius)>? screwHoles = null)
    {
        var origin = Transform(Vec3.Zero);
        _solids.Add(new ExtrudedSolid([.. outline.Select(p => new OutlinePoint(Transform(p.At), p.ArcCentre is { } c ? Transform(c) : null))], Transform(sweep) - origin)
        {
            Holes = [.. (holes ?? []).Select(h => (Transform(h.Centre), h.Radius))],
            ScrewHoles = [.. (screwHoles ?? []).Select(h => (Transform(h.Centre), h.Radius))],
        });
        return this;
    }

    private void Revolved(Vec3 from, Vec3 to, IEnumerable<(double At, double Radius)> profile) =>
        // A point has no rim to build a face on: a flat too small to see stands in for it.
        _solids.Add(new RevolvedSolid(Transform(from), Transform(to), [.. profile.Select(p => (p.At, Math.Max(p.Radius, 0.01)))]));

    /// <summary>A box between two corners.</summary>
    public MeshBuilder Box(Vec3 min, Vec3 max)
    {
        var (a, b) = (Vec3.Min(min, max), Vec3.Max(min, max));
        Solid([new(a), new(new(b.X, a.Y, a.Z)), new(new(b.X, b.Y, a.Z)), new(new(a.X, b.Y, a.Z))], new(0, 0, b.Z - a.Z));
        Vec3 P(int i) => new((i & 1) == 0 ? a.X : b.X, (i & 2) == 0 ? a.Y : b.Y, (i & 4) == 0 ? a.Z : b.Z);
        int[][] faces = [[0, 1, 3, 2], [4, 5, 7, 6], [0, 1, 5, 4], [2, 3, 7, 6], [0, 2, 6, 4], [1, 3, 7, 5]];
        var tris = new List<(Vec3, Vec3, Vec3)>();
        foreach (var f in faces)
        {
            tris.Add((P(f[0]), P(f[1]), P(f[2])));
            tris.Add((P(f[0]), P(f[2]), P(f[3])));
        }
        return Add(tris, (a + b) / 2);
    }

    /// <summary>A cylinder from <paramref name="from"/> to <paramref name="to"/> (end centres), closed at both ends.</summary>
    public MeshBuilder Cylinder(Vec3 from, Vec3 to, double radius, int segments = 12) => Frustum(from, to, radius, radius, segments);

    /// <summary>A cone cut flat: radius <paramref name="r0"/> at <paramref name="from"/>, <paramref name="r1"/> at <paramref name="to"/>.</summary>
    public MeshBuilder Frustum(Vec3 from, Vec3 to, double r0, double r1, int segments = 12)
    {
        Revolved(from, to, [(0, r0), (1, r1)]);
        var axis = (to - from).Normalized;
        var helper = Math.Abs(axis.Z) < 0.9 ? new Vec3(0, 0, 1) : new Vec3(1, 0, 0);
        var u = Vec3.Cross(axis, helper).Normalized;
        var v = Vec3.Cross(axis, u);
        Vec3 Ring(Vec3 c, double r, int i)
        {
            var t = 2 * Math.PI * i / segments;
            return c + u * (r * Math.Cos(t)) + v * (r * Math.Sin(t));
        }
        var tris = new List<(Vec3, Vec3, Vec3)>();
        for (var i = 0; i < segments; ++i)
        {
            var (a0, a1, b0, b1) = (Ring(from, r0, i), Ring(from, r0, i + 1), Ring(to, r1, i), Ring(to, r1, i + 1));
            if (r0 > 0) tris.Add((from, a0, a1));
            if (r1 > 0) tris.Add((to, b0, b1));
            if (r0 > 0) tris.Add((a0, a1, b1));
            if (r1 > 0) tris.Add((a0, b1, b0));
        }
        return Add(tris, (from + to) / 2);
    }

    /// <summary>A dome (half a sphere) on <paramref name="base"/>, bulging along +Z by <paramref name="height"/>.</summary>
    public MeshBuilder Dome(Vec3 @base, double radius, double height, int segments = 12, int rings = 4)
    {
        Revolved(@base, @base + new Vec3(0, 0, height), Enumerable.Range(0, rings + 1)
            .Select(i => Math.PI / 2 * i / rings).Select(phi => (Math.Sin(phi), radius * Math.Cos(phi))));
        return DomeMesh(@base, radius, height, segments, rings);
    }

    private MeshBuilder DomeMesh(Vec3 @base, double radius, double height, int segments, int rings)
    {
        var tris = new List<(Vec3, Vec3, Vec3)>();
        Vec3 P(int ring, int i)
        {
            var phi = Math.PI / 2 * ring / rings;
            var t = 2 * Math.PI * i / segments;
            var r = radius * Math.Cos(phi);
            return @base + new Vec3(r * Math.Cos(t), r * Math.Sin(t), height * Math.Sin(phi));
        }
        for (var i = 0; i < segments; ++i)
        {
            tris.Add((@base, P(0, i), P(0, i + 1)));
            for (var ring = 0; ring < rings; ++ring)
            {
                tris.Add((P(ring, i), P(ring, i + 1), P(ring + 1, i + 1)));
                if (ring < rings - 1) tris.Add((P(ring, i), P(ring + 1, i + 1), P(ring + 1, i)));
            }
        }
        return Add(tris, @base + new Vec3(0, 0, height * 0.4));
    }

    /// <summary>
    /// A convex polygon (in the XY plane) extruded from <paramref name="z0"/> to <paramref name="z1"/>. With a
    /// <paramref name="bevel"/> the top edge is cut back by that much (and the bottom edge too, with
    /// <paramref name="bevelBottom"/>), which the renderer's smoothing turns into a rounded edge.
    /// </summary>
    public MeshBuilder Prism(IReadOnlyList<(double X, double Y)> polygon, double z0, double z1, double bevel = 0, bool bevelBottom = false)
    {
        if (polygon.Count >= 3) Solid(polygon.Select(q => new OutlinePoint(new(q.X, q.Y, Math.Min(z0, z1)))), new(0, 0, Math.Abs(z1 - z0)));
        return PrismMesh(polygon, z0, z1, bevel, bevelBottom);
    }

    private MeshBuilder PrismMesh(IReadOnlyList<(double X, double Y)> polygon, double z0, double z1, double bevel, bool bevelBottom)
    {
        var n = polygon.Count;
        if (n < 3) return this;
        (z0, z1) = (Math.Min(z0, z1), Math.Max(z0, z1));
        bevel = Math.Min(bevel, (z1 - z0) / 2.5);
        var layers = new List<(IReadOnlyList<(double X, double Y)> Ring, double Z)>();
        if (bevel > 0)
        {
            var inner = Inset(polygon, bevel);
            if (bevelBottom) layers.Add((inner, z0));
            layers.Add((polygon, bevelBottom ? z0 + bevel : z0));
            layers.Add((polygon, z1 - bevel));
            layers.Add((inner, z1));
        }
        else
        {
            layers.Add((polygon, z0));
            layers.Add((polygon, z1));
        }
        var cx = polygon.Average(p => p.X);
        var cy = polygon.Average(p => p.Y);
        var tris = new List<(Vec3, Vec3, Vec3)>();
        Vec3 P(int layer, int i) => new(layers[layer].Ring[i % n].X, layers[layer].Ring[i % n].Y, layers[layer].Z);
        for (var i = 0; i < n; ++i)
        {
            tris.Add((new(cx, cy, z0), P(0, i), P(0, i + 1)));
            tris.Add((new(cx, cy, z1), P(layers.Count - 1, i), P(layers.Count - 1, i + 1)));
            for (var k = 0; k + 1 < layers.Count; ++k)
            {
                tris.Add((P(k, i), P(k, i + 1), P(k + 1, i + 1)));
                tris.Add((P(k, i), P(k + 1, i + 1), P(k + 1, i)));
            }
        }
        return Add(tris, new Vec3(cx, cy, (z0 + z1) / 2));
    }

    // A convex polygon moved inward by a distance: each corner along its bisector, so the edges stay parallel.
    private static List<(double X, double Y)> Inset(IReadOnlyList<(double X, double Y)> polygon, double distance)
    {
        var n = polygon.Count;
        var area = 0.0;
        for (var i = 0; i < n; ++i) area += polygon[i].X * polygon[(i + 1) % n].Y - polygon[(i + 1) % n].X * polygon[i].Y;
        var turn = area >= 0 ? 1 : -1;
        (double X, double Y) Inward(int from)
        {
            var (a, b) = (polygon[(from + n) % n], polygon[(from + 1) % n]);
            var (dx, dy) = (b.X - a.X, b.Y - a.Y);
            var length = Math.Max(Math.Sqrt(dx * dx + dy * dy), 1e-12);
            return (-dy / length * turn, dx / length * turn);
        }
        var result = new List<(double X, double Y)>(n);
        for (var i = 0; i < n; ++i)
        {
            var (n1, n2) = (Inward(i - 1), Inward(i));
            var k = distance / Math.Max(1 + n1.X * n2.X + n1.Y * n2.Y, 0.3);
            result.Add((polygon[i].X + (n1.X + n2.X) * k, polygon[i].Y + (n1.Y + n2.Y) * k));
        }
        return result;
    }

    /// <summary>
    /// A box standing on the XY plane with its upright edges rounded by <paramref name="radius"/> and its top edge (and
    /// its bottom one, with <paramref name="bevelBottom"/>) by <paramref name="bevel"/>: a moulded plastic body.
    /// </summary>
    public MeshBuilder RoundedBox(Vec3 min, Vec3 max, double radius, double bevel = 0, bool bevelBottom = false)
    {
        var (a, b) = (Vec3.Min(min, max), Vec3.Max(min, max));
        var r = Math.Min(radius, Math.Min(b.X - a.X, b.Y - a.Y) / 2 - 1e-3);
        if (r <= 0.01) return Prism([(a.X, a.Y), (b.X, a.Y), (b.X, b.Y), (a.X, b.Y)], a.Z, b.Z, bevel, bevelBottom);
        const int steps = 4;
        var outline = new List<(double X, double Y)>();
        (double X, double Y)[] centres = [(b.X - r, b.Y - r), (a.X + r, b.Y - r), (a.X + r, a.Y + r), (b.X - r, a.Y + r)];
        for (var corner = 0; corner < 4; ++corner)
        {
            for (var i = 0; i <= steps; ++i)
            {
                var t = Math.PI / 2 * (corner + (double)i / steps);
                outline.Add((centres[corner].X + r * Math.Cos(t), centres[corner].Y + r * Math.Sin(t)));
            }
        }
        // Round corners as arcs, with a straight side between two of them where there is one.
        var exact = new List<OutlinePoint>();
        for (var corner = 0; corner < 4; ++corner)
        {
            var (first, last) = (outline[corner * (steps + 1)], outline[corner * (steps + 1) + steps]);
            exact.Add(new(new(first.X, first.Y, a.Z), new Vec3(centres[corner].X, centres[corner].Y, a.Z)));
            exact.Add(new(new(last.X, last.Y, a.Z)));
        }
        Solid(exact, new(0, 0, b.Z - a.Z));
        return PrismMesh(outline, a.Z, b.Z, bevel, bevelBottom);
    }

    /// <summary>A round wire through the points, with a ball at each bend.</summary>
    public MeshBuilder Tube(IReadOnlyList<Vec3> path, double radius, int segments = 8)
    {
        for (var i = 1; i < path.Count; ++i)
        {
            Cylinder(path[i - 1], path[i], radius, segments);
            if (i + 1 < path.Count) Sphere(path[i], radius, segments);
        }
        return this;
    }

    /// <summary>
    /// Part of a sleeve round the Z axis through <paramref name="centre"/>: between radii <paramref name="r0"/> and
    /// <paramref name="r1"/>, heights <paramref name="z0"/> and <paramref name="z1"/>, and <paramref name="sweep"/>
    /// radians centred on the angle <paramref name="toward"/> (a capacitor's stripe).
    /// </summary>
    public MeshBuilder Sector(Vec3 centre, double r0, double r1, double z0, double z1, double toward, double sweep, int segments = 6)
    {
        Vec3 P(double r, int i, double z)
        {
            var t = toward - sweep / 2 + sweep * i / segments;
            return new(centre.X + r * Math.Cos(t), centre.Y + r * Math.Sin(t), z);
        }
        for (var i = 0; i < segments; ++i)
        {
            // Each slice is convex and faces away from its own middle; the faces between slices are left out.
            var tris = new List<(Vec3, Vec3, Vec3)>();
            void Quad(Vec3 a, Vec3 b, Vec3 c, Vec3 d)
            {
                tris.Add((a, b, c));
                tris.Add((a, c, d));
            }
            Quad(P(r1, i, z0), P(r1, i + 1, z0), P(r1, i + 1, z1), P(r1, i, z1));
            Quad(P(r0, i, z0), P(r0, i + 1, z0), P(r0, i + 1, z1), P(r0, i, z1));
            Quad(P(r0, i, z1), P(r0, i + 1, z1), P(r1, i + 1, z1), P(r1, i, z1));
            Quad(P(r0, i, z0), P(r0, i + 1, z0), P(r1, i + 1, z0), P(r1, i, z0));
            if (i == 0) Quad(P(r0, 0, z0), P(r1, 0, z0), P(r1, 0, z1), P(r0, 0, z1));
            if (i == segments - 1) Quad(P(r0, segments, z0), P(r1, segments, z0), P(r1, segments, z1), P(r0, segments, z1));
            Add(tris, (P((r0 + r1) / 2, i, (z0 + z1) / 2) + P((r0 + r1) / 2, i + 1, (z0 + z1) / 2)) / 2);
        }
        return this;
    }

    /// <summary>A flat ring facing along ±Z (a copper pad round its hole).</summary>
    public MeshBuilder Ring(Vec3 centre, double inner, double outer, bool up, int segments = 12)
    {
        Vec3 P(double r, int i) => centre + new Vec3(r * Math.Cos(2 * Math.PI * i / segments), r * Math.Sin(2 * Math.PI * i / segments), 0);
        var behind = Transform(centre) - Transform(centre + new Vec3(0, 0, up ? 1 : -1)) + Transform(centre);
        for (var i = 0; i < segments; ++i)
        {
            Emit(Transform(P(inner, i)), Transform(P(outer, i)), Transform(P(outer, i + 1)), behind + (Transform(P(inner, i)) - Transform(centre)));
            Emit(Transform(P(inner, i)), Transform(P(outer, i + 1)), Transform(P(inner, i + 1)), behind + (Transform(P(inner, i)) - Transform(centre)));
        }
        return this;
    }

    /// <summary>A triangle as given: counter-clockwise seen from outside (for shapes that are not convex).</summary>
    public MeshBuilder Triangle(Vec3 a, Vec3 b, Vec3 c)
    {
        (a, b, c) = (Transform(a), Transform(b), Transform(c));
        if (Vec3.Cross(b - a, c - a).Length < 1e-12) return this;
        _corners.Add(a);
        _corners.Add(b);
        _corners.Add(c);
        return this;
    }

    /// <summary>A ball (two domes), for the bends of a wire.</summary>
    public MeshBuilder Sphere(Vec3 centre, double radius, int segments = 8)
    {
        Revolved(centre + new Vec3(0, 0, -radius), centre + new Vec3(0, 0, radius), Enumerable.Range(0, 9)
            .Select(i => Math.PI * i / 8).Select(a => ((1 - Math.Cos(a)) / 2, radius * Math.Sin(a))));
        return DomeMesh(centre, radius, radius, segments, Math.Max(2, segments / 4)).DomeMesh(centre, radius, -radius, segments, Math.Max(2, segments / 4));
    }

    /// <summary>
    /// A body of revolution along <paramref name="from"/> → <paramref name="to"/>: <paramref name="profile"/> gives the
    /// radius at each fraction of the length (fractions rising from 0 to 1), so it may be waisted like a resistor's
    /// body. Closed at both ends.
    /// </summary>
    public MeshBuilder Lathe(Vec3 from, Vec3 to, IReadOnlyList<(double At, double Radius)> profile, int segments = 16)
    {
        if (profile.Count < 2) return this;
        Revolved(from, to, profile);
        var length = to - from;
        var axis = length.Normalized;
        var helper = Math.Abs(axis.Z) < 0.9 ? new Vec3(0, 0, 1) : new Vec3(1, 0, 0);
        var u = Vec3.Cross(axis, helper).Normalized;
        var v = Vec3.Cross(axis, u);
        Vec3 On(double at) => from + length * at;
        Vec3 Ring(int k, int i)
        {
            var t = 2 * Math.PI * i / segments;
            return On(profile[k].At) + u * (profile[k].Radius * Math.Cos(t)) + v * (profile[k].Radius * Math.Sin(t));
        }
        for (var k = 0; k + 1 < profile.Count; ++k)
        {
            // Each band of the side faces away from the axis at its own middle, which holds for a waisted shape too.
            var tris = new List<(Vec3, Vec3, Vec3)>();
            for (var i = 0; i < segments; ++i)
            {
                tris.Add((Ring(k, i), Ring(k, i + 1), Ring(k + 1, i + 1)));
                tris.Add((Ring(k, i), Ring(k + 1, i + 1), Ring(k + 1, i)));
            }
            Add(tris, On((profile[k].At + profile[k + 1].At) / 2));
        }
        foreach (var (k, inward) in new[] { (0, 1e-3), (profile.Count - 1, -1e-3) })
        {
            if (profile[k].Radius <= 0) continue;
            var centre = On(profile[k].At);
            var cap = new List<(Vec3, Vec3, Vec3)>();
            for (var i = 0; i < segments; ++i) cap.Add((centre, Ring(k, i), Ring(k, i + 1)));
            Add(cap, On(profile[k].At + inward));
        }
        return this;
    }

    /// <summary>A flat round disc facing <paramref name="normal"/> (a hole or a copper pad on the board).</summary>
    public MeshBuilder Disc(Vec3 centre, double radius, Vec3 normal, int segments = 10)
    {
        var n = normal.Normalized;
        var helper = Math.Abs(n.Z) < 0.9 ? new Vec3(0, 0, 1) : new Vec3(1, 0, 0);
        var u = Vec3.Cross(n, helper).Normalized;
        var v = Vec3.Cross(n, u);
        Vec3 Rim(int i) => centre + u * (radius * Math.Cos(2 * Math.PI * i / segments)) + v * (radius * Math.Sin(2 * Math.PI * i / segments));
        var behind = Transform(centre) - Transform(centre + n) + Transform(centre);
        for (var i = 0; i < segments; ++i) Emit(Transform(centre), Transform(Rim(i)), Transform(Rim(i + 1)), behind);
        return this;
    }

    /// <summary>A flat square facing <paramref name="normal"/> (a hole's mark on the board).</summary>
    public MeshBuilder Square(Vec3 centre, double size, Vec3 normal)
    {
        var h = size / 2;
        var (a, b, c, d) = (centre + new Vec3(-h, -h, 0), centre + new Vec3(h, -h, 0), centre + new Vec3(h, h, 0), centre + new Vec3(-h, h, 0));
        var behind = Transform(centre) - Transform(centre + normal) + Transform(centre);
        foreach (var (p, q, r) in new[] { (a, b, c), (a, c, d) }) Emit(Transform(p), Transform(q), Transform(r), behind);
        return this;
    }

    private MeshBuilder Add(List<(Vec3 A, Vec3 B, Vec3 C)> triangles, Vec3 centre)
    {
        var inside = Transform(centre);
        foreach (var (a, b, c) in triangles) Emit(Transform(a), Transform(b), Transform(c), inside);
        return this;
    }

    // Keeps the triangle facing away from the inside point; drops degenerate ones.
    private void Emit(Vec3 a, Vec3 b, Vec3 c, Vec3 inside)
    {
        var n = Vec3.Cross(b - a, c - a);
        if (n.Length < 1e-12) return;
        var centroid = (a + b + c) / 3;
        if (Vec3.Dot(n, centroid - inside) < 0) (b, c) = (c, b);
        _corners.Add(a);
        _corners.Add(b);
        _corners.Add(c);
    }
}
