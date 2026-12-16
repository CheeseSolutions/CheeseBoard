using CheeseBoard.Core.Checks;
using CheeseBoard.Core.Documents;
using CheeseBoard.Core.Editing;
using CheeseBoard.Core.Geometry;
using CheeseBoard.Core.Layouts;
using CheeseBoard.Core.Persistence;
using CheeseBoard.Core.ThreeD;

namespace CheeseBoard.Core.Tests.Layouts;

/// <summary>Holes for screws: in the corners, kept clear by everything automatic, and really there in the 3D model.</summary>
public sealed class MountingHoleTests
{
    private static Project On(LayoutKind kind, BoardSpec board, string sample = "class-a-transistor")
    {
        var project = AutorouterTests.Sample(sample) with { Layouts = [] };
        return project.WithLayout(Layout.Create("Board", board, kind));
    }

    private static Project Do(Project project, Func<ElementId, Edit> edit) => edit(project.Layouts[0].Id).Apply(project);

    private static IEnumerable<GridPoint> Screws(Project project) => project.Layouts[0].Wires.OfType<MountingHole>().Select(h => h.At);

    private static Diagnostic[] Clashes(Project project) => [.. BoardAnalysis.Analyze(project, project.Layouts[0]).Problems.Where(p => p.Code is "DRC017" or "DRC018")];

    [Theory]
    [InlineData(ScrewSize.M25)]
    [InlineData(ScrewSize.M3)]
    [InlineData(ScrewSize.M4)]
    public void Corner_holes_stay_in_the_corners(ScrewSize size)
    {
        var project = Do(On(LayoutKind.Perfboard, new(30, 20)), id => LayoutEdits.AddCornerHoles(id, size));
        Assert.Equal(MountingHole.Corners(new(30, 20), size), Screws(project));
        Assert.Empty(Clashes(project));

        project = Do(project, id => LayoutEdits.SetBoard(id, new(40, 25)));
        Assert.Equal(MountingHole.Corners(new(40, 25), size), Screws(project));
        // Another size replaces them.
        project = Do(project, id => LayoutEdits.AddCornerHoles(id, ScrewSize.M3));
        Assert.Equal(4, Screws(project).Count());
        project = Do(project, LayoutEdits.RemoveMountingHoles);
        Assert.Empty(Screws(project));
    }

    [Theory]
    [InlineData(ScrewSize.M3)]
    [InlineData(ScrewSize.M4)]
    public void The_board_grows_only_where_a_corner_is_taken(ScrewSize size)
    {
        var project = AutorouterTests.QuickPlaced(AutorouterTests.Sample("class-a-transistor") with { Layouts = [] }, new(30, 20)).Project;
        var cropped = Do(project, id => LayoutEdits.Crop(id));
        var parts = BoardAnalysis.PlacedParts(cropped, cropped.Layouts[0]).Count();
        var holed = Do(cropped, id => LayoutEdits.AddCornerHoles(id, size));
        Assert.Empty(Clashes(holed));
        Assert.Equal(parts, BoardAnalysis.PlacedParts(holed, holed.Layouts[0]).Count());
        // Cropping again comes to the same board: the corners are not in its way.
        var again = Do(Do(holed, id => LayoutEdits.SetBoard(id, new(60, 50))), id => LayoutEdits.Crop(id));
        Assert.Equal(holed.Layouts[0].Board, again.Layouts[0].Board);
        Assert.Empty(Clashes(again));
    }

    [Theory]
    [InlineData(LayoutKind.Perfboard)]
    [InlineData(LayoutKind.Stripboard)]
    [InlineData(LayoutKind.Pcb)]
    public void Auto_layout_keeps_clear_of_screws(LayoutKind kind)
    {
        var project = Do(On(kind, new(26, 18)), id => LayoutEdits.AddCornerHoles(id, ScrewSize.M3));
        // One more right in the middle, where the parts would go.
        project = Do(project, id => LayoutEdits.AddWire(id, new MountingHole(ElementId.New(), new(13, 9))));
        var layout = project.Layouts[0].Id;
        var result = AutoLayout.Run(project, layout, new AutoLayoutOptions { MaxRounds = 6, Workers = 1, TimeLimit = TimeSpan.FromMinutes(1) }, cancellationToken: TestContext.Current.CancellationToken);
        var done = project.WithLayout(result.Layout);
        Assert.Equal(5, Screws(done).Count());
        Assert.Equal(0, result.Score.UnroutedNets);
        Assert.Empty(Clashes(done));
        Assert.True(BoardAnalysis.Analyze(done, done.Layouts[0]).IsDone);
    }

    [Fact]
    public void Auto_layout_moves_parts_out_of_the_way_of_a_new_screw()
    {
        var (project, layout) = AutorouterTests.QuickPlaced(AutorouterTests.Sample("starter") with { Layouts = [] }, new(24, 16));
        var part = BoardAnalysis.PlacedParts(project, project.Layouts[0]).First();
        project = Do(project, id => LayoutEdits.AddWire(id, new MountingHole(ElementId.New(), part.Body.Center.Round())));
        Assert.NotEmpty(Clashes(project));
        var result = AutoLayout.Run(project, layout, new AutoLayoutOptions { MaxRounds = 2, Workers = 1 }, cancellationToken: TestContext.Current.CancellationToken);
        Assert.Empty(Clashes(project.WithLayout(result.Layout)));
    }

