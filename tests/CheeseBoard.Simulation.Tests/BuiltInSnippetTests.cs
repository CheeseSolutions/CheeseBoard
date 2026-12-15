using CheeseBoard.Core.Connectivity;
using CheeseBoard.Core.Documents;
using CheeseBoard.Core.Editing;
using CheeseBoard.Core.Geometry;
using CheeseBoard.Core.Library;

namespace CheeseBoard.Simulation.Tests;

/// <summary>The built-in snippets do what their descriptions say.</summary>
public sealed class BuiltInSnippetTests
{
    [Theory]
    [InlineData("Common-emitter stage", 9, 3.3, 4.5)]
    [InlineData("Emitter follower", 9, 0.93, 1.01)]
    [InlineData("JFET buffer", 9, 0.85, 1.01)]
    [InlineData("Op-amp, non-inverting", 9, 10, 11.1)]
    [InlineData("Triode stage", 250, 40, 70)]
    public void A_stage_has_the_gain_it_says(string name, double supply, double least, double most)
    {
        var project = Fed(name, supply);
        // A high load, as the next stage is.
        using var sim = CircuitSimulation.Start(project, new SimulationSettings(10e-6));
        sim.AdvanceTo(0.3);
        var (low, high) = (double.MaxValue, double.MinValue);
        for (var t = 0.3; t < 0.303; t += 10e-6)
        {
            sim.AdvanceTo(t);
            var v = sim.Voltage("OUT");
            (low, high) = (Math.Min(low, v), Math.Max(high, v));
        }
        Assert.InRange((high - low) / 0.02, least, most);
    }

    [Fact]
    public void The_supply_input_gives_the_supply_less_a_diode()
    {
        using var sim = CircuitSimulation.Start(Fed("Supply input", 9, "DCIN"));
        sim.AdvanceTo(0.01);
        Assert.InRange(sim.Voltage("+9V"), 8.2, 8.95);
    }

    private static Project Fed(string name, double supply, string? rail = null)
    {
        var snippet = BuiltInSnippets.All.Single(s => s.Snippet.Name == name).Snippet;
        var h = new History(snippet);
        rail ??= snippet.Schematic.Ports.First(p => p.Style == PowerStyle.Rail).Net;
        var far = Units.FromMm(500);
        Add(BuiltInParts.VoltageSource(), supply.ToString(System.Globalization.CultureInfo.InvariantCulture), rail, "GND", new(far, 0));
        if (SchematicNetlist.Compute(snippet).Nets.Any(n => n.Name == "IN")) Add(BuiltInParts.SignalSource(), "sine 10mV 1kHz", "IN", "GND", new(far, far));
        if (SchematicNetlist.Compute(snippet).Nets.Any(n => n.Name == "OUT")) Add(BuiltInParts.Resistor(), "1M", "OUT", "GND", new(far, 2 * far));
        return h.Current;

        void Add(Part part, string value, string plus, string minus, Point at)
        {
            var id = ComponentId.New();
            h.Do(SchematicEdits.AddComponent(part, new Transform(at), id));
            h.Do(new("value", p => p with { Schematic = p.Schematic with { Components = [.. p.Schematic.Components.Select(c => c.Id == id ? c with { Value = value, Designator = part.ReferencePrefix + "9" + at.Y / 1_000_000 } : c)] } }));
            h.Do(SchematicEdits.AddLabel(plus, at + part.Symbol.Pins[0].Position, Rotation.R0, ElementId.New()));
            h.Do(SchematicEdits.AddLabel(minus, at + part.Symbol.Pins[1].Position, Rotation.R0, ElementId.New()));
        }
    }
}
