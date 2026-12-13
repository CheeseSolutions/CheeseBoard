using CheeseBoard.Core.Connectivity;
using CheeseBoard.Core.Documents;
using CheeseBoard.Core.Library;
using CheeseBoard.Core.Tests.Samples;
using static CheeseBoard.Core.Tests.Samples.SampleProjects;

namespace CheeseBoard.Core.Tests.Connectivity;

public sealed class WireCurrentTests
{
    // R1 (top pin 1) and R2 side by side; an L of wire from R1's pin 2 to R2's pin 1, and a dangling stub on it.
    private static (Project Project, PinRef Out, PinRef In) Series(bool stub = false, bool ground = false)
    {
        var s = new Sketch("series");
        var r1 = s.Vertical(BuiltInParts.Resistor(), "R1", 0, 0, "1k", "1");
        var r2 = s.Vertical(BuiltInParts.Resistor(), "R2", 10, 0, "1k", "1");
        var corner = At(0, 8);
        s.Wire(s.Pin(r1, "2"), corner, At(16, 8), At(16, -8), At(10, -8), s.Pin(r2, "1"));
        if (stub) s.Wire(corner, At(-6, 8));
        if (ground) s.Ground(At(16, 8));
        var project = s.Done();
        return (project, Pin(project, r1, "2"), Pin(project, r2, "1"));
    }

    private static PinRef Pin(Project project, ComponentId id, string name)
    {
        var part = project.FindPart(project.Schematic.Find(id)!.PartId)!;
        return new(id, part.Symbol.Pins.Single(p => p.Name == name || p.Number == name).Number);
    }

    [Fact]
    public void A_series_wire_carries_the_pins_current_along_every_piece()
    {
        var (project, from, to) = Series();
        var model = new WireCurrentModel(project, new HashSet<PinRef>());
        // 1 mA leaves R1 at pin 2 (into the net) and enters R2 at pin 1.
        var currents = model.Solve(new Dictionary<PinRef, double> { [from] = -1e-3, [to] = 1e-3 });
        Assert.Equal(5, model.Segments.Length);
        Assert.All(currents, i => Assert.Equal(1e-3, Math.Abs(i), 6));
        // The first piece starts at R1's pin and runs away from it.
        var first = model.Segments.ToList().FindIndex(s => s.A.X == 0 && s.B.X == 0);
        var startsAtPin = model.Segments[first].A.Y < model.Segments[first].B.Y;
        Assert.Equal(startsAtPin ? 1e-3 : -1e-3, currents[first], 6);
    }

    [Fact]
    public void A_dangling_stub_carries_nothing()
    {
        var (project, from, to) = Series(stub: true);
        var model = new WireCurrentModel(project, new HashSet<PinRef>());
        var currents = model.Solve(new Dictionary<PinRef, double> { [from] = -1e-3, [to] = 1e-3 });
        var stub = model.Segments.ToList().FindIndex(s => s.A == At(-6, 8) || s.B == At(-6, 8));
        Assert.Equal(0, currents[stub], 9);
    }

    [Fact]
    public void A_ground_symbol_takes_what_the_pins_leave()
    {
        var (project, from, _) = Series(ground: true);
        var model = new WireCurrentModel(project, new HashSet<PinRef>());
        // Only R1 gives current; it all flows to the ground symbol at (16, 8), none on to R2.
        var currents = model.Solve(new Dictionary<PinRef, double> { [from] = -2e-3 });
        var toR2 = model.Segments.ToList().FindIndex(s => s.A == At(10, -8) || s.B == At(10, -8));
        Assert.Equal(0, currents[toR2], 6);
        var bottom = model.Segments.ToList().FindIndex(s => s == new WireSegment(At(0, 8), At(16, 8)));
        Assert.Equal(2e-3, currents[bottom], 6);
    }

    [Fact]
    public void Every_goal_circuit_builds_a_model()
    {
        foreach (var project in new[] { ClassATransistor(), ClassATube(), Vibrato() })
        {
            var model = new WireCurrentModel(project, new HashSet<PinRef>());
            Assert.NotEmpty(model.Segments);
            Assert.All(model.Solve(new Dictionary<PinRef, double>()), i => Assert.Equal(0, i, 9));
        }
    }
}
