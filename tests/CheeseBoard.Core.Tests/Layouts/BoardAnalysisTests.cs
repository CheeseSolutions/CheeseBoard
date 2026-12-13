using CheeseBoard.Core.Checks;
using CheeseBoard.Core.Documents;
using CheeseBoard.Core.Editing;
using CheeseBoard.Core.Geometry;
using CheeseBoard.Core.Layouts;
using CheeseBoard.Core.Tests.Samples;

namespace CheeseBoard.Core.Tests.Layouts;

public sealed class BoardAnalysisTests
{
    // The starter (V1, R1–R3, D1) with every part in a row of its own: nothing touches, nothing is wired.
    private static (Project Project, Layout Layout) Placed()
    {
        var project = SampleProjects.Starter();
        var layout = Layout.Create("Perfboard 1");
        var history = new History(project.WithLayout(layout));
        var row = 1;
        foreach (var c in project.Schematic.Components.OrderBy(c => c.Designator, DesignatorComparer.Instance))
        {
            history.Do(LayoutEdits.Place(layout.Id, c.Id, new(new(2, row))));
            row += 3;
        }
        var p = history.Current;
        return (p, p.FindLayout(layout.Id)!);
    }

    private static ComponentId Id(Project project, string designator) => project.Schematic.Components.Single(c => c.Designator == designator).Id;

    [Fact]
    public void An_empty_layout_has_everything_in_the_tray()
    {
        var project = SampleProjects.Starter();
        var analysis = BoardAnalysis.Analyze(project, Layout.Create("P"));
        Assert.Equal(5, analysis.Unplaced.Length);
        Assert.Contains(analysis.Problems, p => p.Code == "DRC012");
        Assert.Empty(analysis.Ratsnest);
        Assert.False(analysis.IsDone);
    }

    [Fact]
    public void Placed_but_unwired_parts_show_air_wires_for_every_net()
    {
        var (project, layout) = Placed();
        var analysis = BoardAnalysis.Analyze(project, layout);
        Assert.Empty(analysis.Unplaced);
        Assert.Equal(5, analysis.Placed.Length);
        // +9V and GND join three pins each (two air wires), MID and the LED's net two (one).
        Assert.Equal(6, analysis.Ratsnest.Length);
        Assert.All(analysis.Nets, n => Assert.False(n.IsRouted));
        Assert.Equal(4, analysis.Problems.Count(p => p.Code == "DRC011"));
    }

    [Fact]
    public void Jumpers_along_the_air_wires_finish_the_board()
    {
        var (project, layout) = Placed();
        var history = new History(project);
        foreach (var line in BoardAnalysis.Analyze(project, layout).Ratsnest)
        {
            history.Do(LayoutEdits.AddWire(layout.Id, new Jumper(ElementId.New(), line.A, line.B)));
        }
        var done = BoardAnalysis.Analyze(history.Current, history.Current.FindLayout(layout.Id)!);
        Assert.Empty(done.Ratsnest);
        Assert.All(done.Nets, n => Assert.True(n.IsComplete, n.Name));
        Assert.True(done.IsDone, string.Join("; ", done.Problems.Select(p => p.Message)));
    }

    [Fact]
    public void A_trace_across_two_nets_is_a_short()
    {
        var (project, layout) = Placed();
        var analysis = BoardAnalysis.Analyze(project, layout);
        // R1's pin 1 is on +9V and its pin 2 on MID: a bare wire between them shorts the two.
        var r1 = analysis.Placed.Single(p => p.Component.Designator == "R1");
        var (a, b) = (r1.Pads.First().Hole, r1.Pads.Last().Hole);
        var shorted = new History(project);
        shorted.Do(LayoutEdits.AddWire(layout.Id, new Trace(ElementId.New(), [a + new GridPoint(0, 1), b + new GridPoint(0, 1)])));
        shorted.Do(LayoutEdits.AddWire(layout.Id, new Trace(ElementId.New(), [a, a + new GridPoint(0, 1)])));
        shorted.Do(LayoutEdits.AddWire(layout.Id, new Trace(ElementId.New(), [b, b + new GridPoint(0, 1)])));
        var after = BoardAnalysis.Analyze(shorted.Current, shorted.Current.FindLayout(layout.Id)!);
        var problem = Assert.Single(after.Problems, p => p.Code == "DRC009");
        Assert.Contains("+9V", problem.Message, StringComparison.Ordinal);
        Assert.Contains("MID", problem.Message, StringComparison.Ordinal);
        Assert.Equal(["+9V", "MID"], after.NetsAt(a).Order(StringComparer.Ordinal));
    }

    [Fact]
    public void Leads_sharing_a_hole_parts_off_the_board_and_overlaps_are_errors_or_warnings()
    {
        var (project, layout) = Placed();
        var history = new History(project);
        history.Do(LayoutEdits.Place(layout.Id, Id(project, "R2"), new(new(2, 4))));
        history.Do(LayoutEdits.Place(layout.Id, Id(project, "R3"), new(new(28, 1))));
        var analysis = BoardAnalysis.Analyze(history.Current, history.Current.FindLayout(layout.Id)!);
        Assert.Contains(analysis.Problems, p => p.Code == "DRC002" && p.Severity == Severity.Error);
        Assert.Contains(analysis.Problems, p => p.Code == "DRC003" && p.Severity == Severity.Warning);
        Assert.Contains(analysis.Problems, p => p.Code == "DRC001" && p.Components.Contains(Id(project, "R3")));
    }

    [Fact]
    public void Bare_wires_crossing_diagonally_touch()
    {
        var (project, layout) = Placed();
        var history = new History(project);
        history.Do(LayoutEdits.AddWire(layout.Id, new Trace(ElementId.New(), [new(20, 0), new(21, 1)])));
        history.Do(LayoutEdits.AddWire(layout.Id, new Trace(ElementId.New(), [new(21, 0), new(20, 1)])));
        var analysis = BoardAnalysis.Analyze(history.Current, history.Current.FindLayout(layout.Id)!);
        Assert.True(analysis.AreConnected(new(20, 0), new(21, 0)));
        Assert.False(analysis.AreConnected(new(20, 0), new(22, 0)));
    }
}
