using CheeseBoard.Core.Documents;
using CheeseBoard.Core.Editing;
using CheeseBoard.Core.Geometry;
using CheeseBoard.Core.Layouts;
using CheeseBoard.Core.Persistence;
using CheeseBoard.Core.Tests.Samples;

namespace CheeseBoard.Core.Tests.Layouts;

public sealed class LayoutEditTests
{
    [Fact]
    public void Moving_merges_into_one_undo_step_and_locked_parts_stay()
    {
        var project = SampleProjects.Starter();
        var layout = Layout.Create("P");
        var (r1, r2) = (project.Schematic.Components[1].Id, project.Schematic.Components[2].Id);
        var history = new History(project.WithLayout(layout));
        history.Do(LayoutEdits.Place(layout.Id, r1, new(new(1, 1))));
        history.Do(LayoutEdits.Place(layout.Id, r2, new(new(1, 5))));
        history.Do(LayoutEdits.SetLocked(layout.Id, [r2], true));
        history.Seal();
        history.Do(LayoutEdits.Move(layout.Id, [r1, r2], [], new(1, 0)));
        history.Do(LayoutEdits.Move(layout.Id, [r1, r2], [], new(1, 0)));
        var moved = history.Current.FindLayout(layout.Id)!;
        Assert.Equal(new GridPoint(3, 1), moved.Find(r1)!.Placement!.Value.Position);
        Assert.Equal(new GridPoint(1, 5), moved.Find(r2)!.Placement!.Value.Position);
        history.Undo();
        Assert.Equal(new GridPoint(1, 1), history.Current.FindLayout(layout.Id)!.Find(r1)!.Placement!.Value.Position);
    }

    [Fact]
    public void Rotating_turns_parts_and_wires_round_their_middle()
    {
        var project = SampleProjects.Starter();
        var layout = Layout.Create("P");
        var r1 = project.Schematic.Components[1].Id;
        var wire = new Trace(ElementId.New(), [new(4, 2), new(6, 2)]);
        var history = new History(project.WithLayout(layout));
        history.Do(LayoutEdits.Place(layout.Id, r1, new(new(4, 4))));
        history.Do(LayoutEdits.AddWire(layout.Id, wire));
        history.Do(LayoutEdits.Rotate(layout.Id, [r1], [wire.Id]));
        var turned = history.Current.FindLayout(layout.Id)!;
        Assert.Equal(Rotation.R90, turned.Find(r1)!.Placement!.Value.Rotation);
        var path = ((Trace)turned.Wires.Single()).Path;
        Assert.Equal(path[0].X, path[1].X);
    }

    [Fact]
    public void Autorouting_replaces_only_its_own_wires()
    {
        var layout = Layout.Create("P");
        var manual = new Jumper(ElementId.New(), new(0, 0), new(5, 0));
        var auto = new Jumper(ElementId.New(), new(0, 1), new(5, 1), WireOrigin.Auto);
        var history = new History(SampleProjects.Starter().WithLayout(layout with { Wires = [manual, auto] }));
        var fresh = new Trace(ElementId.New(), [new(0, 2), new(5, 2)], WireOrigin.Auto);
        history.Do(LayoutEdits.ReplaceAutoWires(layout.Id, [fresh]));
        Assert.Equal([manual.Id, fresh.Id], history.Current.FindLayout(layout.Id)!.Wires.Select(w => w.Id));
    }

