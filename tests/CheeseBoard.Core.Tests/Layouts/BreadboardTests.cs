using CheeseBoard.Core.Checks;
using CheeseBoard.Core.Documents;
using CheeseBoard.Core.Geometry;
using CheeseBoard.Core.Layouts;
using CheeseBoard.Core.Tests.Samples;

namespace CheeseBoard.Core.Tests.Layouts;

public sealed class BreadboardTests(ITestOutputHelper output)
{
    private static Layout Board(int columns = 63) => Layout.Create("Breadboard 1", new(columns, Breadboard.Rows), LayoutKind.Breadboard);

    private static Project Sample(string file) => SampleProjects.All().Single(s => s.File == file).Project with { Layouts = [] };

    [Theory]
    [InlineData(63, 830)]
    [InlineData(30, 400)]
    public void The_usual_sizes_have_the_usual_number_of_holes(int columns, int holes)
    {
        var layout = Board(columns);
        var pieces = BoardConductors.Of(layout).Pieces;
        Assert.Equal(holes, pieces.Sum(p => p.Count));
        Assert.Equal((2 * columns) + 4, pieces.Count);
        Assert.Equal(holes, Enumerable.Range(0, columns).Sum(x => Enumerable.Range(0, Breadboard.Rows).Count(y => layout.HasHole(new(x, y)))));
        Assert.Equal("a1", layout.HoleLabel(new(0, 3)));
        Assert.Equal("j12", layout.HoleLabel(new(11, 14)));
    }

    [Fact]
    public void Half_columns_are_joined_and_the_gap_parts_them()
    {
        var analysis = BoardAnalysis.Analyze(Project.Empty, Board() with { Wires = [new Jumper(ElementId.New(), new(4, 3), new(9, 10))] });
        Assert.True(analysis.AreConnected(new(4, 7), new(9, 14)));
        Assert.False(analysis.AreConnected(new(4, 7), new(4, 10)));
        Assert.Empty(analysis.Problems);
    }

    [Fact]
    public void Ics_fit_over_the_gap_and_tube_sockets_do_not()
    {
        Assert.True(Breadboard.Fits(Footprints.Find("dip-8-w3")!));
        Assert.True(Breadboard.Fits(Footprints.Find("to92")!));
        Assert.DoesNotContain(Footprints.Presets.Where(f => f.Name.Contains("oval", StringComparison.Ordinal)), Breadboard.Fits);

        // The tube comes on wires, named like its pins.
        var project = Sample("class-a-tube.cheeseboard");
        var tube = project.Schematic.Components.Single(c => c.Designator == "V2");
        Assert.StartsWith("wires-3:", BoardAnalysis.FootprintOf(project, Board(), tube)!.Id, StringComparison.Ordinal);
        Assert.DoesNotContain("wires", BoardAnalysis.FootprintOf(project, Layout.Create("P"), tube)!.Id, StringComparison.Ordinal);
    }

    [Fact]
    public void A_wire_into_the_gap_and_two_in_a_hole_are_errors()
    {
        var layout = Board() with { Wires = [new Jumper(ElementId.New(), new(4, 3), new(9, 8)), new Jumper(ElementId.New(), new(4, 3), new(12, 3))] };
        var problems = BoardAnalysis.Analyze(Project.Empty, layout).Problems;
        Assert.Contains(problems, p => p.Code == "DRC005" && p.Message.Contains("no hole", StringComparison.Ordinal));
        Assert.Contains(problems, p => p.Code == "DRC007" && p.Severity == Severity.Error);
    }

    [Fact]
    public void Quality_counts_wires_their_length_and_crossings()
    {
        var layout = Board() with
        {
            Wires = [new Jumper(ElementId.New(), new(2, 3), new(8, 7)), new Jumper(ElementId.New(), new(2, 7), new(8, 3)), new Jumper(ElementId.New(), new(20, 3), new(23, 3))],
        };
        var quality = LayoutQuality.Measure(Project.Empty, layout);
        Assert.Equal((3, 1, 0), (quality.Wires, quality.Crossings, quality.OverParts));
        Assert.Equal(GridPoint.Distance(new(2, 3), new(8, 7)), quality.LongestWire, 6);
        Assert.Equal((2 * GridPoint.Distance(new(2, 3), new(8, 7))) + 3, quality.WireLength, 6);
    }