    [Fact]
    public void A_screw_parts_a_strip_and_warns_of_what_metal_would_join()
    {
        var project = On(LayoutKind.Stripboard, new(10, 6));
        project = Do(project, id => LayoutEdits.AddWire(id, new MountingHole(ElementId.New(), new(5, 3))));
        var strips = BoardConductors.Of(project.Layouts[0]);
        Assert.Equal(5, strips.At(new(0, 3)).Count);
        Assert.Equal(4, strips.At(new(9, 3)).Count);
        Assert.Equal(10, strips.At(new(0, 2)).Count);
    }

    [Fact]
    public void Wires_and_leads_in_the_way_are_reported()
    {
        var project = On(LayoutKind.Perfboard, new(20, 12));
        project = Do(project, id => LayoutEdits.AddWire(id, new MountingHole(ElementId.New(), new(10, 6))));
        Assert.Empty(Clashes(project));
        Assert.Equal(Severity.Warning, Assert.Single(Clashes(Do(project, id => LayoutEdits.AddWire(id, new Jumper(ElementId.New(), new(5, 6), new(15, 6)))))).Severity);
        Assert.Equal(Severity.Error, Assert.Single(Clashes(Do(project, id => LayoutEdits.AddWire(id, new Trace(ElementId.New(), [new(5, 6), new(15, 6)]))))).Severity);
        Assert.Empty(Clashes(Do(project, id => LayoutEdits.AddWire(id, new Trace(ElementId.New(), [new(5, 8), new(15, 8)])))));
        Assert.Equal(Severity.Error, Assert.Single(Clashes(Do(project, id => LayoutEdits.AddWire(id, new MountingHole(ElementId.New(), new(0, 0)))))).Severity);
    }

    [Fact]
    public void Saved_and_loaded_the_holes_are_the_same()
    {
        var project = Do(On(LayoutKind.Perfboard, new(20, 12)), id => LayoutEdits.AddCornerHoles(id, ScrewSize.M4));
        var path = Path.Combine(Directory.CreateTempSubdirectory("cheeseboard-tests-").FullName, "holes.cheeseboard");
        ProjectFile.Save(project, path, "test");
        Assert.Equal(project.Layouts[0].Wires, ProjectFile.Load(path).Layouts[0].Wires);
    }

    [Theory]
    [InlineData(LayoutKind.Perfboard, ScrewSize.M25)]
    [InlineData(LayoutKind.Perfboard, ScrewSize.M3)]
    [InlineData(LayoutKind.Perfboard, ScrewSize.M4)]
    [InlineData(LayoutKind.Stripboard, ScrewSize.M3)]
    [InlineData(LayoutKind.Pcb, ScrewSize.M3)]
    [InlineData(LayoutKind.Pcb, ScrewSize.M4)]
    public void The_board_in_3D_is_closed_and_has_the_holes(LayoutKind kind, ScrewSize size)
    {
        var before = On(kind, new(16, 12));
        var after = Do(before, id => LayoutEdits.AddCornerHoles(id, size));
        var (plain, holed) = (Board(before), Board(after));

        // Every edge is met by as many triangles one way as the other: nothing is open.
        var edges = new Dictionary<(Vec3, Vec3), int>();
        static Vec3 Key(Vec3 v) => new(Math.Round(v.X, 5) + 0.0, Math.Round(v.Y, 5) + 0.0, Math.Round(v.Z, 5) + 0.0);
        for (var t = 0; t < holed.TriangleCount; ++t)
        {
            for (var k = 0; k < 3; ++k)
            {
                var (a, b) = (Key(holed.Corners[(3 * t) + k]), Key(holed.Corners[(3 * t) + ((k + 1) % 3)]));
                if (a == b) continue;
                edges[(a, b)] = edges.GetValueOrDefault((a, b)) + 1;
                edges[(b, a)] = edges.GetValueOrDefault((b, a)) - 1;
            }
        }
        Assert.DoesNotContain(edges, e => e.Value != 0);

        var screw = after.Layouts[0].Wires.OfType<MountingHole>().First();
        // The grid's own holes that go with it are not taken away twice.
        var small = kind == LayoutKind.Pcb ? 0 : screw.Drilled.Count() * (12 / 2 * 0.25 * Math.Sin(Math.PI / 6));
        var expected = 4 * ((Math.PI * screw.Drill * screw.Drill / 4) - small) * BoardModel.Thickness;
        Assert.InRange((Volume(plain) - Volume(holed)) / expected, 0.97, 1.03);
        var solid = Assert.IsType<ExtrudedSolid>(Assert.Single(holed.Solids));
        Assert.Equal(4, solid.ScrewHoles.Length);

        static Mesh3 Board(Project p) => BoardModel.Build(p, p.Layouts[0]).Meshes.Single(m => m.Name == "Board");
        static double Volume(Mesh3 m) => Enumerable.Range(0, m.TriangleCount).Sum(t => Vec3.Dot(m.Corners[3 * t], Vec3.Cross(m.Corners[(3 * t) + 1], m.Corners[(3 * t) + 2]))) / 6;
    }
}
