using System.Globalization;
using System.Text.RegularExpressions;
using CheeseBoard.Core.Documents;
using CheeseBoard.Core.Geometry;
using CheeseBoard.Core.Layouts;
using CheeseBoard.Core.Values;

namespace CheeseBoard.Core.ThreeD;

/// <summary>
/// The 3D model of a laid-out board, in millimetres: X along the columns, Y up the board (row A at the top, so the
/// model looks like the top view), Z up from the component side (the board's top is z = 0, its bottom −1.6). The board
/// with its holes, a copper pad under each (a stripboard: its strips, with the cuts) and solder on the used ones, bare wire underneath, jumpers lying on top, and every part from
/// its footprint: axial (lying or standing), radial, LED, TO-92, TO-220, DIP, trimmer, pin header and socket, terminal
/// block, push button, crystal, tube with socket, transformer and wire pads; anything else a box of the footprint's size
/// and height. The holes go through the board, and plastic bodies have rounded edges.
/// </summary>
public static partial class BoardModel
{
    /// <summary>The board's thickness.</summary>
    public const double Thickness = 1.6;

    private static readonly Rgba BoardColour = Rgba.Parse("#7b5b3a");
    private static readonly Rgba CopperColour = Rgba.Parse("#c98a4f");
    private static readonly Rgba StripColour = Rgba.Parse("#d9813f");
    private static readonly Rgba SolderColour = Rgba.Parse("#c4c8ce");
    private static readonly Rgba LeadColour = Rgba.Parse(ArtColors.Lead);

    private const double HoleRadius = 0.5;
    private const int HoleSegments = 12;

    public static Scene3 Build(Project project, Layout layout)
    {
        var board = layout.Board;
        var p = board.Pitch / 1e6;
        var analysis = BoardAnalysis.Analyze(project, layout);
        var meshes = new List<Mesh3>();
        Vec3 Hole(GridPoint h, double z = 0) => new(h.X * p, -h.Y * p, z);

        var bread = layout.Kind == LayoutKind.Breadboard;
        var pcb = layout.Kind == LayoutKind.Pcb;
        if (bread) meshes.AddRange(Plastic(layout, p));
        var screws = layout.Wires.OfType<MountingHole>().DistinctBy(h => h.At).ToList();
        if (!bread) meshes.Add(Substrate(board, p, screws, pcb ? analysis.Copper!.Items.Where(i => i.Pad is not null || i.Drill > 0.5).Select(i => (i.A / p).Round()).ToHashSet() : null));
        if (pcb) meshes.AddRange(Printed(analysis.Copper!, board, p));

        // Underneath, each hole sits in a copper pad (a single-sided perfboard), and a used one is filled with solder
        // around its lead. The pads lie a hair off the face so the depth test keeps them on top.
        var copper = new MeshBuilder("Copper", layout.Kind == LayoutKind.Stripboard ? StripColour : CopperColour) { IsDetail = true };
        var solder = new MeshBuilder("Solder", SolderColour) { IsDetail = true };
        var cuts = layout.Wires.OfType<TrackCut>().Select(c => c.Hole).ToHashSet();
        for (var y = 0; y < board.Rows && !bread; ++y)
        {
            for (var x = 0; x < board.Columns; ++x)
            {
                var hole = new GridPoint(x, y);
                // How far a screw's hole is from this one's middle: it takes the pad away, or some of it.
                var near = screws.Select(s => (GridPoint.Distance(s.At, hole) * p) - (s.Drill / 2)).DefaultIfEmpty(double.MaxValue).Min();
                if (pcb || near < HoleRadius + 0.1) { }
                else if (layout.Kind != LayoutKind.Stripboard)
                {
                    copper.Ring(Hole(hole, -Thickness - 0.03), HoleRadius, Math.Min(0.95, near - 0.02), up: false, HoleSegments);
                }
                else if (!cuts.Contains(hole))
                {
                    StripTile(copper, Hole(hole, -Thickness - 0.03), Reach(-1, x == 0), Reach(1, x == board.Columns - 1), Math.Min(0.85, near - 0.02));

                    double Reach(int side, bool last) => Math.Min(last ? 1.05 : p / 2, screws.Any(s => s.At.Y == y && Math.Sign(s.At.X - x) == side) ? near - 0.02 : p);
                }

                if (analysis.IsUsed(hole)) solder.Lathe(Hole(hole, -Thickness - 0.02), Hole(hole, -Thickness - 0.75), SolderFillet, 12);
            }
        }

        // Bare wire under the board; jumpers lie on top, their bare ends bent down through the holes.
        var wire = new MeshBuilder("Wire", SolderColour) { IsDetail = true };
        var jumpers = 0;
        var colours = WireColours.Of(layout, analysis);
        foreach (var w in layout.Wires)
        {
            switch (w)
            {
                case Trace t:
                    for (var i = 1; i < t.Path.Length; ++i)
                    {
                        wire.Cylinder(Hole(t.Path[i - 1], -Thickness - 0.35), Hole(t.Path[i], -Thickness - 0.35), 0.3, 8);
                        if (i + 1 < t.Path.Length && !Collinear(t.Path[i - 1], t.Path[i], t.Path[i + 1])) wire.Sphere(Hole(t.Path[i], -Thickness - 0.35), 0.3, 8);
                    }
                    break;
                case Jumper j when bread:
                    meshes.AddRange(Arch(j, $"Wire {++jumpers}", Rgba.Parse(colours[j.Id]), Hole));
                    break;
                case Jumper j:
                    var insulation = new MeshBuilder($"Jumper {++jumpers}", Rgba.Parse(colours[j.Id])) { IsDetail = true };
                    var bare = new MeshBuilder($"Jumper {jumpers} ends", LeadColour) { IsDetail = true };
                    const double over = 0.55;
                    var (a, b) = (Hole(j.A, over), Hole(j.B, over));
                    var along = (b - a).Normalized;
                    var inset = Math.Min(0.9, (b - a).Length / 3);
                    insulation.Cylinder(a + along * inset, b - along * inset, 0.5, 12);
                    foreach (var (end, bend) in new[] { (j.A, a), (j.B, b) })
                    {
                        bare.Cylinder(Hole(end, -Thickness - 0.9), bend, 0.28, 8);
                        bare.Sphere(bend, 0.28, 8);
                    }
                    bare.Cylinder(a, a + along * inset, 0.28, 8).Cylinder(b, b - along * inset, 0.28, 8);
                    meshes.Add(insulation.Build());
                    meshes.Add(bare.Build());
                    break;
            }
        }
        meshes.AddRange(new[] { copper, solder, wire }.Where(b => !b.IsEmpty).Select(b => b.Build()));

        var flying = new List<FlyingLead>();
        var parts = analysis.Placed.Select(part => (part.Component.Designator, Meshes: Part(part, p, flying).ToList())).ToList();
        foreach (var (_, partMeshes) in parts) meshes.AddRange(partMeshes);
        var obstacles = parts.SelectMany(x => x.Meshes.Select(m => (x.Designator, Bounds: new Scene3([m]).Bounds))).ToList();
        meshes.AddRange(Flying(flying, board, p, obstacles));
        return new([.. meshes]);
    }

    private const double BreadThickness = 8.5;

    private static readonly Rgba MaskColour = Rgba.Parse("#1c5c38");

