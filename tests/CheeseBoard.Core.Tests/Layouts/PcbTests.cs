using CheeseBoard.Core.Checks;
using CheeseBoard.Core.Documents;
using CheeseBoard.Core.Geometry;
using CheeseBoard.Core.Layouts;
using CheeseBoard.Core.Persistence;
using CheeseBoard.Core.Tests.Samples;

namespace CheeseBoard.Core.Tests.Layouts;

public sealed class PcbTests(ITestOutputHelper output)
{
    private const long P = Units.StandardPitch;

    private static Layout Board(int columns = 30, int rows = 20) => Layout.Create("PCB 1", new(columns, rows), LayoutKind.Pcb);

    private static Project Sample(string file) => SampleProjects.All().Single(s => s.File == file).Project with { Layouts = [] };

    private static PcbTrack Track(CopperLayer layer, params Point[] path) => new(ElementId.New(), layer, [.. path], 400_000);

    private static (int Columns, int Rows) Size(string file) => file switch { "starter.cheeseboard" => (20, 14), "vibrato.cheeseboard" or "tremolo.cheeseboard" => (48, 32), _ => (30, 20) };

    public static TheoryData<string> Files => ["starter.cheeseboard", "class-a-transistor.cheeseboard", "class-a-tube.cheeseboard", "vibrato.cheeseboard", "tremolo.cheeseboard"];

    private void Finishes(string file, PcbRules rules, int rounds)
    {
        var (columns, rows) = Size(file);
        var layout = Board(columns, rows) with { Pcb = rules };
        var project = Sample(file).WithLayout(layout);
        var result = AutoLayout.Run(project, layout.Id, new() { Workers = 1, MaxRounds = rounds, TimeLimit = TimeSpan.FromMinutes(5) }, cancellationToken: TestContext.Current.CancellationToken);
        output.WriteLine($"{file}: {result.InitialScore} -> {result.Score} in {result.Elapsed.TotalSeconds:0.0} s");
        var analysis = BoardAnalysis.Analyze(project, result.Layout);
        Assert.True(analysis.IsDone, $"{result.InitialScore} -> {result.Score}\n" + string.Join("\n", analysis.Problems.Select(p => $"{p.Code} {p.Message}")));
        Assert.DoesNotContain(analysis.Problems, p => p.Severity == Severity.Error);
    }

    [Theory]
    [MemberData(nameof(Files))]
    public void Two_layers_finish_the_samples(string file) => Finishes(file, new(), 3);

    [Theory]
    [MemberData(nameof(Files))]
    public void A_ground_fill_finishes_the_samples(string file) => Finishes(file, new() { BottomPour = "GND" }, 2);

    [Theory]
    [MemberData(nameof(Files))]
    public void One_layer_with_links_finishes_the_samples(string file) => Finishes(file, new() { Layers = 1 }, 3);

    [Fact]
    public void Distances_between_shapes_are_exact()
    {
        var track = new CopperItem(CopperLayer.Top, new(0, 0), new(10, 0), 0.2, false, 0, null, null);
        Assert.Equal(1.8, track.Gap(track with { A = new(0, 2.2), B = new(10, 2.2) }), 9);
        Assert.True(track.Gap(track with { A = new(5, -3), B = new(5, 3) }) < 0);
        var square = new CopperItem(null, new(5, 2), new(5, 2), 0.8, true, 0.8, null, null);
        Assert.Equal(1.0, track.Gap(square), 9);
        Assert.Equal(1.0, square.Gap(track), 9);
        var round = square with { IsSquare = false, A = new(7, 4), B = new(7, 4) };
        Assert.Equal((Math.Sqrt(2) * 1.2) - 0.8, square.Gap(round), 9);
        Assert.Equal(0, square.DistanceTo(new(5, 0), new(5, 9)));
    }

