using CheeseBoard.Core.Documents;
using CheeseBoard.Core.Layouts;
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
        foreach (var mesh in scene.Meshes.Where(m => m.Name != "Holes")) Assert.True(SignedVolume(mesh) > 0, $"{mesh.Name}: {SignedVolume(mesh)}");
        Assert.InRange(scene.TriangleCount, 1000, 200_000);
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
        // Each body sits above its footprint on the board (rows go down in Y).
        foreach (var part in BoardAnalysis.PlacedParts(project, layout))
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
    public void Primitives_face_out_whatever_the_transform()
    {
        var mirrored = new MeshBuilder("x", new Rgba(1, 2, 3), v => new Vec3(v.X, -v.Y, v.Z));
        mirrored.Box(new(0, 0, 0), new(1, 2, 3)).Cylinder(new(5, 0, 0), new(5, 0, 4), 1).Dome(new(9, 0, 0), 1, 1).Prism([(0, 0), (1, 0), (0, 1)], 0, 1);
        var mesh = mirrored.Build();
        Assert.True(SignedVolume(mesh) > 0);
        Assert.Equal(6.0, SignedVolume(new MeshBuilder("b", default).Box(new(0, 0, 0), new(1, 2, 3)).Build()), 9);
    }
}
