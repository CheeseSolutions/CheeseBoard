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
/// with its holes on both faces, a copper pad under each and solder on the used ones, bare wire underneath, jumpers lying on top, and every part from
/// its footprint: axial, radial, LED, TO-92, TO-220, DIP, trimmer, tube with socket, transformer and wire pads; anything
/// else a box of the footprint's size and height.
/// </summary>
public static partial class BoardModel
{
    /// <summary>The board's thickness.</summary>
    public const double Thickness = 1.6;

    private static readonly Rgba BoardColour = Rgba.Parse("#c9a466");
    private static readonly Rgba HoleColour = Rgba.Parse("#6e5130");
    private static readonly Rgba CopperColour = Rgba.Parse("#c98a4f");
    private static readonly Rgba SolderColour = Rgba.Parse("#c4c8ce");
    private static readonly Rgba LeadColour = Rgba.Parse(ArtColors.Lead);
    private static readonly string[] JumperColours = ["#d8423a", "#2f6fd6", "#2e9e4f", "#e0a12a", "#8a49c9", "#222222"];

    public static Scene3 Build(Project project, Layout layout)
    {
        var board = layout.Board;
        var p = board.Pitch / 1e6;
        var analysis = BoardAnalysis.Analyze(project, layout);
        var meshes = new List<Mesh3>();
        Vec3 Hole(GridPoint h, double z = 0) => new(h.X * p, -h.Y * p, z);

        var substrate = new MeshBuilder("Board", BoardColour);
        substrate.Box(new(-0.5 * p, 0.5 * p, -Thickness), new((board.Columns - 0.5) * p, -(board.Rows - 0.5) * p, 0));
        meshes.Add(substrate.Build());

        // Every hole shows on both faces; underneath, each sits in a copper pad (a single-sided perfboard), and a used one
        // is filled with solder around its lead. The marks lie a hair off the faces so the depth test keeps them on top.
        var marks = new MeshBuilder("Holes", HoleColour);
        var copper = new MeshBuilder("Copper", CopperColour);
        var solder = new MeshBuilder("Solder", SolderColour);
        var (top, bottom) = (new Vec3(0, 0, 1), new Vec3(0, 0, -1));
        for (var y = 0; y < board.Rows; ++y)
        {
            for (var x = 0; x < board.Columns; ++x)
            {
                var hole = new GridPoint(x, y);
                marks.Disc(Hole(hole, 0.03), 0.5, top, 10);
                copper.Disc(Hole(hole, -Thickness - 0.03), 0.95, bottom, 12);
                if (analysis.IsUsed(hole))
                {
                    solder.Lathe(Hole(hole, -Thickness - 0.02), Hole(hole, -Thickness - 0.75), SolderFillet, 12);
                }
                else
                {
                    marks.Disc(Hole(hole, -Thickness - 0.06), 0.5, bottom, 10);
                }
            }
        }

        // Bare wire under the board; jumpers lie on top, their bare ends bent down through the holes.
        var wire = new MeshBuilder("Wire", SolderColour);
        var jumpers = 0;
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
                case Jumper j:
                    var insulation = new MeshBuilder($"Jumper {++jumpers}", Rgba.Parse(JumperColours[(jumpers - 1) % JumperColours.Length]));
                    var bare = new MeshBuilder($"Jumper {jumpers} ends", LeadColour);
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
        meshes.AddRange(new[] { marks, copper, solder, wire }.Where(b => !b.IsEmpty).Select(b => b.Build()));

        var flying = new List<FlyingLead>();
        var parts = analysis.Placed.Select(part => (part.Component.Designator, Meshes: Part(part, p, board, flying).ToList())).ToList();
        foreach (var (_, partMeshes) in parts) meshes.AddRange(partMeshes);
        var obstacles = parts.SelectMany(x => x.Meshes.Select(m => (x.Designator, Bounds: new Scene3([m]).Bounds))).ToList();
        foreach (var group in flying.GroupBy(l => l.Designator)) meshes.AddRange(Flying([.. group], obstacles));
        return new([.. meshes]);
    }

    // An off-board wire: from its hole, Distance to the board's edge along Direction.
    private sealed record FlyingLead(string Name, string Designator, string Colour, Vec3 Pad, Vec3 Direction, double Distance);