    [Fact]
    public void Layouts_survive_a_save_and_load_and_drop_parts_the_schematic_lost()
    {
        var project = SampleProjects.Starter();
        var r1 = project.Schematic.Components[1].Id;
        var layout = Layout.Create("Perfboard 1", new BoardSpec(24, 16)) with
        {
            Parts = [new(r1, "axial-r-5", new(new(3, 4), Rotation.R90), Locked: true), new(ComponentId.New(), null, new(new(9, 9)))],
            Wires = [new Trace(ElementId.New(), [new(1, 1), new(4, 1), new(6, 3)]), new Jumper(ElementId.New(), new(0, 0), new(0, 8))],
        };
        var second = Layout.Create("Perfboard 2");
        using var stream = new MemoryStream();
        ProjectFile.Save(project.WithLayout(layout).WithLayout(second), stream, "test");
        stream.Position = 0;
        var loaded = ProjectFile.Load(stream);
        Assert.Equal(["Perfboard 1", "Perfboard 2"], loaded.Layouts.Select(l => l.Name));
        var back = loaded.Layouts[0];
        Assert.Equal(layout.Board, back.Board);
        Assert.Equal(layout.Parts[0], Assert.Single(back.Parts));
        Assert.Equal(((Trace)layout.Wires[0]).Path, ((Trace)back.Wires[0]).Path);
        Assert.IsType<Jumper>(back.Wires[1]);
    }

    [Theory]
    [InlineData("starter.cheeseboard")]
    [InlineData("class-a-transistor.cheeseboard")]
    [InlineData("class-a-tube.cheeseboard")]
    [InlineData("vibrato.cheeseboard")]
    public void Cropping_shrinks_the_board_to_its_contents_and_keeps_it_working(string file)
    {
        var project = LoadSample(file);
        var layout = project.Layouts.Single();
        Assert.True(BoardAnalysis.Analyze(project, layout).IsDone);
        var history = new History(project);
        history.Do(LayoutEdits.Crop(layout.Id));
        var cropped = history.Current.FindLayout(layout.Id)!;
        // As small as it gets: the contents touch all four edges, and the board still works.
        Assert.True(cropped.Board.Columns * cropped.Board.Rows < layout.Board.Columns * layout.Board.Rows, $"{cropped.Board}");
        Assert.Equal((new GridPoint(0, 0), new GridPoint(cropped.Board.Columns - 1, cropped.Board.Rows - 1)), LayoutEdits.ContentBounds(history.Current, cropped));
        var analysis = BoardAnalysis.Analyze(history.Current, cropped);
        Assert.True(analysis.IsDone, string.Join("\n", analysis.Problems.Select(p => p.Message)));
        // Every body fits within the board's edge.
        foreach (var part in analysis.Placed)
        {
            Assert.True(part.Body.Min.X >= -0.5 - 1e-9 && part.Body.Min.Y >= -0.5 - 1e-9, part.Component.Designator);
            Assert.True(part.Body.Max.X <= cropped.Board.Columns - 0.5 + 1e-9 && part.Body.Max.Y <= cropped.Board.Rows - 0.5 + 1e-9, part.Component.Designator);
        }
        // Cropping again changes nothing; undo brings the old board back.
        history.Do(LayoutEdits.Crop(layout.Id));
        AssertSame(cropped, history.Current.FindLayout(layout.Id)!);
        history.Undo();
        history.Undo();
        AssertSame(layout, history.Current.FindLayout(layout.Id)!);
    }

    [Fact]
    public void Cropping_an_empty_board_leaves_it_alone()
    {
        var layout = Layout.Create("P");
        var project = SampleProjects.Starter().WithLayout(layout);
        Assert.Same(project, LayoutEdits.Crop(layout.Id).Apply(project));
    }

    // Layouts hold immutable arrays, which records compare by reference: compare what they say.
    private static void AssertSame(Layout expected, Layout actual)
    {
        Assert.Equal(expected.Board, actual.Board);
        Assert.Equal(expected.Parts, actual.Parts);
        Assert.Equal(expected.Wires.Select(w => w.Holes.ToList()), actual.Wires.Select(w => w.Holes.ToList()));
    }

    private static Project LoadSample(string file)
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            var path = Path.Combine(dir.FullName, "samples", file);
            if (File.Exists(path)) return ProjectFile.Load(path);
        }
        throw new FileNotFoundException(file);
    }
}