    // A breadboard's body: two halves and the floor of the groove between them, the rails' lines, and the holes as dark
    // squares (they do not go through).
    private static IEnumerable<Mesh3> Plastic(Layout layout, double p)
    {
        var (left, right) = (-p / 2, (layout.Board.Columns - 0.5) * p);
        double Y(double row) => -row * p;
        var (upper, lower) = (Breadboard.UpperRow + Breadboard.HalfRows - 0.25, Breadboard.LowerRow - 0.75);
        yield return new MeshBuilder("Breadboard", Rgba.Parse("#eeece4"))
            .Box(new(left, Y(upper), -BreadThickness), new(right, Y(-0.5), 0))
            .Box(new(left, Y(Breadboard.Rows - 0.5), -BreadThickness), new(right, Y(lower), 0)).Build();
        yield return new MeshBuilder("Groove", Rgba.Parse("#d6d3c7")).Box(new(left, Y(lower), -BreadThickness), new(right, Y(upper), -3)).Build();
        foreach (var plus in (bool[])[true, false])
        {
            var lines = new MeshBuilder(plus ? "Plus lines" : "Minus lines", Rgba.Parse(plus ? "#d8423a" : "#2f5fb8")) { IsDetail = true };
            foreach (var row in Breadboard.RailRows.Where(r => Breadboard.IsPlus(r) == plus))
            {
                var y = Y(row + (plus ? -0.4 : 0.4));
                lines.Box(new(0, y - 0.1, 0), new((layout.Board.Columns - 1) * p, y + 0.1, 0.03));
            }
            yield return lines.Build();
        }
        var holes = new MeshBuilder("Holes", Rgba.Parse("#3f3f42")) { IsDetail = true };
        foreach (var hole in BoardConductors.Of(layout).Pieces.SelectMany(h => h)) holes.Square(new(hole.X * p, -hole.Y * p, 0.03), 0.9, new(0, 0, 1));
        yield return holes.Build();
    }

    // A PCB's copper: flat shapes a hair above each other on both faces (fill, the gaps in it, tracks, pads), tracks and
    // fill under the green mask, pads bare.
    private static IEnumerable<Mesh3> Printed(PcbCopper copper, BoardSpec board, double p)
    {
        var rules = copper.Rules;
        var tracks = new MeshBuilder("Tracks", Rgba.Parse("#3f9a5f")) { IsDetail = true };
        var gaps = new MeshBuilder("Mask", MaskColour) { IsDetail = true };
        var pads = new MeshBuilder("Pads", Rgba.Parse("#e3c16f")) { IsDetail = true };
        var holes = new MeshBuilder("Via holes", Rgba.Parse("#1a1a1a")) { IsDetail = true };
        foreach (var layer in (CopperLayer[])[CopperLayer.Bottom, CopperLayer.Top])
        {
            var up = layer == CopperLayer.Top;
            double Z(int level) => up ? 0.03 * level : -Thickness - (0.03 * level);
            if (rules.CopperLayers.Contains(layer) && rules.Pour(layer) is { } net)
            {
                var inset = (p / 2) - Units.ToMm(PcbRules.EdgeClearance);
                Quad(tracks, new(-inset, -inset), new(((board.Columns - 1) * p) + inset, -inset), new(((board.Columns - 1) * p) + inset, ((board.Rows - 1) * p) + inset), new(-inset, ((board.Rows - 1) * p) + inset), Z(1), up);
                foreach (var screw in copper.Screws) Flat(gaps, screw, 0, Z(2), up);
                for (var i = 0; i < copper.Items.Count; ++i)
                {
                    var item = copper.Items[i];
                    if (!item.IsOn(layer)) continue;
                    if (!copper.NetsOf(copper.Group(i)).Contains(net))
                    {
                        Flat(gaps, item, Units.ToMm(rules.Clearance), Z(2), up);
                        continue;
                    }
                    if (item.Drill <= 0) continue;
                    Flat(gaps, item, Units.ToMm(PcbRules.ThermalGap), Z(2), up);
                    var reach = item.Radius + Units.ToMm(PcbRules.ThermalGap);
                    foreach (var arm in (Vec2[])[new(reach, 0), new(0, reach)])
                    {
                        Flat(tracks, new(layer, item.A - arm, item.A + arm, Units.ToMm(PcbRules.SpokeWidth) / 2, false, 0, null, null), 0, Z(3), up);
                    }
                }
            }
            foreach (var item in copper.Items.Where(i => i.Layer == layer)) Flat(tracks, item, 0, Z(3), up);
            foreach (var item in copper.Items.Where(i => i.Layer is null))
            {
                var via = item.Pad is null && item.Drill <= 0.5;
                // On a single-sided board the pads are underneath only.
                if (up && rules.Layers == 1) continue;
                if (via) Flat(tracks, item, 0, Z(4), up);
                else if (item.IsSquare) SquarePad(pads, item, Z(4), up);
                else pads.Ring(new(item.A.X, -item.A.Y, Z(4)), HoleRadius, item.Radius, up, 20);
                if (via) holes.Disc(new(item.A.X, -item.A.Y, Z(5)), item.Drill / 2, new(0, 0, up ? 1 : -1), 10);
            }
        }
        return new[] { tracks, gaps, pads, holes }.Where(b => !b.IsEmpty).Select(b => b.Build());

        static void Quad(MeshBuilder mesh, Vec2 a, Vec2 b, Vec2 c, Vec2 d, double z, bool up)
        {
            // Y is down in the layout: clockwise there is counter-clockwise from below.
            Vec3 V(Vec2 v) => new(v.X, -v.Y, z);
            if (up) mesh.Triangle(V(a), V(d), V(c)).Triangle(V(a), V(c), V(b));
            else mesh.Triangle(V(a), V(c), V(d)).Triangle(V(a), V(b), V(c));
        }

        static void Flat(MeshBuilder mesh, CopperItem item, double wider, double z, bool up)
        {
            var radius = item.Radius + wider;
            if (item.IsSquare)
            {
                Quad(mesh, item.A + new Vec2(-radius, -radius), item.A + new Vec2(radius, -radius), item.A + new Vec2(radius, radius), item.A + new Vec2(-radius, radius), z, up);
                return;
            }
            mesh.Disc(new(item.A.X, -item.A.Y, z), radius, new(0, 0, up ? 1 : -1), 12);
            if (item.A == item.B) return;
            mesh.Disc(new(item.B.X, -item.B.Y, z), radius, new(0, 0, up ? 1 : -1), 12);
            var along = (item.B - item.A) / (item.B - item.A).Length * radius;
            var side = new Vec2(along.Y, -along.X);
            Quad(mesh, item.A + side, item.B + side, item.B - side, item.A - side, z, up);
        }

        static void SquarePad(MeshBuilder mesh, CopperItem item, double z, bool up)
        {
            const int segments = 16;
            var centre = new Vec3(item.A.X, -item.A.Y, z);
            for (var i = 0; i < segments; ++i)
            {
                Vec3 At(int k, bool outer)
                {
                    var (c, s) = (Math.Cos(2 * Math.PI * k / segments), Math.Sin(2 * Math.PI * k / segments));
                    return centre + (new Vec3(c, s, 0) * (outer ? item.Radius / Math.Max(Math.Abs(c), Math.Abs(s)) : HoleRadius));
                }
                var (a, b, c2, d) = (At(i, false), At(i, true), At(i + 1, true), At(i + 1, false));
                if (up) mesh.Triangle(a, b, c2).Triangle(a, c2, d);
                else mesh.Triangle(a, c2, b).Triangle(a, d, c2);
            }
        }
    }

    // A breadboard wire: up from a hole, over in an arch that is higher the longer it is, and down.
    private static IEnumerable<Mesh3> Arch(Jumper jumper, string name, Rgba colour, Func<GridPoint, double, Vec3> hole)
    {
        var (a, b) = (hole(jumper.A, 0), hole(jumper.B, 0));
        var height = 3 + Math.Min(9, (b - a).Length * 0.22);
        var path = Enumerable.Range(0, 17).Select(i => i / 16.0)
            .Select(t => a + ((b - a) * (t - (Math.Sin(2 * Math.PI * t) / (2 * Math.PI) * 0.8))) + new Vec3(0, 0, 1 + (height * Math.Pow(Math.Sin(Math.PI * t), 0.7)))).ToList();
        yield return new MeshBuilder(name, colour) { IsDetail = true }.Tube(path, 0.6, 10).Build();
        yield return new MeshBuilder($"{name} ends", LeadColour) { IsDetail = true }
            .Cylinder(a - new Vec3(0, 0, 3), a + new Vec3(0, 0, 1.1), 0.32, 8).Cylinder(b - new Vec3(0, 0, 3), b + new Vec3(0, 0, 1.1), 0.32, 8).Build();
    }

