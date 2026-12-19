using CheeseBoard.Core.Documents;
using CheeseBoard.Core.Editing;
using CheeseBoard.Core.Geometry;
using CheeseBoard.Core.Tests.Samples;
using static CheeseBoard.Core.Tests.TestParts;

namespace CheeseBoard.Core.Tests.Documents;

public sealed class ComponentTextsTests
{
    public static TheoryData<string> Files() => [.. SampleProjects.All().Select(s => s.File)];

    [Theory]
    [MemberData(nameof(Files))]
    public void The_samples_names_and_values_are_readable(string file)
    {
        var project = SampleProjects.All().Single(s => s.File == file).Project;
        var spots = ComponentTexts.Place(project);
        var s = project.Schematic;
        Assert.Equal(s.Components.Length, spots.Count);
        List<(string Text, Rect Area)> texts = [.. s.Components.SelectMany(c => new[] { (c.Designator, ComponentTexts.Area(c.Designator, spots[c.Id].Designator)),
            (c.Designator + " " + c.Value, ComponentTexts.Area(c.Value, spots[c.Id].Value)) })];
        List<(string Text, Rect Area)> others = [.. s.Components.Select(c => ($"{c.Designator}'s symbol", c.Placement.Apply(project.FindPart(c.PartId)!.Symbol.Body))),
            .. s.Labels.Select(l => (l.Name, SchematicGeometry.Bounds(l))), .. s.Ports.Select(p => (p.Net, SchematicGeometry.Bounds(p)))];
        var problems = new List<string>();
        for (var i = 0; i < texts.Count; ++i)
        {
            problems.AddRange(texts.Skip(i + 1).Concat(others).Where(o => o.Area.Overlaps(texts[i].Area)).Select(o => $"{texts[i].Text} is on {o.Text}"));
            problems.AddRange(s.Wires.Where(w => ComponentTexts.Crosses(texts[i].Area, w.A, w.B)).Select(_ => $"a wire goes through {texts[i].Text}"));
        }
        Assert.Empty(problems);
    }

    [Fact]
    public void A_text_only_leaves_its_usual_place_when_something_is_in_the_way()
    {
        var h = new History(Project.Empty);
        ComponentId first = ComponentId.New(), second = ComponentId.New();
        h.Do(SchematicEdits.AddComponent(Resistor, new Transform(At(0, 0)), first));
        var free = ComponentTexts.Place(h.Current)[first];
        Assert.Equal((TextRun.Centred, true), (free.Designator.Run, free.Designator.Above));
        Assert.Equal((TextRun.Centred, false), (free.Value.Run, free.Value.Above));

        h.Do(SchematicEdits.AddComponent(Resistor, new Transform(At(20, 0)), second));
        h.Do(SchematicEdits.AddWire(At(16, 2), At(24, 2), ElementId.New()));
        var crowded = ComponentTexts.Place(h.Current);
        Assert.Equal(free, crowded[first]);
        Assert.True(crowded[second].Value.At.Y < At(20, 0).Y, "the value goes above, away from the wire");
    }

    [Theory]
    [InlineData(-5, 5, 15, 5, true)]
    [InlineData(5, -5, 5, 5, true)]
    [InlineData(2, 2, 8, 8, true)]
    [InlineData(-5, 4, 4, -5, false)]
    [InlineData(-5, 0, 15, 0, false)]
    [InlineData(11, 5, 20, 5, false)]
    public void A_line_crosses_a_text_only_through_its_inside(int ax, int ay, int bx, int by, bool crosses) =>
        Assert.Equal(crosses, ComponentTexts.Crosses(new Rect(new(0, 0), new(10, 10)), new(ax, ay), new(bx, by)));
}
