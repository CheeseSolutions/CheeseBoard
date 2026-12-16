using CheeseBoard.Core.Checks;
using CheeseBoard.Core.Connectivity;
using CheeseBoard.Core.Documents;
using CheeseBoard.Core.Geometry;
using CheeseBoard.Core.Layouts;
using CheeseBoard.Core.Persistence;
using CheeseBoard.Core.Tests.Samples;

namespace CheeseBoard.Core.Tests.Layouts;

public sealed class StripboardTests(ITestOutputHelper output)
{
    private static Layout Board(int columns = 20, int rows = 10) => Layout.Create("Stripboard 1", new(columns, rows), LayoutKind.Stripboard);

    private static Project Sample(string file) => SampleProjects.All().Single(s => s.File == file).Project with { Layouts = [] };

    [Fact]
    public void A_cut_splits_a_strip_and_belongs_to_neither_side()
    {
        var layout = Board(10, 2) with { Wires = [new TrackCut(ElementId.New(), new(4, 0))] };
        var strips = BoardConductors.Of(layout);
        Assert.Equal(3, strips.Pieces.Count);
        Assert.Equal(4, strips.At(new(0, 0)).Count);
        Assert.Equal(5, strips.At(new(9, 0)).Count);
        Assert.Empty(strips.At(new(4, 0)));
        Assert.Equal(10, strips.At(new(0, 1)).Count);
        Assert.Empty(BoardConductors.Of(layout with { Kind = LayoutKind.Perfboard }).Pieces);
    }

    [Fact]
    public void A_link_joins_two_strips_and_a_cut_parts_them()
    {
        var layout = Board() with { Wires = [new Jumper(ElementId.New(), new(5, 1), new(5, 4))] };
        var analysis = BoardAnalysis.Analyze(Project.Empty, layout);
        Assert.True(analysis.AreConnected(new(0, 1), new(19, 4)));
        Assert.False(analysis.AreConnected(new(0, 1), new(0, 2)));
        Assert.Equal(40, analysis.ConnectedHoles(new(0, 1)).Count());
        var cut = layout with { Wires = layout.Wires.Add(new TrackCut(ElementId.New(), new(8, 4))) };
        analysis = BoardAnalysis.Analyze(Project.Empty, cut);
        Assert.False(analysis.AreConnected(new(0, 1), new(19, 4)));
        Assert.True(analysis.AreConnected(new(0, 1), new(7, 4)));
    }

    [Fact]
    public void A_cut_under_a_link_s_end_or_off_the_board_is_a_problem()
    {
        var layout = Board() with
        {
            Wires = [new Jumper(ElementId.New(), new(5, 1), new(5, 4)), new TrackCut(ElementId.New(), new(5, 4)), new TrackCut(ElementId.New(), new(30, 0))],
        };
        var codes = BoardAnalysis.Analyze(Project.Empty, layout).Problems.Select(p => p.Code).ToList();
        Assert.Contains("DRC014", codes);
        Assert.Contains("DRC005", codes);
    }

    [Fact]
    public void Cuts_are_saved_and_opened()
    {
        var layout = Board() with { Wires = [new TrackCut(ElementId.New(), new(3, 2)), new Jumper(ElementId.New(), new(5, 1), new(5, 4))] };
        var path = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}.cheeseboard");
        try
        {
            ProjectFile.Save(Project.Empty.WithLayout(layout), path, "test");
            var opened = Assert.Single(ProjectFile.Load(path).Layouts);
            Assert.Equal(LayoutKind.Stripboard, opened.Kind);
            Assert.Equal(layout.Wires, opened.Wires);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Theory]
    [InlineData("starter.cheeseboard", 24, 14)]
    [InlineData("class-a-transistor.cheeseboard", 37, 24)]
    [InlineData("class-a-tube.cheeseboard", 48, 34)]
    [InlineData("vibrato.cheeseboard", 64, 48)]
    [InlineData("tremolo.cheeseboard", 64, 48)]
    public void Auto_layout_finishes_the_samples(string file, int columns, int rows)
    {
        var layout = Board(columns, rows);
        var project = Sample(file).WithLayout(layout);
        var result = AutoLayout.Run(project, layout.Id, new() { Workers = 1, MaxRounds = 8, TimeLimit = TimeSpan.FromMinutes(5) }, cancellationToken: TestContext.Current.CancellationToken);
        output.WriteLine($"{file}: {result.InitialScore} -> {result.Score} in {result.Elapsed.TotalSeconds:0.0} s");
        var analysis = BoardAnalysis.Analyze(project, result.Layout);
        Assert.True(analysis.IsDone, $"{result.InitialScore} -> {result.Score}\n" + string.Join("\n", analysis.Problems.Select(p => $"{p.Code} {p.Message}")));
        Assert.DoesNotContain(analysis.Problems, p => p.Severity == Severity.Error);
        Assert.DoesNotContain(result.Layout.Wires, w => w is Trace);
    }

    [Fact]
    public void The_router_keeps_the_user_s_cuts_and_links()
    {
        var layout = Board(24, 14);
        var project = Sample("starter.cheeseboard").WithLayout(layout);
        var placed = project.WithLayout(layout with { Parts = [] });
        placed = LayoutEdits.SetPlacements(layout.Id, QuickPlacer.Place(placed, layout.Id)).Apply(placed);
        var first = Autorouter.Route(placed, layout.Id, new(), cancellationToken: TestContext.Current.CancellationToken);
        Assert.True(first.IsComplete);
        var mine = first.Wires.Select(w => w switch { TrackCut c => (BoardWire)(c with { Origin = WireOrigin.Manual }), Jumper j => j with { Origin = WireOrigin.Manual }, _ => w }).ToList();
        var manual = placed.WithLayout(placed.FindLayout(layout.Id)! with { Wires = [.. mine] });
        var again = Autorouter.Route(manual, layout.Id, new() { RipUpAutoWires = true }, cancellationToken: TestContext.Current.CancellationToken);
        Assert.True(again.IsComplete);
        Assert.Empty(again.Wires);
    }
}