    // A strip's copper round one hole, facing down: the band between the hole and the tile's outline.
    private static void StripTile(MeshBuilder mesh, Vec3 centre, double left, double right, double halfWidth)
    {
        // Through the tile's corners, so its outline is straight.
        var (atRight, atLeft) = (Math.Atan2(halfWidth, right), Math.Atan2(halfWidth, left));
        double[] angles = [.. Enumerable.Range(0, HoleSegments).Select(i => 2 * Math.PI * i / HoleSegments)
            .Concat([atRight, Math.PI - atLeft, Math.PI + atLeft, (2 * Math.PI) - atRight]).Order()];
        Vec3 Inner(double a) => centre + new Vec3(HoleRadius * Math.Cos(a), HoleRadius * Math.Sin(a), 0);
        Vec3 Outer(double a) => centre + (new Vec3(Math.Cos(a), Math.Sin(a), 0)
            * Math.Min((Math.Cos(a) > 0 ? right : left) / Math.Max(Math.Abs(Math.Cos(a)), 1e-9), halfWidth / Math.Max(Math.Abs(Math.Sin(a)), 1e-9)));
        for (var i = 0; i < angles.Length; ++i)
        {
            var (a, b) = (angles[i], angles[(i + 1) % angles.Length]);
            mesh.Triangle(Inner(a), Inner(b), Outer(b));
            mesh.Triangle(Inner(a), Outer(b), Outer(a));
        }
    }

    // The board itself, one closed mesh: a tile per hole (the top and bottom faces round the hole, and the hole's wall),
    // the four corner tiles rounded, and the edge all the way round. The holes go through: one sees the bench, or the
    // light, through every hole that has no lead in it.
    // With a set of holes (a PCB), only those are drilled.
    private static Mesh3 Substrate(BoardSpec board, double p, List<MountingHole> screws, HashSet<GridPoint>? drilled)
    {
        var mesh = new MeshBuilder("Board", drilled is null ? BoardColour : MaskColour);
        var h = p / 2;
        var (top, bottom) = (0.0, -Thickness);
        var inner = new (double X, double Y)[HoleSegments];
        for (var i = 0; i < HoleSegments; ++i) inner[i] = (HoleRadius * Math.Cos(2 * Math.PI * i / HoleSegments), HoleRadius * Math.Sin(2 * Math.PI * i / HoleSegments));
        var outer = new List<(double X, double Y, double Angle, bool Edge)>();
        for (var y = 0; y < board.Rows; ++y)
        {
            for (var x = 0; x < board.Columns; ++x)
            {
                var (cx, cy) = (x * p, -y * p);
                // The tile's outline, counter-clockwise from the middle of its right side; Edge says whether the stretch
                // from a point to the next is the board's edge. Side k is right, top (row A), left, bottom.
                bool[] side = [x == board.Columns - 1, y == 0, x == 0, y == board.Rows - 1];
                outer.Clear();
                for (var k = 0; k < 4; ++k)
                {
                    var a = Math.PI / 2 * k;
                    var (here, next) = (side[k], side[(k + 1) % 4]);
                    if (here && next)
                    {
                        for (var i = 0; i < 4; ++i) outer.Add((h * Math.Cos(a + Math.PI / 8 * i), h * Math.Sin(a + Math.PI / 8 * i), a + Math.PI / 8 * i, true));
                    }
                    else
                    {
                        outer.Add((h * Math.Cos(a), h * Math.Sin(a), a, here));
                        outer.Add((h * Math.Sqrt(2) * Math.Cos(a + Math.PI / 4), h * Math.Sqrt(2) * Math.Sin(a + Math.PI / 4), a + Math.PI / 4, next));
                    }
                }
                var isDrilled = drilled?.Contains(new(x, y)) != false;
                foreach (var screw in screws)
                {
                    var at = new Vec2((screw.At.X * p) - cx, (-screw.At.Y * p) - cy);
                    if (at.Length - (screw.Drill / 2) > h * Math.Sqrt(2)) continue;
                    if (at.Length < 0.01)
                    {
                        Slivers(mesh, new(cx, cy), h, screw.Drill / 2, top, bottom);
                        outer.Clear();
                        break;
                    }
                    if (at.Length - (screw.Drill / 2) < HoleRadius + 0.05) isDrilled = false;
                    Bite(outer, at, screw.Drill / 2);
                }
                if (outer.Count == 0) continue;
                Vec3 I(int i, double z) => new(cx + inner[i % HoleSegments].X, cy + inner[i % HoleSegments].Y, z);
                Vec3 O(int j, double z) => new(cx + outer[j % outer.Count].X, cy + outer[j % outer.Count].Y, z);

                // The board's edge, facing out.
                for (var j = 0; j < outer.Count; ++j)
                {
                    if (!outer[j].Edge) continue;
                    mesh.Triangle(O(j, top), O(j, bottom), O(j + 1, top));
                    mesh.Triangle(O(j + 1, top), O(j, bottom), O(j + 1, bottom));
                }
                if (!isDrilled)
                {
                    for (var j = 0; j < outer.Count; ++j)
                    {
                        mesh.Triangle(new(cx, cy, top), O(j, top), O(j + 1, top));
                        mesh.Triangle(new(cx, cy, bottom), O(j + 1, bottom), O(j, bottom));
                    }
                    continue;
                }

                // Both faces: the band between the hole and the outline, walking both round by angle.
                var (ii, jj) = (0, 0);
                while (ii < HoleSegments || jj < outer.Count)
                {
                    var nextInner = ii < HoleSegments ? 2 * Math.PI * (ii + 1) / HoleSegments : double.MaxValue;
                    var nextOuter = jj < outer.Count ? (jj + 1 < outer.Count ? outer[jj + 1].Angle : 2 * Math.PI) : double.MaxValue;
                    if (nextInner <= nextOuter)
                    {
                        mesh.Triangle(I(ii, top), O(jj, top), I(ii + 1, top));
                        mesh.Triangle(I(ii, bottom), I(ii + 1, bottom), O(jj, bottom));
                        ++ii;
                    }
                    else
                    {
                        mesh.Triangle(I(ii, top), O(jj, top), O(jj + 1, top));
                        mesh.Triangle(I(ii, bottom), O(jj + 1, bottom), O(jj, bottom));
                        ++jj;
                    }
                }
                // The hole's wall, facing its axis.
                for (var i = 0; i < HoleSegments; ++i)
                {
                    mesh.Triangle(I(i, top), I(i + 1, top), I(i, bottom));
                    mesh.Triangle(I(i + 1, top), I(i + 1, bottom), I(i, bottom));
                }
            }
        }
        var (left, right, upper, lower) = (-h, (board.Columns - 0.5) * p, h, -(board.Rows - 0.5) * p);
        // Counter-clockwise from the right side: along the edge to a corner, round it by its arc.
        mesh.Solid(
            [
                new(new(right, upper - h, bottom), new Vec3(right - h, upper - h, bottom)), new(new(right - h, upper, bottom)),
                new(new(left + h, upper, bottom), new Vec3(left + h, upper - h, bottom)), new(new(left, upper - h, bottom)),
                new(new(left, lower + h, bottom), new Vec3(left + h, lower + h, bottom)), new(new(left + h, lower, bottom)),
                new(new(right - h, lower, bottom), new Vec3(right - h, lower + h, bottom)), new(new(right, lower + h, bottom)),
            ],
            new(0, 0, Thickness),
            from y in Enumerable.Range(0, board.Rows)
            from x in Enumerable.Range(0, board.Columns)
            where drilled?.Contains(new(x, y)) != false
            where screws.All(s => (GridPoint.Distance(s.At, new(x, y)) * p) - (s.Drill / 2) >= HoleRadius + 0.05)
            select (new Vec3(x * p, -y * p, bottom), HoleRadius),
            screws.Where(s => s.Margin(board) > 0).Select(s => (new Vec3(s.At.X * p, -s.At.Y * p, bottom), s.Drill / 2)));
        return mesh.Build();
    }