    [Theory]
    [InlineData("starter.cheeseboard", 30)]
    [InlineData("class-a-transistor.cheeseboard", 63)]
    [InlineData("class-a-tube.cheeseboard", 63)]
    [InlineData("vibrato.cheeseboard", 126)]
    [InlineData("tremolo.cheeseboard", 126)]
    public void Auto_layout_finishes_the_samples(string file, int columns)
    {
        var layout = Board(columns);
        var project = Sample(file).WithLayout(layout);
        var result = AutoLayout.Run(project, layout.Id, new() { Workers = 1, MaxRounds = 8, TimeLimit = TimeSpan.FromMinutes(5) }, cancellationToken: TestContext.Current.CancellationToken);
        output.WriteLine($"{file}: {result.InitialScore} -> {result.Score} in {result.Elapsed.TotalSeconds:0.0} s");
        output.WriteLine(LayoutQuality.Measure(project, result.Layout).Summary);
        var analysis = BoardAnalysis.Analyze(project, result.Layout);
        Assert.True(analysis.IsDone, $"{result.InitialScore} -> {result.Score}\n" + string.Join("\n", analysis.Problems.Select(p => $"{p.Code} {p.Message}")));
        Assert.DoesNotContain(analysis.Problems, p => p.Severity == Severity.Error);
        Assert.All(result.Layout.Wires, w => Assert.IsType<Jumper>(w));
        // Ground goes by a − rail, by wires or leads in it (the starter's few leads share columns).
        if (file != "starter.cheeseboard")
        {
            Assert.Contains(result.Layout.Wires.SelectMany(w => w.Holes).Concat(analysis.Placed.SelectMany(p => p.Pads.Select(d => d.Hole))),
                h => Breadboard.IsRail(h.Y) && !Breadboard.IsPlus(h.Y) && analysis.NetsAt(h).Contains("GND"));
        }
        // A wire from rail to rail goes straight across.
        Assert.All(result.Layout.Wires.OfType<Jumper>().Where(j => Breadboard.IsRail(j.A.Y) && Breadboard.IsRail(j.B.Y)), j => Assert.Equal(j.A.X, j.B.X));
    }

    [Fact]
    public void Auto_layout_keeps_the_tremolo_tidy()
    {
        var layout = Board();
        var project = Sample("tremolo.cheeseboard").WithLayout(layout);
        var result = AutoLayout.Run(project, layout.Id, new() { Workers = 1, MaxRounds = 30, TimeLimit = TimeSpan.FromMinutes(5) }, cancellationToken: TestContext.Current.CancellationToken);
        var quality = LayoutQuality.Measure(project, result.Layout);
        output.WriteLine(quality.Summary);
        Assert.Equal((0, 0), (quality.Unplaced, quality.UnroutedNets));
        // Before rail bridges, leads in the rails and wires priced by length: 31 wires, 9 over parts, 10 crossings (15 s, 4 seeds).
        Assert.InRange(quality.Wires, 0, 34);
        Assert.InRange(quality.OverParts, 0, 6);
        Assert.InRange(quality.Crossings, 0, 6);
        Assert.InRange(quality.LongestWire, 0, 26);
        // Before wires were kept along rows and columns: about 9 sloping wires.
        Assert.InRange(quality.Sloping, 0, 6);
        // Leads in a rail are of its net: no rail joins two nets.
        Assert.DoesNotContain(BoardAnalysis.Analyze(project, result.Layout).Problems, p => p.Severity == Severity.Error);
        Assert.Contains(BoardAnalysis.Analyze(project, result.Layout).Placed.SelectMany(p => p.Pads), p => Breadboard.IsRail(p.Hole.Y));
    }
}
