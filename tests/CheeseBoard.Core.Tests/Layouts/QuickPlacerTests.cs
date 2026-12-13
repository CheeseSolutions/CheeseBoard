using CheeseBoard.Core.Documents;
using CheeseBoard.Core.Editing;
using CheeseBoard.Core.Geometry;
using CheeseBoard.Core.Layouts;
using CheeseBoard.Core.Tests.Samples;

namespace CheeseBoard.Core.Tests.Layouts;

public sealed class QuickPlacerTests
{
    [Fact]
    public void Every_part_goes_on_the_board_without_overlaps()
    {
        var project = SampleProjects.Vibrato();
        var layout = Layout.Create("P", new BoardSpec(48, 32));
        project = project.WithLayout(layout);
        var placements = QuickPlacer.Place(project, layout.Id);
        Assert.Equal(project.Schematic.Components.Count(c => project.FindPart(c.PartId) is not null), placements.Count);

        var history = new History(project);
        history.Do(LayoutEdits.SetPlacements(layout.Id, placements));
        var placed = history.Current.FindLayout(layout.Id)!;
        var analysis = BoardAnalysis.Analyze(history.Current, placed);
        Assert.Empty(analysis.Unplaced);
        Assert.DoesNotContain(analysis.Problems, p => p.Code is "DRC001" or "DRC002" or "DRC003");
        var parts = analysis.Placed;
        Assert.All(parts, p => Assert.True(p.Placement.Apply(p.Footprint.Bounds) is var b && b.Min.X >= -0.5 && b.Min.Y >= -0.5 && b.Max.X <= 47.5 && b.Max.Y <= 31.5));
    }

    [Fact]
    public void Placed_parts_stay_and_only_restricts_the_parts()
    {
        var project = SampleProjects.Starter();
        var layout = Layout.Create("P", new BoardSpec(20, 14));
        var history = new History(project.WithLayout(layout));
        var r1 = project.Schematic.Components.Single(c => c.Designator == "R1").Id;
        var r2 = project.Schematic.Components.Single(c => c.Designator == "R2").Id;
        history.Do(LayoutEdits.Place(layout.Id, r1, new(new(3, 3))));

        var placements = QuickPlacer.Place(history.Current, layout.Id, new HashSet<ComponentId> { r1, r2 });
        Assert.Equal([r2], placements.Keys);
        history.Do(LayoutEdits.SetPlacements(layout.Id, placements));
        var analysis = BoardAnalysis.Analyze(history.Current, history.Current.FindLayout(layout.Id)!);
        Assert.Equal(new BoardPlacement(new(3, 3)), history.Current.FindLayout(layout.Id)!.Find(r1)!.Placement);
        Assert.Equal(3, analysis.Unplaced.Length);
        Assert.DoesNotContain(analysis.Problems, p => p.Code is "DRC002" or "DRC003");
    }

    [Fact]
    public void Parts_that_do_not_fit_are_left_out()
    {
        var project = SampleProjects.Starter();
        var layout = Layout.Create("P", new BoardSpec(4, 3));
        project = project.WithLayout(layout);
        var placements = QuickPlacer.Place(project, layout.Id);
        Assert.True(placements.Count < 5);
    }

    [Fact]
    public void Parts_keep_clear_of_wired_holes()
    {
        var project = SampleProjects.Starter();
        var layout = Layout.Create("P", new BoardSpec(12, 8)) with
        {
            Wires = [new Trace(ElementId.New(), [new GridPoint(0, 4), new GridPoint(11, 4)])],
        };
        project = project.WithLayout(layout);
        var placements = QuickPlacer.Place(project, layout.Id);
        var history = new History(project);
        history.Do(LayoutEdits.SetPlacements(layout.Id, placements));
        var analysis = BoardAnalysis.Analyze(history.Current, history.Current.FindLayout(layout.Id)!);
        Assert.All(analysis.Placed.SelectMany(p => p.Pads), pad => Assert.NotEqual(4, pad.Hole.Y));
    }
}