    // Takes a screw's round hole out of a tile's outline (seen from the tile's middle, which stays outside it): the points in
    // the hole go, and its rim comes in their place.
    private static void Bite(List<(double X, double Y, double Angle, bool Edge)> outline, Vec2 centre, double radius)
    {
        var old = outline.ToArray();
        var points = new List<(double X, double Y, double Angle, bool OnRim)>();
        void Add(double x, double y, bool onRim)
        {
            var angle = Math.Atan2(y, x);
            if (angle < -1e-9) angle += 2 * Math.PI;
            points.Add((x, y, Math.Max(0, angle), onRim));
        }
        var crossings = new List<double>();
        for (var i = 0; i < old.Length; ++i)
        {
            var (a, b) = (new Vec2(old[i].X, old[i].Y), new Vec2(old[(i + 1) % old.Length].X, old[(i + 1) % old.Length].Y));
            if ((a - centre).Length > radius + 1e-9) points.Add((a.X, a.Y, old[i].Angle, false));
            // Where this side crosses the rim.
            var (d, f) = (b - a, a - centre);
            var (qa, qb, qc) = ((d.X * d.X) + (d.Y * d.Y), 2 * ((f.X * d.X) + (f.Y * d.Y)), (f.X * f.X) + (f.Y * f.Y) - (radius * radius));
            var disc = (qb * qb) - (4 * qa * qc);
            if (disc <= 0) continue;
            foreach (var t in (double[])[(-qb - Math.Sqrt(disc)) / (2 * qa), (-qb + Math.Sqrt(disc)) / (2 * qa)])
            {
                if (t is < 0 or >= 1) continue;
                var at = a + (d * t);
                Add(at.X, at.Y, true);
                crossings.Add(Math.Atan2(at.Y, at.X));
            }
        }
        if (crossings.Count != 2) return;
        // The rim between the two, as seen from the tile's middle.
        var towards = Math.Atan2(centre.Y, centre.X);
        var (low, high) = (crossings.Min(c => Turn(c - towards)), crossings.Max(c => Turn(c - towards)));
        var steps = Math.Max(2, (int)Math.Ceiling((high - low) / 0.15));
        var angles = Enumerable.Range(1, steps - 1).Select(i => low + ((high - low) * i / steps)).Where(a => Math.Abs(a) > 1e-6).Append(0).Where(a => a > low && a < high);
        foreach (var a in angles)
        {
            // The near side of the circle along this ray.
            var distance = (centre.Length * Math.Cos(a)) - Math.Sqrt(Math.Max(0, (radius * radius) - Math.Pow(centre.Length * Math.Sin(a), 2)));
            Add(distance * Math.Cos(a + towards), distance * Math.Sin(a + towards), true);
        }
        points.Sort((a, b) => a.Angle.CompareTo(b.Angle));
        outline.Clear();
        for (var i = 0; i < points.Count; ++i)
        {
            var (here, next) = (points[i], points[(i + 1) % points.Count]);
            var middle = (here.Angle + (i + 1 < points.Count ? next.Angle : 2 * Math.PI)) / 2;
            outline.Add((here.X, here.Y, here.Angle, (here.OnRim && next.OnRim) || old.Last(o => o.Angle <= middle).Edge));
        }

        static double Turn(double a) => Math.IEEERemainder(a, 2 * Math.PI);
    }

    // What a screw's hole leaves of the tile it is in the middle of: its four corners, or nothing.
    private static void Slivers(MeshBuilder mesh, Vec2 centre, double h, double radius, double top, double bottom)
    {
        if (radius >= h * Math.Sqrt(2)) return;
        // From the tile's side to its corner, and round the rim back.
        var start = Math.Acos(Math.Min(1, h / radius));
        for (var k = 0; k < 4; ++k)
        {
            var turn = Math.PI / 2 * k;
            Vec3 At(double angle, double r, double z) => new(centre.X + (r * Math.Cos(angle + turn)), centre.Y + (r * Math.Sin(angle + turn)), z);
            const int steps = 4;
            double Angle(int i) => start + (((Math.PI / 2) - (2 * start)) * i / steps);
            for (var i = 0; i < steps; ++i)
            {
                var (a, b) = (Angle(i), Angle(i + 1));
                mesh.Triangle(At(Math.PI / 4, h * Math.Sqrt(2), top), At(b, radius, top), At(a, radius, top));
                mesh.Triangle(At(Math.PI / 4, h * Math.Sqrt(2), bottom), At(a, radius, bottom), At(b, radius, bottom));
                mesh.Triangle(At(a, radius, top), At(b, radius, top), At(a, radius, bottom));
                mesh.Triangle(At(b, radius, top), At(b, radius, bottom), At(a, radius, bottom));
            }
        }
    }

    // An off-board part's wire, from its hole.
    private sealed record FlyingLead(string Name, string Designator, string Colour, Vec3 Pad);

    // Each wire goes off over the nearest edge, high enough to clear the parts and the wires on its way. Two that go the
    // same way never do along one line: the later one takes another edge.
    private static IEnumerable<Mesh3> Flying(List<FlyingLead> leads, BoardSpec board, double p, List<(string Designator, (Vec3 Min, Vec3 Max) Bounds)> obstacles)
    {
        var (x0, x1, y0, y1) = (-0.5 * p, (board.Columns - 0.5) * p, -(board.Rows - 0.5) * p, 0.5 * p);
        (Vec3 Way, double Distance)[] Ways(Vec3 pad) =>
        [
            .. new[] { (new Vec3(-1, 0, 0), pad.X - x0), (new Vec3(1, 0, 0), x1 - pad.X), (new Vec3(0, 1, 0), y1 - pad.Y), (new Vec3(0, -1, 0), pad.Y - y0) }.OrderBy(w => w.Item2),
        ];
        var taken = new List<(Vec3 Way, Vec3 Pad)>();
        // The shortest ones first: they stay low and the longer ones go over them.
        foreach (var lead in leads.OrderBy(l => Ways(l.Pad)[0].Distance))
        {
            var ways = Ways(lead.Pad);
            var free = ways.Where(w => !taken.Any(t => t.Way == w.Way && Math.Abs(w.Way.X != 0 ? t.Pad.Y - lead.Pad.Y : t.Pad.X - lead.Pad.X) < 1.5)).ToList();
            var (way, distance) = free.Count > 0 ? free[0] : ways[0];
            taken.Add((way, lead.Pad));
            var far = lead.Pad + (way * (distance + 2));
            var (low, high) = (new Vec3(Math.Min(lead.Pad.X, far.X), Math.Min(lead.Pad.Y, far.Y), 0), new Vec3(Math.Max(lead.Pad.X, far.X), Math.Max(lead.Pad.Y, far.Y), 0));
            var clear = obstacles
                .Where(o => o.Bounds.Max.X > low.X - 1.5 && o.Bounds.Min.X < high.X + 1.5 && o.Bounds.Max.Y > low.Y - 1.5 && o.Bounds.Min.Y < high.Y + 1.5)
                .Select(o => o.Bounds.Max.Z).Append(0).Max();
            var height = Math.Max(2.5, clear + 1.5);
            obstacles.Add((lead.Designator, (low - new Vec3(0.6, 0.6, 0), high + new Vec3(0.6, 0.6, height + 0.6))));
            foreach (var mesh in Flying(lead, way, distance, height)) yield return mesh;
        }
    }

    // Up from the hole, level to just past the board's edge, down to the board's level and on outward like a cable,
    // ending in a stripped tip: the wire plainly goes somewhere else.
    private static IEnumerable<Mesh3> Flying(FlyingLead lead, Vec3 along, double distance, double height)
    {
        const double radius = 0.6;
        var pad = lead.Pad;
        var level = -Thickness / 2;
        var up = pad with { Z = height };
        var over = up + along * (distance + 2);
        var outside = over + along * (height - level) + new Vec3(0, 0, level - height);
        var end = outside + along * 12;
        var wire = new MeshBuilder(lead.Name, Rgba.Parse(lead.Colour)) { IsDetail = true };
        wire.Cylinder(pad with { Z = 0 }, up, radius, 12).Sphere(up, radius, 12).Cylinder(up, over, radius, 12)
            .Sphere(over, radius, 12).Cylinder(over, outside, radius, 12).Sphere(outside, radius, 12).Cylinder(outside, end, radius, 12);
        var tip = new MeshBuilder($"{lead.Name} tip", CopperColour) { IsDetail = true };
        tip.Cylinder(end, end + along * 2.5, 0.35, 8);
        return [wire.Build(), tip.Build()];
    }

