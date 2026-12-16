using CheeseBoard.Core.Documents;
using CheeseBoard.Core.Geometry;
using CheeseBoard.Core.Layouts;
using CheeseBoard.Core.Library;
using CheeseBoard.Core.Persistence;
using CheeseBoard.Core.ThreeD;

namespace CheeseBoard.Core.Tests.ThreeD;

/// <summary>The board's 3D model: every part is there, at the right place, with outward-facing triangles.</summary>
public sealed class BoardModelTests
{
    public static TheoryData<string> Files() => ["starter.cheeseboard", "class-a-transistor.cheeseboard", "class-a-tube.cheeseboard", "vibrato.cheeseboard"];

    private static Project Load(string file)
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            var path = Path.Combine(dir.FullName, "samples", file);
            if (File.Exists(path)) return ProjectFile.Load(path);
        }
        throw new FileNotFoundException(file);
    }

    // Closed meshes with counter-clockwise (outward) triangles have a positive volume.
    private static double SignedVolume(Mesh3 mesh)
    {
        var v = 0.0;
        for (var i = 0; i < mesh.Corners.Length; i += 3)
        {
            v += Vec3.Dot(mesh.Corners[i], Vec3.Cross(mesh.Corners[i + 1], mesh.Corners[i + 2])) / 6;
        }
        return v;
    }

    [Theory]
    [MemberData(nameof(Files))]
    public void Every_part_has_a_body_and_every_mesh_faces_out(string file)
    {
        var project = Load(file);
        var layout = project.Layouts.Single();
        var scene = BoardModel.Build(project, layout);
        foreach (var c in project.Schematic.Components) Assert.Contains(scene.Meshes, m => m.Name.StartsWith(c.Designator + " ", StringComparison.Ordinal));
        foreach (var mesh in scene.Meshes.Where(m => m.Name != "Copper")) Assert.True(SignedVolume(mesh) > 0, $"{mesh.Name}: {SignedVolume(mesh)}");
        Assert.InRange(scene.TriangleCount, 1000, 300_000);
    }

    [Fact]
    public void The_board_is_the_size_of_the_grid_and_parts_stand_on_it()
    {
        var project = Load("class-a-transistor.cheeseboard");
        var layout = project.Layouts.Single();
        var scene = BoardModel.Build(project, layout);
        var board = scene.Meshes.Single(m => m.Name == "Board");
        var (min, max) = (board.Corners.Aggregate(Vec3.Min), board.Corners.Aggregate(Vec3.Max));
        Assert.Equal(layout.Board.Columns * 2.54, max.X - min.X, 3);
        Assert.Equal(layout.Board.Rows * 2.54, max.Y - min.Y, 3);
        Assert.Equal(-BoardModel.Thickness, min.Z, 6);
        Assert.Equal(0, max.Z, 6);
        // Each body sits above its footprint on the board (rows go down in Y); off-board wires run away on purpose.
        foreach (var part in BoardAnalysis.PlacedParts(project, layout).Where(p => !p.Footprint.Id.StartsWith("wires-", StringComparison.Ordinal)))
        {
            var body = scene.Meshes.First(m => m.Name == $"{part.Component.Designator} body" || m.Name.StartsWith(part.Component.Designator + " ", StringComparison.Ordinal) && !m.Name.EndsWith("leads", StringComparison.Ordinal));
            var centre = body.Corners.Aggregate(Vec3.Zero, (a, b) => a + b) / body.Corners.Length;
            var expected = part.Body.Center;
            Assert.InRange(centre.X, expected.X * 2.54 - 15, expected.X * 2.54 + 15);
            Assert.InRange(-centre.Y, expected.Y * 2.54 - 15, expected.Y * 2.54 + 15);
            Assert.True(centre.Z > 0, part.Component.Designator);
        }
    }

    [Fact]
    public void A_resistor_shows_its_colour_bands()
    {
        var project = Load("class-a-transistor.cheeseboard");
        var scene = BoardModel.Build(project, project.Layouts.Single());
        var r1 = project.Schematic.Components.Single(c => c.Designator == "R1");
        Assert.Equal("4k7", r1.Value);
        // 4k7: yellow, violet, red, gold.
        var bands = scene.Meshes.Where(m => m.Name.StartsWith("R1 band", StringComparison.Ordinal)).Select(m => m.Color.Hex).ToList();
        Assert.Equal(["#F1D32B", "#8B45C8", "#D22F2F", "#C9A227"], bands);
    }

    [Fact]
    public void A_battery_has_a_red_and_a_black_lead_running_side_by_side_off_the_board()
    {
        var project = Load("starter.cheeseboard");
        var layout = project.Layouts.Single();
        var scene = BoardModel.Build(project, layout);
        var plus = scene.Meshes.Single(m => m.Name == "V1 wire +");
        var minus = scene.Meshes.Single(m => m.Name == "V1 wire -");
        Assert.Equal("#D8423A", plus.Color.Hex);
        Assert.Equal("#222222", minus.Color.Hex);
        // Never along one line: the two leads' boxes do not meet.
        var (a, b) = (Box(plus), Box(minus));
        Assert.True(a.Max.X < b.Min.X || b.Max.X < a.Min.X || a.Max.Y < b.Min.Y || b.Max.Y < a.Min.Y, $"{a} {b}");
        // Each leaves the board.
        var board = Box(scene.Meshes.Single(m => m.Name == "Board"));
        foreach (var lead in new[] { a, b })
        {
            Assert.True(lead.Min.X < board.Min.X || lead.Max.X > board.Max.X || lead.Min.Y < board.Min.Y || lead.Max.Y > board.Max.Y);
        }
    }

    private static (Vec3 Min, Vec3 Max) Box(Mesh3 mesh) => (mesh.Corners.Aggregate(Vec3.Min), mesh.Corners.Aggregate(Vec3.Max));

    [Fact]
    public void Primitives_face_out_whatever_the_transform()
    {
        var mirrored = new MeshBuilder("x", new Rgba(1, 2, 3), v => new Vec3(v.X, -v.Y, v.Z));
        mirrored.Box(new(0, 0, 0), new(1, 2, 3)).Cylinder(new(5, 0, 0), new(5, 0, 4), 1).Dome(new(9, 0, 0), 1, 1).Prism([(0, 0), (1, 0), (0, 1)], 0, 1);
        var mesh = mirrored.Build();
        Assert.True(SignedVolume(mesh) > 0);
        Assert.Equal(6.0, SignedVolume(new MeshBuilder("b", default).Box(new(0, 0, 0), new(1, 2, 3)).Build()), 9);
    }

    [Fact]
    public void The_nearer_surface_wins_whatever_order_the_meshes_come_in()
    {
        // A long thin red bar standing over a big blue slab, seen from above: the bar's centroid is farther from the
        // eye than the slab's would be at its foot, which is where sorting by depth went wrong.
        var slab = new MeshBuilder("slab", new Rgba(0, 0, 255)).Box(new(-10, -10, -1), new(10, 10, 0)).Build();
        var bar = new MeshBuilder("bar", new Rgba(255, 0, 0)).Box(new(-1, -1, -1), new(1, 1, 8)).Build();
        var camera = new Camera(new Vec3(0, 0, 50), new Vec3(1, 0, 0), new Vec3(0, 1, 0), new Vec3(0, 0, 1), 40);
        foreach (var scene in new[] { new Scene3([slab, bar]), new Scene3([bar, slab]) })
        {
            var pixels = new int[41 * 41];
            new Rasterizer(scene).Render(camera, 41, 41, 2, new Rgba(0, 0, 0), pixels);
            var centre = pixels[20 * 41 + 20];
            var edge = pixels[20 * 41 + 25];
            // Red over blue at the centre, blue beside the bar (the highlight adds a little of every channel).
            Assert.True(((centre >> 16) & 0xff) > 4 * (centre & 0xff), $"centre {centre:X8}");
            Assert.True((edge & 0xff) > 4 * ((edge >> 16) & 0xff), $"edge {edge:X8}");
        }
    }

    [Fact]
    public void The_holes_go_through_the_board_and_its_corners_are_round()
    {
        var project = Load("starter.cheeseboard");
        var layout = project.Layouts.Single();
        var board = BoardModel.Build(project, layout).Meshes.Single(m => m.Name == "Board");
        var holes = layout.Board.Columns * layout.Board.Rows;
        var slab = layout.Board.Columns * 2.54 * layout.Board.Rows * 2.54 * BoardModel.Thickness;
        // A closed mesh's volume: the slab less a 1 mm hole per grid point (drawn with 12 sides) and the corners.
        var volume = SignedVolume(board);
        Assert.InRange(slab - volume, holes * 0.74 * BoardModel.Thickness, holes * 0.8 * BoardModel.Thickness + 3);
        // No triangle lies over a hole's middle: one sees through it.
        Assert.DoesNotContain(Enumerable.Range(0, board.TriangleCount), t =>
        {
            var (a, b, c) = (board.Corners[3 * t], board.Corners[3 * t + 1], board.Corners[3 * t + 2]);
            var centre = (a + b + c) / 3;
            return Math.Abs(board.Normal(t).Z) > 0.5 && Math.Abs(centre.X - 2.54) < 0.2 && Math.Abs(centre.Y + 2.54) < 0.2;
        });
    }

    [Fact]
    public void A_transistors_leads_run_into_its_body()
    {
        var project = Load("class-a-transistor.cheeseboard");
        var scene = BoardModel.Build(project, project.Layouts.Single());
        var body = Box(scene.Meshes.Single(m => m.Name == "Q1 body"));
        var leads = Box(scene.Meshes.Single(m => m.Name == "Q1 leads"));
        Assert.True(leads.Max.Z > body.Min.Z + 0.3, $"{leads.Max.Z} {body.Min.Z}");
        Assert.True(leads.Min.X >= body.Min.X - 1 && leads.Max.X <= body.Max.X + 1);
        Assert.True(leads.Min.Z < -BoardModel.Thickness);
    }

    /// <summary>Two parts whose footprints do not overlap must not touch in 3D either, so no body may leave its footprint.</summary>
    [Fact]
    public void No_body_is_bigger_than_its_footprint()
    {
        foreach (var footprint in Footprints.Presets.Concat(((string[])["dip-28-w6", "crystal-hc49", "sil-5", "header-2x5", "socket-1x8"]).Select(id => Footprints.Find(id)!)))
        {
            if (footprint.Id.StartsWith("wires-", StringComparison.Ordinal)) continue;
            var pins = footprint.Pads.Select(p => p.Name).Distinct().Select(n => new BuiltInParts.BoxPin(n, n, BuiltInParts.Side.Left));
            var part = BuiltInParts.IcBox("test:" + footprint.Id, "x", "X", "v", [.. pins]);
            var component = new SchematicComponent(ComponentId.New(), part.Id, "X1", "10k", Transform.Identity);
            var project = Project.Empty.WithPart(part);
            project = project with { Schematic = project.Schematic with { Components = [component] } };
            var at = new BoardPlacement(new(20, 20));
            var layout = Layout.Create("Board", new(40, 40)).WithPart(new(component.Id, footprint.Id, at));
            var (min, max) = new Scene3([.. BoardModel.Build(project.WithLayout(layout), layout).Meshes.Where(m => m.Name.StartsWith("X1", StringComparison.Ordinal))]).Bounds;
            var space = at.Apply(footprint.Overhang is { } shaft ? footprint.Bounds.Union(shaft) : footprint.Bounds);
            const double slack = 0.35;
            Assert.True(min.X >= space.Min.X * 2.54 - slack && max.X <= space.Max.X * 2.54 + slack && -max.Y >= space.Min.Y * 2.54 - slack && -min.Y <= space.Max.Y * 2.54 + slack,
                $"{footprint.Id}: x {min.X:0.0} to {max.X:0.0} in {space.Min.X * 2.54:0.0} to {space.Max.X * 2.54:0.0}, y {-max.Y:0.0} to {-min.Y:0.0} in {space.Min.Y * 2.54:0.0} to {space.Max.Y * 2.54:0.0}");
        }
    }

    [Fact]
    public void An_LED_has_its_own_colour()
    {
        var project = Load("starter.cheeseboard");
        var led = project.Schematic.Components.Single(c => c.Designator == "D1");
        var lens = BoardModel.Build(project, project.Layouts[0]).Meshes.First(m => m.Name.StartsWith("D1 lens", StringComparison.Ordinal)).Color;
        Assert.Equal(Rgba.Parse(BoardModel.LedHex(led.Value)), lens with { A = 255 });
        Assert.InRange(lens.A, 1, 254);
    }
}
