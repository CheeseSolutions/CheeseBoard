using CheeseBoard.Core.Connectivity;
using CheeseBoard.Core.Documents;
using CheeseBoard.Core.Editing;
using CheeseBoard.Core.Geometry;
using CheeseBoard.Core.Library;

namespace CheeseBoard.Core.Tests.Editing;

public sealed class SchematicDrafterTests
{
    // The nets as what they join, whatever they are called.
    private static List<string> Joined(Project p) =>
        [.. SchematicNetlist.Compute(p).Nets.Where(n => n.Pins.Length > 1).Select(n => string.Join(' ', n.Pins.Select(x => $"{x.Component}-{x.Pin}").Order(StringComparer.Ordinal))).Order(StringComparer.Ordinal)];

    public static TheoryData<int> Seeds => [.. Enumerable.Range(0, 60)];

    [Theory]
    [MemberData(nameof(Seeds))]
    public void Any_netlist_is_drawn_exactly(int seed)
    {
        var random = new Random(seed);
        var parts = BuiltInParts.All;
        var components = Enumerable.Range(0, random.Next(1, 40)).Select(i =>
        {
            // Mostly small parts, as in real circuits.
            var part = random.Next(3) > 0 ? parts[random.Next(8)] : parts[random.Next(parts.Length)];
            return new DraftComponent(ComponentId.New(), part, part.ReferencePrefix + (i + 1), part.DefaultValue);
        }).ToList();
        string?[] named = ["GND", "+9V", "OUT", "a rather long net name"];
        var pins = components.SelectMany(c => c.Part.Symbol.Pins.Select(p => new PinRef(c.Id, p.Number))).Where(_ => random.Next(10) > 0).ToArray();
        random.Shuffle(pins);
        var nets = new List<DraftNet>();
        for (var i = 0; i < pins.Length;)
        {
            var n = Math.Min(random.Next(1, 6), pins.Length - i);
            nets.Add(new(nets.Count < named.Length ? named[nets.Count] : null, [.. pins[i..(i + n)]]));
            i += n;
        }
        var project = components.Aggregate(Project.Empty, (p, c) => p.WithPart(c.Part)) with { Schematic = SchematicDrafter.Draft(components, nets) };
        Assert.Equal(components.Select(c => c.Id), project.Schematic.Components.Select(c => c.Id));
        Assert.Equal(
            nets.Where(n => n.Pins.Length > 1).Select(n => string.Join(' ', n.Pins.Select(x => $"{x.Component}-{x.Pin}").Order(StringComparer.Ordinal))).Order(StringComparer.Ordinal),
            Joined(project));
        // Nothing on top of anything else.
        var bodies = project.Schematic.Components.Select(c => c.Placement.Apply(project.FindPart(c.PartId)!.Symbol.Body)).ToList();
        for (var i = 0; i < bodies.Count; ++i)
        {
            for (var j = 0; j < i; ++j) Assert.False(bodies[i].Overlaps(bodies[j]));
        }
        Assert.All(project.Schematic.Components, c => Assert.Equal(c.Placement.Offset, c.Placement.Offset.Snap(Units.SchematicGrid)));
    }

    [Theory]
    [InlineData("starter")]
    [InlineData("class-a-transistor")]
    [InlineData("class-a-tube")]
    [InlineData("vibrato")]
    [InlineData("tremolo")]
    public void Redrawing_a_sample_keeps_its_nets_and_names(string sample)
    {
        var project = Samples.SampleProjects.All().Single(s => s.File == sample + ".cheeseboard").Project;
        var h = new History(project);
        h.Do(SchematicDrafter.Redraw());
        Assert.Equal(Joined(project), Joined(h.Current));
        Assert.Equal(project.Schematic.Components.Select(c => (c.Id, c.Designator, c.Value)), h.Current.Schematic.Components.Select(c => (c.Id, c.Designator, c.Value)));
        var names = SchematicNetlist.Compute(h.Current).Nets.Select(n => n.Name).ToHashSet();
        Assert.All(SchematicNetlist.Compute(project).Nets.Where(n => n.IsNamed), n => Assert.Contains(n.Name, names));
        h.Undo();
        Assert.Same(project, h.Current);
    }

    // One transistor and what belongs to it is one drawing with wires, not a list of parts with labels.
    [Fact]
    public void A_transistor_stage_is_drawn_around_its_transistor()
    {
        DraftComponent Of(Part part, string designator) => new(ComponentId.New(), part, designator, part.DefaultValue);
        var q = Of(BuiltInParts.Bjt(pnp: false, "EBC"), "Q1");
        var (r1, r2, rc, re) = (Of(BuiltInParts.Resistor(), "R1"), Of(BuiltInParts.Resistor(), "R2"), Of(BuiltInParts.Resistor(), "R3"), Of(BuiltInParts.Resistor(), "R4"));
        var (cin, cout) = (Of(BuiltInParts.Capacitor(), "C1"), Of(BuiltInParts.Capacitor(), "C2"));
        PinRef Pin(string name) => new(q.Id, q.Part.Symbol.Pins.Single(p => p.Name == name).Number);
        var drawn = SchematicDrafter.Draft([q, r1, r2, rc, re, cin, cout], [
            new("+9V", [new(r1.Id, "1"), new(rc.Id, "1")]), new("GND", [new(r2.Id, "2"), new(re.Id, "2")]),
            new(null, [Pin("B"), new(r1.Id, "2"), new(r2.Id, "1"), new(cin.Id, "2")]), new(null, [Pin("C"), new(rc.Id, "2"), new(cout.Id, "1")]),
            new(null, [Pin("E"), new(re.Id, "1")]), new("IN", [new(cin.Id, "1")]), new("OUT", [new(cout.Id, "2")]),
        ]);
        Assert.Equal(["IN", "OUT"], drawn.Labels.Select(l => l.Name).Order());
        Assert.Equal(2, drawn.Ports.Count(p => p.Style == PowerStyle.Rail));
        Assert.Equal(2, drawn.Ports.Count(p => p.Style == PowerStyle.Ground));
    }

    [Theory]
    [InlineData("GND", PowerStyle.Ground)]
    [InlineData("+9V", PowerStyle.Rail)]
    [InlineData("-12V", PowerStyle.Rail)]
    [InlineData("OUT", null)]
    [InlineData("IN+", null)]
    public void Supplies_are_told_by_name(string name, PowerStyle? style) => Assert.Equal(style, SchematicDrafter.PowerStyleOf(name));
}