    // A solder joint: a low cone with a rounded flank, widest on the pad.
    private static readonly (double, double)[] SolderFillet = [(0, 0.88), (0.35, 0.78), (0.65, 0.55), (0.9, 0.32), (1, 0.22)];

    // A resistor's body: wide end caps and a slimmer waist, rounded at the ends (fractions of the length and radius).
    private static readonly (double, double)[] ResistorProfile =
        [(0, 0.55), (0.03, 0.85), (0.07, 1), (0.24, 1), (0.3, 0.86), (0.7, 0.86), (0.76, 1), (0.93, 1), (0.97, 0.85), (1, 0.55)];

    // A diode's body: a plain cylinder with rounded ends.
    private static readonly (double, double)[] DiodeProfile = [(0, 0.6), (0.05, 0.92), (0.1, 1), (0.9, 1), (0.95, 0.92), (1, 0.6)];

    private static double RadiusAt((double At, double Radius)[] profile, double at)
    {
        for (var i = 1; i < profile.Length; ++i)
        {
            if (at <= profile[i].At)
            {
                var (a, b) = (profile[i - 1], profile[i]);
                return a.Radius + (b.Radius - a.Radius) * (at - a.At) / Math.Max(b.At - a.At, 1e-9);
            }
        }
        return profile[^1].Radius;
    }

    private static bool Collinear(GridPoint a, GridPoint b, GridPoint c) => (b.X - a.X) * (c.Y - b.Y) == (b.Y - a.Y) * (c.X - b.X);