    [Fact]
    public void Tracks_join_on_one_layer_and_vias_between_them()
    {
        var project = Sample("starter.cheeseboard");
        var r1 = project.Schematic.Components.Single(c => c.Designator == "R1").Id;
        var r2 = project.Schematic.Components.Single(c => c.Designator == "R2").Id;
        // R1 in row 2 and R2 in row 8, both four holes long from column 2.
        var layout = Board().WithPart(new(r1, null, new BoardPlacement(new(2, 2)))).WithPart(new(r2, null, new BoardPlacement(new(2, 8))));
        var (top, middle, bottom) = (new Point(6 * P, 2 * P), new Point(6 * P, 5 * P), new Point(6 * P, 8 * P));
        bool Joined(params BoardWire[] wires) => BoardAnalysis.Analyze(project, layout with { Wires = [.. wires] }).AreConnected(new(6, 2), new(6, 8));
        Assert.True(Joined(Track(CopperLayer.Bottom, top, bottom)));
        Assert.False(Joined(Track(CopperLayer.Bottom, top, middle), Track(CopperLayer.Top, middle, bottom)));
        Assert.True(Joined(Track(CopperLayer.Bottom, top, middle), Track(CopperLayer.Top, middle, bottom), new Via(ElementId.New(), middle)));
        // Half a pitch from another lead is too close for the rules only if the track is wide.
        var wide = Track(CopperLayer.Bottom, new(0, (2 * P) + (P / 2)), new(9 * P, (2 * P) + (P / 2))) with { Width = 800_000 };
        Assert.Contains(BoardAnalysis.Analyze(project, layout with { Wires = [wide] }).Problems, p => p.Code == "DRC015");
        Assert.DoesNotContain(BoardAnalysis.Analyze(project, layout with { Wires = [wide with { Width = 400_000 }] }).Problems, p => p.Code == "DRC015");
        Assert.Contains(BoardAnalysis.Analyze(project, layout with { Wires = [Track(CopperLayer.Top, top, new(6 * P, -P))] }).Problems, p => p.Code == "DRC016");
    }

    [Fact]
    public void A_fill_connects_its_net_unless_a_track_cuts_it_off()
    {
        var project = Sample("starter.cheeseboard");
        var r2 = project.Schematic.Components.Single(c => c.Designator == "R2").Id;
        var d1 = project.Schematic.Components.Single(c => c.Designator == "D1").Id;
        var layout = Board().WithPart(new(r2, null, new BoardPlacement(new(4, 4)))).WithPart(new(d1, null, new BoardPlacement(new(20, 14)))) with { Pcb = new() { BottomPour = "GND" } };
        Assert.True(BoardAnalysis.Analyze(project, layout).Nets.Single(n => n.Name == "GND").IsRouted);
        // From edge to edge between the two.
        var wall = Track(CopperLayer.Bottom, new(12 * P, -P / 4), new(12 * P, (19 * P) + (P / 4)));
        Assert.False(BoardAnalysis.Analyze(project, layout with { Wires = [wall] }).Nets.Single(n => n.Name == "GND").IsRouted);
        Assert.True(BoardAnalysis.Analyze(project, layout with { Wires = [wall with { Layer = CopperLayer.Top }] }).Nets.Single(n => n.Name == "GND").IsRouted);
    }

    [Fact]
    public void Tracks_turn_and_move_with_the_holes_and_are_saved()
    {
        var track = Track(CopperLayer.Top, new(P / 4, 0), new(3 * P, P / 2));
        var moved = (PcbTrack)track.Map(h => h + new GridPoint(2, -1));
        Assert.Equal([new Point((2 * P) + (P / 4), -P), new Point(5 * P, -P / 2)], moved.Path);
        var turned = (PcbTrack)track.Map(h => new GridPoint(4, 4) + Rotation.R90.Apply(h - new GridPoint(4, 4)));
        Assert.Equal([new Point(8 * P, P / 4), new Point((8 * P) - (P / 2), 3 * P)], turned.Path);

        var layout = Board() with { Wires = [track, new Via(ElementId.New(), new(P, P / 4))], Pcb = new() { Layers = 1, BottomPour = "GND" } };
        var path = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}.cheeseboard");
        try
        {
            ProjectFile.Save(Project.Empty.WithLayout(layout), path, "test");
            var opened = Assert.Single(ProjectFile.Load(path).Layouts);
            Assert.Equal(layout.Pcb, opened.Pcb);
            Assert.Equal(track.Path, Assert.IsType<PcbTrack>(opened.Wires[0]).Path);
            Assert.Equal(layout.Wires[1], opened.Wires[1]);
        }
        finally
        {
            File.Delete(path);
        }
    }
}
