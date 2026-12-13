using CheeseBoard.Core.Connectivity;
using CheeseBoard.Core.Documents;
using CheeseBoard.Core.Editing;
using CheeseBoard.Core.Geometry;
using CheeseBoard.Core.Tests.Samples;

namespace CheeseBoard.Core.Tests.Editing;

public sealed class SchematicClipboardTests
{
    private static readonly Project Starter = SampleProjects.All().Single(s => s.File == "starter.cheeseboard").Project;

    private static Selection All(Project p) => new(
        [.. p.Schematic.Components.Select(c => c.Id)],
        [.. p.Schematic.Wires.Select(w => w.Id), .. p.Schematic.Labels.Select(l => l.Id), .. p.Schematic.Ports.Select(o => o.Id)]);

    [Fact]
    public void A_copy_pasted_into_an_empty_project_is_the_same_circuit()
    {
        var text = SchematicClipboard.Copy(Starter, All(Starter));
        var history = new History(Project.Empty);
        var paste = SchematicClipboard.Paste(text, new Point(Units.FromMm(100), Units.FromMm(50)), Units.SchematicGrid, out var pasted)!;
        Assert.True(history.Do(paste));
        var copy = history.Current;

        Assert.Equal(Starter.Schematic.Components.Select(c => c.Designator).Order(), copy.Schematic.Components.Select(c => c.Designator).Order());
        Assert.Equal(Starter.Schematic.Components.Length + Starter.Schematic.Wires.Length + Starter.Schematic.Labels.Length + Starter.Schematic.Ports.Length,
            pasted.Components.Count + pasted.Elements.Count);
        Assert.Empty(pasted.Components.Intersect(Starter.Schematic.Components.Select(c => c.Id)));
        Assert.Equal(Nets(Starter), Nets(copy));
        Assert.All(copy.Schematic.Wires, w => Assert.Equal(w.A, w.A.Snap(Units.SchematicGrid)));
    }

    [Fact]
    public void Pasting_next_to_the_original_renumbers_and_keeps_both_circuits_apart()
    {
        var history = new History(Starter);
        var text = SchematicClipboard.Copy(Starter, All(Starter));
        history.Do(SchematicClipboard.Paste(text, new Point(Units.FromMm(300), 0), Units.SchematicGrid, out _)!);
        var designators = history.Current.Schematic.Components.Select(c => c.Designator).ToList();
        Assert.Equal(designators.Count, designators.Distinct().Count());
        Assert.Contains("R4", designators);
        Assert.Contains("V2", designators);
        // The copy is its own circuit, except that names join: the copied MID label and +9V meet the originals.
        Assert.Equal(Starter.Schematic.Components.Length * 2, history.Current.Schematic.Components.Length);
        Assert.Empty(SchematicNetlist.Compute(history.Current).Unconnected);
        Assert.True(history.Undo());
        Assert.Same(Starter, history.Current);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("hello")]
    [InlineData("{\"format\": \"something-else\"}")]
    [InlineData("{\"format\": \"cheeseboard-clipboard\", \"version\": 99, \"library\": [], \"schematic\": {}}")]
    [InlineData("{\"format\": \"cheeseboard-clipboard\", broken")]
    public void Other_text_does_not_paste(string? text) => Assert.Null(SchematicClipboard.Paste(text, Point.Zero, Units.SchematicGrid, out _));

    [Fact]
    public void Nothing_selected_copies_nothing() => Assert.Null(SchematicClipboard.Copy(Starter, Selection.Empty));

    private static List<string> Nets(Project p)
    {
        var designators = p.Schematic.Components.ToDictionary(c => c.Id, c => c.Designator);
        return [.. SchematicNetlist.Compute(p).Nets.Select(n => string.Join(' ', n.Pins.Select(x => $"{designators[x.Component]}.{x.Pin}").Order())).Order()];
    }
}