    // A part from its footprint, built in the footprint's frame (millimetres, Y down like the footprint) and placed.
    private static IEnumerable<Mesh3> Part(PlacedPart part, double p, List<FlyingLead> flying)
    {
        var placement = part.Placement;
        Vec3 Place(Vec3 local)
        {
            var at = placement.Apply(new Vec2(local.X / p, local.Y / p));
            return new(at.X * p, -at.Y * p, local.Z);
        }
        var builders = new Dictionary<string, MeshBuilder>(StringComparer.Ordinal);
        MeshBuilder B(string colour, string what = "")
        {
            var key = colour + what;
            if (!builders.TryGetValue(key, out var b))
            {
                b = new MeshBuilder($"{part.Component.Designator}{(what.Length > 0 ? " " + what : "")}", Rgba.Parse(colour), Place)
                {
                    IsDetail = what is "leads" or "stripe" or "notch" or "pin 1" or "slot" or "slots" or "track" or "holes" || what.StartsWith("band", StringComparison.Ordinal),
                };
                builders[key] = b;
            }
            return b;
        }
        var footprint = part.Footprint;
        var pads = footprint.Pads.Select(pad => new Vec3(pad.Offset.X * p, pad.Offset.Y * p, 0)).ToList();
        var body = footprint.Body;
        var (bx0, by0, bx1, by1) = (body.Min.X * p, body.Min.Y * p, body.Max.X * p, body.Max.Y * p);
        var value = part.Component.Value;
        var id = footprint.Id;

        // Leads go through the board and stick out a little underneath.
        void Lead(Vec3 pad, double top, double radius = 0.3) => B(ArtColors.Lead, "leads").Cylinder(pad with { Z = -Thickness - 0.9 }, pad with { Z = top }, radius, 8);

        // A stamped lead (an IC's, a TO-220's): a flat strip instead of a round wire.
        void Strip(Vec3 pad, double top, double halfX, double halfY) =>
            B(ArtColors.Lead, "leads").Box(new(pad.X - halfX, pad.Y - halfY, -Thickness - 0.9), new(pad.X + halfX, pad.Y + halfY, top));

        // A panel part's threaded bush and its shaft, standing on a body whose top is at z.
        void Shaft(Vec3 c, double z)
        {
            B("#b9bdc4", "bush").Lathe(c with { Z = z }, c with { Z = z + 6 }, [(0, 4.4), (0.15, 4.4), (0.151, 3.5), (0.95, 3.5), (1, 3.2)], 24);
            B("#d9d5c6", "shaft").Lathe(c with { Z = z + 5.9 }, c with { Z = z + 15 }, [(0, 3), (0.95, 3), (1, 2.7)], 24);
        }

        // An axial part's body between two points, with a resistor's colour bands or a diode's cathode band.
        void AxialBody(string kind, Vec3 from, Vec3 to, double r)
        {
            var colour = kind switch { "r" => ArtColors.ResistorBody, "dg" => ArtColors.GlassDiodeBody, _ => ArtColors.DiodeBody };
            var profile = kind == "r" ? ResistorProfile : DiodeProfile;
            B(colour, "body").Lathe(from, to, [.. profile.Select(q => (q.Item1, q.Item2 * r))], 18);
            // A band: a short ring just proud of the body where it sits.
            void Band(string hex, string what, double start, double end)
            {
                var ring = profile.Where(q => q.Item1 > start && q.Item1 < end).Select(q => q.Item1).Prepend(start).Append(end)
                    .Select(at => ((at - start) / (end - start), RadiusAt(profile, at) * r + 0.04)).ToList();
                B(hex, what).Lathe(from + (to - from) * start, from + (to - from) * end, ring, 18);
            }
            if (kind == "r" && ValueText.Parse(value, Unit.Ohm) is { } ohms)
            {
                // The first band on the first cap, the tolerance band on the other one, the rest spread over the waist.
                var bands = ColorBands.For(ohms).Bands.ToList();
                var middle = bands.Count - 2;
                for (var i = 0; i < bands.Count; ++i)
                {
                    var at = i == 0 ? 0.13 : i == bands.Count - 1 ? 0.8 : 0.33 + (0.34 * (i - 0.5) / middle) - 0.04;
                    Band(BandHex(bands[i]), $"band {i + 1}", at, at + 0.08);
                }
            }
            else if (kind != "r")
            {
                // The cathode band on pad 1's end.
                Band(kind == "dg" ? ArtColors.DiodeBody : ArtColors.CathodeBand, "band", 0.12, 0.26);
            }
        }

        if (AxialId().Match(id) is { Success: true } axial && pads.Count == 2)
        {
            var (length, diameter) = axial.Groups[2].Success
                ? (Num(axial.Groups[2].Value), Num(axial.Groups[3].Value))
                : (6.3, 2.5);
            var span = pads[1].X - pads[0].X;
            length = Math.Min(length, Math.Max(span - 1.5, 1.5));
            var r = diameter / 2;
            var z = r + 0.4;
            var c = (pads[0] + pads[1]) / 2;
            var (left, right) = (c with { X = c.X - length / 2, Z = z }, c with { X = c.X + length / 2, Z = z });
            AxialBody(axial.Groups[1].Value, left, right, r);
            foreach (var pad in pads)
            {
                // Up through the board, a bend, and along into the body's end.
                var end = pad.X < c.X ? left : right;
                B(ArtColors.Lead, "leads").Tube([pad with { Z = -Thickness - 0.9 }, pad with { Z = z }, end + (c with { Z = z } - end).Normalized * 0.3], 0.3);
            }
        }
        else if (AxialStandingId().Match(id) is { Success: true } standing && pads.Count == 2)
        {
            // Upright on pad 1; the other lead comes out of the top and bends back down to pad 2.
            const double r = 1.25;
            var (foot, head) = (pads[0] with { Z = 0.8 }, pads[0] with { Z = 7.1 });
            AxialBody(standing.Groups[1].Value, foot, head, r);
            var over = head.Z + 1.3;
            var along = (pads[1] - pads[0]).Normalized;
            B(ArtColors.Lead, "leads").Tube(
            [
                pads[0] with { Z = -Thickness - 0.9 }, pads[0] with { Z = over - 0.5 }, pads[0] + along * 0.5 + new Vec3(0, 0, over),
                pads[1] - along * 0.5 + new Vec3(0, 0, over), pads[1] with { Z = over - 0.5 }, pads[1] with { Z = -Thickness - 0.9 },
            ], 0.3);
        }
        else if (id.StartsWith("radial-cp-", StringComparison.Ordinal) && id.EndsWith(Footprints.LyingSuffix, StringComparison.Ordinal))
        {
            // The can on its side, its leads bent up into the foot; the minus stripe is turned up and to pad 2's side.
            var r = (footprint.Height - 0.5) / 2;
            var (cx, z) = ((pads[0].X + pads[1].X) / 2, r + 0.15);
            var (foot, head) = (new Vec3(cx, -1.6, z), new Vec3(cx, by0, z));
            var h = (head - foot).Length;
            B(ArtColors.ElcoBody, "body").Lathe(foot, head,
            [
                (0, r * 0.86), (0.25 / h, r), (1.0 / h, r), (1.25 / h, r * 0.93), (1.6 / h, r * 0.93), (1.85 / h, r),
                (1 - 0.4 / h, r), (1 - 0.12 / h, r * 0.96), (1, r * 0.88),
            ], 24);
            B(ArtColors.ElcoStripe, "stripe").Box(new(cx + (r * 0.45), by0 + 0.7, z + (r * 0.5)), new(cx + (r * 0.7), foot.Y - 2.2, z + (r * 0.8)));
            foreach (var pad in pads)
            {
                var into = new Vec3(cx + Math.Clamp(pad.X - cx, -r * 0.6, r * 0.6), foot.Y - 0.3, z);
                B(ArtColors.Lead, "leads").Tube([pad with { Z = -Thickness - 0.9 }, pad with { Z = z }, into], 0.3);
            }
        }
        else if (RadialId().Match(id) is { Success: true } radial && pads.Count == 2)
        {
            var c = (pads[0] + pads[1]) / 2;
            var (w, d) = (bx1 - bx0, by1 - by0);
            switch (radial.Groups[1].Value)
            {
                case "cp":
                    {
                        // An aluminium can in its sleeve: the crimp near the foot, a rolled top edge, the bare top, and
                        // the minus stripe down the side of pad 2.
                        var r = Num(radial.Groups[3].Value) / 2;
                        var height = FootprintGenerators.ElectrolyticHeightMm(2 * r);
                        const double foot = 0.5;
                        var h = height - foot;
                        B(ArtColors.ElcoBody, "body").Lathe(c with { Z = foot }, c with { Z = height },
                        [
                            (0, r * 0.86), (0.25 / h, r), (1.0 / h, r), (1.25 / h, r * 0.93), (1.6 / h, r * 0.93), (1.85 / h, r),
                            (1 - 0.4 / h, r), (1 - 0.12 / h, r * 0.96), (1, r * 0.88),
                        ], 24);
                        B(ArtColors.ElcoStripe, "stripe").Sector(c, r * 0.97, r + 0.05, 2.3, height - 0.7, 0, 0.9);
                        B(ArtColors.MetalTab, "top").Cylinder(c with { Z = height - 0.05 }, c with { Z = height + 0.04 }, r * 0.82, 24);
                        foreach (var pad in pads) Lead(pad, 1);
                        break;
                    }
                case "c":
                    {
                        // A dipped disc standing on its leads, which run up into it.
                        var r = w / 2;
                        var t = Math.Max(d, 1.5);
                        var z = r + 2;
                        B(ArtColors.CeramicBody, "body").Lathe(c with { Y = c.Y - t / 2, Z = z }, c with { Y = c.Y + t / 2, Z = z },
                            [(0, r * 0.55), (0.12, r * 0.86), (0.3, r), (0.7, r), (0.88, r * 0.86), (1, r * 0.55)], 20);
                        foreach (var pad in pads) Lead(pad, z);
                        break;
                    }
                default:
                    B(ArtColors.FilmBody, "body").RoundedBox(new(bx0, by0, 0.6), new(bx1, by1, 0.6 + Math.Max(Math.Max(w * 0.8, d * 1.7), 6)), 0.5, 0.45);
                    foreach (var pad in pads) Lead(pad, 1);
                    break;
            }
        }
        else if (id.StartsWith("led-", StringComparison.Ordinal) && pads.Count == 2)
        {
            // The footprint reserves the flange; the dome stands half a millimetre inside it.
            var r = (bx1 - bx0) / 2 - 0.5;
            var c = new Vec3((bx0 + bx1) / 2, (by0 + by1) / 2, 0);
            var lens = B("#d7" + LedHex(value)[1..], "lens");
            lens.Cylinder(c with { Z = 1.5 }, c with { Z = 2.5 }, r + 0.5, 24);
            lens.Cylinder(c with { Z = 2.5 }, c with { Z = 2.5 + r * 1.6 }, r, 24);
            lens.Dome(c with { Z = 2.5 + r * 1.6 }, r, r, 24, 6);
            foreach (var pad in pads) Lead(pad, 2.2);
        }
        else if (id == "to92")
        {
            // A D-shaped body over the middle lead (the flat face toward +Y, like the footprint's drawing); the outer
            // leads are spread to the holes and come together under the body, as the real part's are bent.
            const double radius = 2.3;
            const double flat = 1.25;
            var centre = (X: pads[1].X, Y: pads[1].Y - 0.2);
            var open = Math.Asin((flat - (-0.2)) / radius);
            var outline = Enumerable.Range(0, 21).Select(i =>
            {
                var a = Math.PI - open + (Math.PI + 2 * open) * i / 20.0;
                return (X: centre.X + radius * Math.Cos(a), Y: centre.Y + radius * Math.Sin(a));
            }).ToList();
            const double under = 4.0;
            B(ArtColors.TransistorBody, "body").Prism(outline, under, under + 4.6, 0.3, bevelBottom: true);
            for (var i = 0; i < pads.Count; ++i)
            {
                var into = pads[1] + (pads[i] - pads[1]) * 0.5 + new Vec3(0, 0, under + 0.6);
                B(ArtColors.Lead, "leads").Tube([pads[i] with { Z = -Thickness - 0.9 }, pads[i] with { Z = 1.6 }, into with { Z = under - 0.9 }, into], 0.25);
            }
        }
        else if (id == "to220")
        {
            // Upright: the metal tab at the back (−Y) with its mounting hole's end above the plastic, flat leads below.
            var (x0, x1) = (pads[0].X - 2.5, pads[^1].X + 2.5);
            B(ArtColors.TransistorBody, "body").RoundedBox(new(x0, -1.0, 4), new(x1, 1.7, 13.2), 0.3, 0.5);
            B(ArtColors.MetalTab, "tab").RoundedBox(new(x0, -2.3, 4.2), new(x1, -1.0, 19.6), 0.2, 0.9);
            foreach (var pad in pads)
            {
                Strip(pad, 4.2, 0.4, 0.25);
                B(ArtColors.Lead, "leads").Box(new(pad.X - 0.65, pad.Y - 0.25, 2.2), new(pad.X + 0.65, pad.Y + 0.25, 4.2));
            }
        }
        else if (id == "to220-lying")
        {
            // On its metal back, the leads bent down into the holes in front of it.
            var (x0, x1) = (pads[0].X - 2.5, pads[^1].X + 2.5);
            B(ArtColors.TransistorBody, "body").RoundedBox(new(x0, -13, 1.5), new(x1, -3.8, 4.6), 0.3, 0.4);
            B(ArtColors.MetalTab, "tab").RoundedBox(new(x0, by0, 0.2), new(x1, -4, 1.5), 0.2);
            foreach (var pad in pads)
            {
                Strip(pad, 2.9, 0.4, 0.25);
                B(ArtColors.Lead, "leads").Box(new(pad.X - 0.4, -4, 2.4), new(pad.X + 0.4, pad.Y + 0.25, 2.9));
            }
        }
        else if (id == "to126")
        {
            B(ArtColors.TransistorBody, "body").RoundedBox(new(bx0, by0 + 0.1, 4), new(bx1, by1, 15), 0.3, 0.3);
            B(ArtColors.MetalTab, "tab").Box(new(bx0 + 1.2, by0, 4.6), new(bx1 - 1.2, by0 + 0.15, 10.5));
            foreach (var pad in pads) Strip(pad, 4.1, 0.4, 0.25);
        }
        else if (id.StartsWith("bridge-", StringComparison.Ordinal))
        {
            B(ArtColors.IcBody, "body").RoundedBox(new(bx0, by0, 3), new(bx1, by1, footprint.Height), 0.4, 0.4);
            foreach (var pad in pads) Lead(pad, 3.2, 0.45);
        }
        else if (id.StartsWith("dip-", StringComparison.Ordinal))
        {
            // The body stands on the shoulders of its legs: each leg comes out of the side, bends down and narrows.
            const double top = 4.2;
            var middle = (bx0 + bx1) / 2;
            B(ArtColors.IcBody, "body").RoundedBox(new(bx0, by0, 0.9), new(bx1, by1, top), 0.25, 0.3, bevelBottom: true);
            B("#141416", "notch").Cylinder(new(middle, by0 + 0.75, top - 0.05), new(middle, by0 + 0.75, top + 0.02), 0.55, 16);
            B(ArtColors.IcMarking, "pin 1").Cylinder(new(bx0 + 0.9, by0 + 1.9, top - 0.05), new(bx0 + 0.9, by0 + 1.9, top + 0.02), 0.32, 12);
            foreach (var pad in pads)
            {
                var inward = pad.X < middle ? 1 : -1;
                Strip(pad, 2.9, 0.13, 0.25);
                B(ArtColors.Lead, "leads").Box(new(pad.X - 0.13, pad.Y - 0.6, 1.3), new(pad.X + 0.13, pad.Y + 0.6, 2.9));
                B(ArtColors.Lead, "leads").Box(new(pad.X - 0.13 * inward, pad.Y - 0.6, 2.64), new((pad.X < middle ? bx0 : bx1) + 0.3 * inward, pad.Y + 0.6, 2.9));
            }
        }
        else if (id.StartsWith("trimpot", StringComparison.Ordinal))
        {
            // A multiturn trimmer: a tall box with a small brass screw at pin 1's end.
            var top = footprint.Height;
            B(ArtColors.PotBody, "body").RoundedBox(new(bx0, by0, 0.4), new(bx1, by1, top), 0.3, 0.3);
            var c = new Vec3(bx0 + 1.35, by0 + 1.4, top);
            B("#d6b14a", "screw").Cylinder(c with { Z = top - 0.1 }, c with { Z = top + 0.5 }, 1.1, 16);
            B("#5f5226", "slot").Box(c + new Vec3(-1, -0.2, 0.42), c + new Vec3(1, 0.2, 0.52));
            foreach (var pad in pads) Lead(pad, 0.6);
        }
        else if (HeaderId().Match(id) is { Success: true } header)
        {
            // Pin header: a low plastic strip with square pins through it; a socket is tall, with a hole per pin.
            var socket = header.Groups[1].Value == "socket";
            var height = socket ? 8.5 : 2.54;
            B(ArtColors.HeaderBody, "body").RoundedBox(new(bx0, by0, 0), new(bx1, by1, height), 0.2, 0.25);
            foreach (var pad in pads)
            {
                if (socket)
                {
                    B("#0c0c0d", "holes").Box(new(pad.X - 0.5, pad.Y - 0.5, height - 0.05), new(pad.X + 0.5, pad.Y + 0.5, height + 0.02));
                    Lead(pad, 0.5);
                }
                else
                {
                    B(ArtColors.HeaderPin, "pins").Box(new(pad.X - 0.32, pad.Y - 0.32, -Thickness - 0.9), new(pad.X + 0.32, pad.Y + 0.32, height + 6));
                }
            }
        }
        else if (id.StartsWith("terminal-", StringComparison.Ordinal))
        {
            B(ArtColors.TerminalBody, "body").RoundedBox(new(bx0, by0, 0), new(bx1, by1, 10), 0.4, 0.6);
            foreach (var pad in pads)
            {
                var screw = new Vec3(pad.X, pad.Y - 0.2 * p, 10);
                B("#b6b9bf", "screws").Cylinder(screw with { Z = 9.9 }, screw with { Z = 10.25 }, 0.55 * p, 16);
                B("#55585e", "slots").Box(screw + new Vec3(-0.5 * p, -0.2, 0.2), screw + new Vec3(0.5 * p, 0.2, 0.3));
                Lead(pad, 0.5, 0.45);
            }
        }
        else if (id.StartsWith("tactile-", StringComparison.Ordinal))
        {
            var c = new Vec3((bx0 + bx1) / 2, (by0 + by1) / 2, 0);
            B(ArtColors.ButtonBody, "body").RoundedBox(new(bx0, by0, 0.4), new(bx1, by1, 3.9), 0.4, 0.2);
            B(ArtColors.MetalTab, "plate").RoundedBox(new(bx0 + 0.2, by0 + 0.2, 3.85), new(bx1 - 0.2, by1 - 0.2, 4.05), 0.4);
            B(ArtColors.ButtonCap, "cap").Lathe(c with { Z = 4 }, c with { Z = 5.2 }, [(0, 1.75), (0.8, 1.75), (1, 1.55)], 20);
            foreach (var pad in pads)
            {
                // Each leg comes out of the side of the body and bends down into its hole.
                var into = pad with { X = pad.X + Math.Sign(c.X - pad.X) * (Math.Abs(c.X - pad.X) - (bx1 - bx0) / 2 + 0.4), Z = 1.2 };
                B(ArtColors.Lead, "leads").Tube([pad with { Z = -Thickness - 0.9 }, pad with { Z = 1.2 }, into], 0.3);
            }
        }
        else if (id.StartsWith("pot-16mm", StringComparison.Ordinal) && id.EndsWith("-standing", StringComparison.Ordinal))
        {
            // On its pins, the axis along the board: wafers at the back, the can, then bush and shaft out in front (−Y).
            var c = new Vec3((bx0 + bx1) / 2, 0, 9.4);
            var r = (bx1 - bx0) / 2;
            for (var i = 0; i < pads.Count / 3; ++i)
            {
                var y = pads[3 * i].Y;
                B("#6f4a2a", "wafer").RoundedBox(new(pads[0].X - 1.5, y - 0.8, 2.2), new(pads[2].X + 1.5, y + 0.8, c.Z), 0.4);
                foreach (var pad in pads.Skip(3 * i).Take(3)) Strip(pad, 2.6, 0.5, 0.2);
            }
            B(ArtColors.MetalTab, "can").Lathe(c with { Y = by1 }, c with { Y = by0 }, [(0, r * 0.93), (0.1, r), (0.95, r), (1, r * 0.95)], 32);
            B("#b9bdc4", "bush").Lathe(c with { Y = by0 + 0.1 }, c with { Y = by0 - 6.6 }, [(0, 4.4), (0.15, 4.4), (0.151, 3.5), (0.95, 3.5), (1, 3.2)], 24);
            B("#d9d5c6", "shaft").Lathe(c with { Y = by0 - 6.5 }, c with { Y = by0 - 15 }, [(0, 3), (0.95, 3), (1, 2.7)], 24);
        }
        else if (id.StartsWith("pot-16mm", StringComparison.Ordinal))
        {
            // The resistive wafer carries the pins; the can, the threaded bush and the shaft stand on it.
            var r = (bx1 - bx0) / 2;
            var c = new Vec3((bx0 + bx1) / 2, by0 + r, 0);
            var gangs = pads.Count / 3;
            for (var i = 0; i < gangs; ++i)
            {
                var z = 1.2 + 5.5 * (gangs - 1 - i);
                B("#6f4a2a", "wafer").RoundedBox(new(pads[0].X - 1.5, c.Y, z), new(pads[2].X + 1.5, pads[3 * i].Y + 1, z + 1.4), 0.5);
                foreach (var pad in pads.Skip(3 * i).Take(3)) Strip(pad, z + 0.7, 0.5, 0.2);
            }
            var foot = 2.4 + 5.5 * (gangs - 1);
            B(ArtColors.MetalTab, "can").Lathe(c with { Z = 0.6 }, c with { Z = foot + 5 }, [(0, r * 0.95), (0.05, r), (0.9, r), (1, r * 0.93)], 32);
            Shaft(c, foot + 5);
        }
        else if (id == "ldr-5")
        {
            var c = (pads[0] + pads[1]) / 2;
            var r = (bx1 - bx0) / 2;
            B("#e9dfc8", "body").Lathe(c with { Z = 2.5 }, c with { Z = 4.6 }, [(0, r * 0.95), (0.2, r), (0.85, r), (1, r * 0.95)], 24);
            for (var i = 0; i < 4; ++i)
            {
                var y = c.Y + (-0.48 + 0.32 * i) * p;
                var reach = Math.Sqrt(Math.Max(0, r * r * 0.8 - (y - c.Y) * (y - c.Y)));
                B("#c0392b", "track").Box(new(c.X - reach, y - 0.12, 4.55), new(c.X + reach, y + 0.12, 4.68));
            }
            foreach (var pad in pads) Lead(pad, 2.7, 0.25);
        }
        else if (id.StartsWith("switch-", StringComparison.Ordinal))
        {
            var c = new Vec3((bx0 + bx1) / 2, (by0 + by1) / 2, 0);
            var toggle = id == "switch-1pdt";
            var top = toggle ? 10.0 : 15;
            B("#2b5fa8", "body").RoundedBox(new(bx0, by0, 2), new(bx1, by1, top), 0.6, 0.5);
            foreach (var pad in pads) Strip(pad, 2.2, 0.9, 0.35);
            if (toggle)
            {
                // A threaded bush and a bat lever, thrown to one side.
                B(ArtColors.MetalTab, "bush").Cylinder(c with { Z = top - 0.1 }, c with { Z = top + 6 }, 3, 24);
                B("#e6e8ec", "lever").Lathe(c with { Z = top + 5 }, c + new Vec3(0, 3, top + 14), [(0, 1), (0.8, 1.5), (1, 1.1)], 16);
            }
            else
            {
                B(ArtColors.MetalTab, "bush").Lathe(c with { Z = 15 }, c with { Z = 25 }, [(0, 5.8), (0.12, 5.8), (0.121, 6), (0.95, 6), (1, 5.6)], 28);
                B("#e6e8ec", "button").Lathe(c with { Z = 24.9 }, c with { Z = 32 }, [(0, 4.2), (0.9, 4.2), (1, 3.7)], 28);
            }
        }
        else if (id == "rotary-12")
        {
            var r = (bx1 - bx0) / 2;
            var c = new Vec3((bx0 + bx1) / 2, (by0 + by1) / 2, 0);
            B("#1f1f22", "body").Lathe(c with { Z = 0.6 }, c with { Z = 11 }, [(0, r * 0.97), (0.05, r), (0.92, r), (1, r * 0.95)], 36);
            foreach (var pad in pads) Lead(pad, 0.8, 0.4);
            Shaft(c, 11);
        }
        else if (id.StartsWith("crystal-", StringComparison.Ordinal))
        {
            // A low metal can with round ends on a slightly wider foot.
            B(ArtColors.CrystalBody, "body").RoundedBox(new(bx0 + 0.25, by0 + 0.25, 0.8), new(bx1 - 0.25, by1 - 0.25, 4.3), (by1 - by0) / 2, 0.5);
            B(ArtColors.CrystalBody, "foot").RoundedBox(new(bx0, by0, 0.4), new(bx1, by1, 0.9), (by1 - by0) / 2);
            foreach (var pad in pads) Lead(pad, 0.6);
        }
        else if (footprint.Category == "Tube sockets")
        {
            var r = (bx1 - bx0) / 2;
            var c = new Vec3((bx0 + bx1) / 2, (by0 + by1) / 2, 0);
            B("#2a2a2a", "socket").Lathe(c, c with { Z = 6 }, [(0, r * 0.9), (0.06, r * 0.94), (0.9, r * 0.94), (1, r * 0.88)], 28);
            // The tube is as wide as the space the footprint keeps.
            var glass = r * 0.99;
            var top = 6 + footprint.Height;
            B("#d6dde4", "base").Cylinder(c with { Z = 6 }, c with { Z = 7 }, glass, 28);
            B("#555a60", "plate").RoundedBox(c + new Vec3(-glass * 0.45, -glass * 0.25, 10), c + new Vec3(glass * 0.45, glass * 0.25, top - glass - 4), glass * 0.2);
            B("#669ec4d8", "glass").Cylinder(c with { Z = 7 }, c with { Z = top - glass }, glass, 28).Dome(c with { Z = top - glass }, glass, glass, 28, 6);
            foreach (var pad in pads) Lead(pad, 0, 0.35);
        }
        else if (footprint.Category == "Transformers")
        {
            var w = bx1 - bx0;
            B("#4a4d52", "core").RoundedBox(new(bx0 + 0.5, by0 + 0.6, 0.5), new(bx1 - 0.5, by1 - 0.6, footprint.Height), 0.4, 0.4);
            B("#b5642c", "winding").RoundedBox(new(bx0 + w * 0.22, by0, footprint.Height * 0.15), new(bx1 - w * 0.22, by1, footprint.Height * 0.85), 1.2, 1.2, bevelBottom: true);
            foreach (var pad in pads) Lead(pad, 0.5, 0.4);
        }
        else if (id.StartsWith("wires-", StringComparison.Ordinal))
        {
            // An off-board part's wires are only noted here: they are drawn once every part stands.
            for (var i = 0; i < pads.Count; ++i)
            {
                var label = FootprintGenerators.WireName(footprint.Pads[i]);
                flying.Add(new($"{part.Component.Designator} wire {label}", part.Component.Designator, WireColours.OfLead(label, i), Place(pads[i])));
                Lead(pads[i], 0, 0.3);
            }
        }
        else
        {
            B(ArtColors.GenericBody, "body").RoundedBox(new(bx0, by0, 0.5), new(bx1, by1, Math.Max(footprint.Height, 1)), 0.3, 0.3);
            foreach (var pad in pads) Lead(pad, 0.5);
        }
        return builders.Values.Where(b => !b.IsEmpty).Select(b => b.Build());
    }