    // A part's leads at one height that clears every other part along their way.
    private static IEnumerable<Mesh3> Flying(List<FlyingLead> leads, List<(string Designator, (Vec3 Min, Vec3 Max) Bounds)> obstacles)
    {
        var clear = 0.0;
        foreach (var lead in leads)
        {
            var far = lead.Pad + lead.Direction * lead.Distance;
            var (cx0, cx1) = (Math.Min(lead.Pad.X, far.X) - 1.5, Math.Max(lead.Pad.X, far.X) + 1.5);
            var (cy0, cy1) = (Math.Min(lead.Pad.Y, far.Y) - 1.5, Math.Max(lead.Pad.Y, far.Y) + 1.5);
            clear = obstacles
                .Where(o => o.Designator != lead.Designator && o.Bounds.Max.X > cx0 && o.Bounds.Min.X < cx1 && o.Bounds.Max.Y > cy0 && o.Bounds.Min.Y < cy1)
                .Select(o => o.Bounds.Max.Z)
                .Append(clear)
                .Max();
        }
        var height = Math.Max(2.5, clear + 1.5);
        return leads.SelectMany(lead => Flying(lead, height));
    }

    // Up from the hole, level to just past the board's edge, down to the board's level and on outward like a cable,
    // ending in a stripped tip: the wire plainly goes somewhere else.
    private static IEnumerable<Mesh3> Flying(FlyingLead lead, double height)
    {
        const double radius = 0.6;
        var (pad, along) = (lead.Pad, lead.Direction);
        var level = -Thickness / 2;
        var up = pad with { Z = height };
        var over = up + along * (lead.Distance + 2);
        var outside = over + along * (height - level) + new Vec3(0, 0, level - height);
        var end = outside + along * 12;
        var wire = new MeshBuilder(lead.Name, Rgba.Parse(lead.Colour));
        wire.Cylinder(pad with { Z = 0 }, up, radius, 12).Sphere(up, radius, 12).Cylinder(up, over, radius, 12)
            .Sphere(over, radius, 12).Cylinder(over, outside, radius, 12).Sphere(outside, radius, 12).Cylinder(outside, end, radius, 12);
        var tip = new MeshBuilder($"{lead.Name} tip", CopperColour);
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
    private static IEnumerable<Mesh3> Part(PlacedPart part, double p, BoardSpec board, List<FlyingLead> flying)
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
                b = new MeshBuilder($"{part.Component.Designator}{(what.Length > 0 ? " " + what : "")}", Rgba.Parse(colour), Place);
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

        if (AxialId().Match(id) is { Success: true } axial && pads.Count == 2)
        {
            var kind = axial.Groups[1].Value;
            var (length, diameter) = axial.Groups[2].Success
                ? (Num(axial.Groups[2].Value), Num(axial.Groups[3].Value))
                : (6.3, 2.5);
            var span = pads[1].X - pads[0].X;
            length = Math.Min(length, Math.Max(span - 1.5, 1.5));
            var r = diameter / 2;
            var z = r + 0.4;
            var c = (pads[0] + pads[1]) / 2;
            var (left, right) = (c with { X = c.X - length / 2, Z = z }, c with { X = c.X + length / 2, Z = z });
            var colour = kind switch { "r" => ArtColors.ResistorBody, "dg" => ArtColors.GlassDiodeBody, _ => ArtColors.DiodeBody };
            var profile = kind == "r" ? ResistorProfile : DiodeProfile;
            B(colour, "body").Lathe(left, right, [.. profile.Select(q => (q.Item1, q.Item2 * r))], 18);
            // A band: a short ring just proud of the body where it sits.
            void Band(string hex, string what, double from, double to)
            {
                var ring = profile.Where(q => q.Item1 > from && q.Item1 < to).Select(q => q.Item1).Prepend(from).Append(to)
                    .Select(at => ((at - from) / (to - from), RadiusAt(profile, at) * r + 0.04)).ToList();
                B(hex, what).Lathe(left with { X = left.X + length * from }, left with { X = left.X + length * to }, ring, 18);
            }
            if (kind == "r" && ValueText.Parse(value, Unit.Ohm) is { } ohms)
            {
                // The first band on the left cap, the tolerance band on the right one, the rest spread over the waist.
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
            foreach (var pad in pads)
            {
                Lead(pad, z);
                var end = pad.X < c.X ? left : right;
                B(ArtColors.Lead, "leads").Sphere(pad with { Z = z }, 0.3, 8).Cylinder(pad with { Z = z }, end, 0.3, 8);
            }
        }
        else if (RadialId().Match(id) is { Success: true } radial && pads.Count == 2)
        {
            var c = (pads[0] + pads[1]) / 2;
            var (w, d) = (bx1 - bx0, by1 - by0);
            foreach (var pad in pads) Lead(pad, 1);
            switch (radial.Groups[1].Value)
            {
                case "cp":
                    {
                        var r = Num(radial.Groups[3].Value) / 2;
                        var height = Math.Max(7, 2 * r * 1.6 + 3);
                        B(ArtColors.ElcoBody, "body").Cylinder(c with { Z = 0.6 }, c with { Z = height }, r, 18);
                        // The minus stripe and the vented top.
                        B(ArtColors.ElcoStripe, "stripe").Box(c + new Vec3(r * 0.55, -r * 0.35, 0.8), c + new Vec3(r * 1.02, r * 0.35, height - 0.4));
                        B(ArtColors.MetalTab, "top").Cylinder(c with { Z = height }, c with { Z = height + 0.05 }, r * 0.85, 18);
                        break;
                    }
                case "c":
                    {
                        var r = w / 2;
                        var t = Math.Max(d, 1.5);
                        B(ArtColors.CeramicBody, "body").Cylinder(c with { Y = c.Y - t / 2, Z = r + 2 }, c with { Y = c.Y + t / 2, Z = r + 2 }, r, 16);
                        foreach (var pad in pads) Lead(pad, r + 1);
                        break;
                    }
                default:
                    B(ArtColors.FilmBody, "body").Box(new(bx0, by0, 0.6), new(bx1, by1, 0.6 + Math.Max(w * 0.8, 6)));
                    break;
            }
        }
        else if (id.StartsWith("led-", StringComparison.Ordinal) && pads.Count == 2)
        {
            var r = (bx1 - bx0) / 2;
            var c = new Vec3((bx0 + bx1) / 2, (by0 + by1) / 2, 0);
            var colour = Rgba.Parse(LedHex(value));
            var lens = B((colour with { A = 215 }).Hex, "lens");
            lens.Cylinder(c with { Z = 1.5 }, c with { Z = 2.5 }, r + 0.5, 18);
            lens.Cylinder(c with { Z = 2.5 }, c with { Z = 2.5 + r * 1.6 }, r, 18);
            lens.Dome(c with { Z = 2.5 + r * 1.6 }, r, r, 18);
            foreach (var pad in pads) Lead(pad, 1.5);
        }
        else if (id == "to92")
        {
            // The flat face toward +Y, the round back toward −Y, like the footprint's drawing.
            var outline = Enumerable.Range(0, 17).Select(i =>
            {
                var a = Math.PI * (1.12 + 0.76 * i / 16.0);
                return (X: (1 + 0.95 * Math.Cos(a)) * p, Y: (0.3 + 0.95 * Math.Sin(a)) * p);
            }).ToList();
            B(ArtColors.TransistorBody, "body").Prism(outline, 3, 8);
            foreach (var pad in pads) Lead(pad, 3, 0.25);
        }
        else if (id == "to220")
        {
            B(ArtColors.TransistorBody, "body").Box(new(-1 * p, -0.45 * p, 4), new(3 * p, 0.35 * p, 13));
            B(ArtColors.MetalTab, "tab").Box(new(-1 * p, -0.65 * p, 4), new(3 * p, -0.45 * p, 19.5));
            foreach (var pad in pads) Lead(pad, 4, 0.4);
        }
        else if (id.StartsWith("dip-", StringComparison.Ordinal))
        {
            B(ArtColors.IcBody, "body").Box(new(bx0, by0, 0.6), new(bx1, by1, 3.9));
            foreach (var pad in pads) Lead(pad, 1.2, 0.25);
        }
        else if (id.StartsWith("trimpot", StringComparison.Ordinal))
        {
            B(ArtColors.PotBody, "body").Box(new(bx0, by0, 0.5), new(bx1, by1, 5));
            var c = new Vec3((bx0 + bx1) / 2, (by0 + by1) / 2, 5);
            B(ArtColors.PotKnob, "knob").Cylinder(c, c with { Z = 6 }, Math.Min(bx1 - bx0, by1 - by0) * 0.35, 14);
            foreach (var pad in pads) Lead(pad, 0.5);
        }
        else if (footprint.Category == "Tube sockets")
        {
            var r = (bx1 - bx0) / 2;
            var c = new Vec3((bx0 + bx1) / 2, (by0 + by1) / 2, 0);
            B("#2a2a2a", "socket").Cylinder(c, c with { Z = 6 }, r, 20);
            var glass = r * 0.85;
            var top = 6 + footprint.Height;
            B("#d6dde4", "base").Cylinder(c with { Z = 6 }, c with { Z = 7 }, glass, 20);
            B("#555a60", "plate").Box(c + new Vec3(-glass * 0.45, -glass * 0.25, 10), c + new Vec3(glass * 0.45, glass * 0.25, top - glass - 4));
            B("#669ec4d8", "glass").Cylinder(c with { Z = 7 }, c with { Z = top - glass }, glass, 20).Dome(c with { Z = top - glass }, glass, glass, 20);
            foreach (var pad in pads) Lead(pad, 0, 0.35);
        }
        else if (footprint.Category == "Transformers")
        {
            var (w, d) = (bx1 - bx0, by1 - by0);
            B("#4a4d52", "core").Box(new(bx0, by0, 0.5), new(bx1, by1, footprint.Height));
            B("#b5642c", "winding").Box(new(bx0 + w * 0.22, by0 - 0.6, footprint.Height * 0.15), new(bx1 - w * 0.22, by1 + 0.6, footprint.Height * 0.85));
            _ = d;
            foreach (var pad in pads) Lead(pad, 0.5, 0.4);
        }
        else if (id.StartsWith("wires-", StringComparison.Ordinal))
        {
            // Off-board parts: a lead per pad, off over the nearest edge that lies across the row of pads, so the
            // leads run side by side and never along one line. Only noted here: they are drawn once every part stands,
            // high enough to clear what they pass over.
            var world = pads.Select(Place).ToList();
            var centre = world.Aggregate(Vec3.Zero, (a, b) => a + b) / world.Count;
            var row = world.Count > 1 ? (world[^1] - world[0]).Normalized : Vec3.Zero;
            var (x0, x1, y0, y1) = (-0.5 * p, (board.Columns - 0.5) * p, -(board.Rows - 0.5) * p, 0.5 * p);
            var direction = new[]
            {
                (new Vec3(-1, 0, 0), centre.X - x0), (new Vec3(1, 0, 0), x1 - centre.X),
                (new Vec3(0, 1, 0), y1 - centre.Y), (new Vec3(0, -1, 0), centre.Y - y0),
            }.Where(e => Math.Abs(Vec3.Dot(e.Item1, row)) < 0.5).MinBy(e => e.Item2).Item1;
            var labels = id.IndexOf(':', StringComparison.Ordinal) is var colon and >= 0 ? id[(colon + 1)..].Split(',') : [];
            for (var i = 0; i < pads.Count; ++i)
            {
                var pad = world[i];
                var toEdge = direction.X switch
                {
                    < 0 => pad.X - x0,
                    > 0 => x1 - pad.X,
                    _ => direction.Y > 0 ? y1 - pad.Y : pad.Y - y0,
                };
                var label = i < labels.Length ? labels[i] : footprint.Pads[i].Name;
                flying.Add(new($"{part.Component.Designator} wire {label}", part.Component.Designator, WireHex(label, i), pad, direction, toEdge));
                Lead(pads[i], 0, 0.3);
            }
        }
        else
        {
            B(ArtColors.GenericBody, "body").Box(new(bx0, by0, 0.5), new(bx1, by1, Math.Max(footprint.Height, 1)));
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

    // A lead's colour from its name: plus or tip red, minus or sleeve black, others in turn.
    private static string WireHex(string label, int index) => label switch
    {
        "+" or "T" => "#d8423a",
        "-" or "S" => "#222222",
        _ => JumperColours[(index + 1) % JumperColours.Length],
    };

    [GeneratedRegex(@"^axial-(r|d|dg)-\d+(?:-([\d.]+)x([\d.]+))?$")]
    private static partial Regex AxialId();

    [GeneratedRegex(@"^radial-(cp|c|film)-(\d+)-[dw]([\d.]+)$")]
    private static partial Regex RadialId();
}