    private static double Num(string s) => double.Parse(s, CultureInfo.InvariantCulture);

    /// <summary>An LED's colour from its value (red unless it says otherwise).</summary>
    public static string LedHex(string value) => value.Trim().ToLowerInvariant() switch
    {
        var v when v.Contains("green", StringComparison.Ordinal) => "#3fcf4f",
        var v when v.Contains("blue", StringComparison.Ordinal) => "#3d7cf0",
        var v when v.Contains("yellow", StringComparison.Ordinal) => "#f2d43a",
        var v when v.Contains("orange", StringComparison.Ordinal) || v.Contains("amber", StringComparison.Ordinal) => "#f39a2b",
        var v when v.Contains("white", StringComparison.Ordinal) => "#f2f2ea",
        _ => "#e5352b",
    };

    /// <summary>A resistor band's real colour.</summary>
    public static string BandHex(BandColor band) => band switch
    {
        BandColor.Black => "#1b1b1b",
        BandColor.Brown => "#7a4a22",
        BandColor.Red => "#d22f2f",
        BandColor.Orange => "#f08a24",
        BandColor.Yellow => "#f1d32b",
        BandColor.Green => "#2f9e44",
        BandColor.Blue => "#2f62d2",
        BandColor.Violet => "#8b45c8",
        BandColor.Gray => "#8d8d8d",
        BandColor.White => "#f4f4f4",
        BandColor.Gold => "#c9a227",
        BandColor.Silver => "#c0c4c8",
        BandColor.Pink => "#f2a0c0",
        _ => "#d9c08c",
    };

    [GeneratedRegex(@"^axial-(r|d|dg)-\d+(?:-([\d.]+)x([\d.]+))?$")]
    private static partial Regex AxialId();

    [GeneratedRegex(@"^axial-(r|d|dg)-standing-\d+$")]
    private static partial Regex AxialStandingId();

    [GeneratedRegex(@"^(header|socket)-\d+x\d+$")]
    private static partial Regex HeaderId();

    [GeneratedRegex(@"^radial-(cp|c|film)-(\d+)-[dw]([\d.]+)(?:x[\d.]+)?$")]
    private static partial Regex RadialId();
}
