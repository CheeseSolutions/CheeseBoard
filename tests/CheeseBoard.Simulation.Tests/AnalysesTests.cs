using CheeseBoard.Core.Documents;
using CheeseBoard.Core.Editing;
using CheeseBoard.Core.Library;

namespace CheeseBoard.Simulation.Tests;

/// <summary>The analyses against circuits whose answers are known, and the goal circuits against what was worked out for them.</summary>
public sealed class AnalysesTests
{
    // V1 → R1 → OUT → C1 → GND, and a pot across the output where asked.
    private static (Project Project, ComponentId Source, ComponentId Resistor) LowPass(string source = "sine 1V 1kHz")
    {
        var history = new History(Project.Empty);
        var v = CircuitSimulationTests.Place(history, BuiltInParts.SignalSource(), "V1", source, 0);
        var r = CircuitSimulationTests.Place(history, BuiltInParts.Resistor(), "R1", "10k", 40);
        var c = CircuitSimulationTests.Place(history, BuiltInParts.Capacitor(), "C1", "10n", 80);
        CircuitSimulationTests.Connect(history, "IN", (v, "+"), (r, "1"));
        CircuitSimulationTests.Connect(history, "OUT", (r, "2"), (c, "1"));
        CircuitSimulationTests.Connect(history, "GND", (v, "-"), (c, "2"));
        return (history.Current, v, r);
    }

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    [Fact]
    public void A_low_pass_has_its_corner_where_it_should()
    {
        var (project, source, _) = LowPass();
        var curve = Analyses.Response(project, source, "OUT", cancel: Cancel);
        Assert.Equal(10, curve.Frequencies[0], 6);
        Assert.InRange(curve.Frequencies[^1], 99e3, 101e3);
        const double corner = 1 / (2 * Math.PI * 10e3 * 10e-9);
        for (var i = 0; i < curve.Frequencies.Length; ++i)
        {
            var ratio = curve.Frequencies[i] / corner;
            Assert.Equal(-10 * Math.Log10(1 + ratio * ratio), curve.Decibels(i), 3);
        }
        Assert.Null(curve.Corners().Low);
        Assert.InRange(curve.Corners().High!.Value, corner * 0.99, corner * 1.01);
        Assert.InRange(curve.Phases()[^1], -90, -88);
    }

    [Fact]
    public void Varying_a_resistor_moves_the_corner()
    {
        var (project, source, resistor) = LowPass();
        Assert.Equal(["C1", "R1"], Analyses.Variable(project).Select(c => c.Designator));
        var corners = Analyses.Vary(project, resistor).Select(v => (v.Label, Analyses.Response(v.Project, source, "OUT", to: 1e6, label: v.Label, cancel: Cancel).Corners().High!.Value)).ToList();
        Assert.Equal(["2.5 kΩ", "5 kΩ", "10 kΩ", "20 kΩ", "40 kΩ"], corners.Select(c => c.Label));
        foreach (var (a, b) in corners.Zip(corners.Skip(1))) Assert.InRange(a.Value / b.Value, 1.97, 2.03);
    }

    [Fact]
    public void Varying_a_pot_turns_it()
    {
        var project = Samples.Load("tremolo.cheeseboard");
        var pot = Analyses.Variable(project).First(c => c.Designator == "VOL");
        var variations = Analyses.Vary(project, pot.Id);
        Assert.Equal(5, variations.Length);
        Assert.Equal(["0", "0.25", "0.5", "0.75", "1"], variations.Select(v => v.Project.Schematic.Find(pot.Id)!.Properties["position"]));
        var source = Analyses.Sources(project).Single().Id;
        var levels = variations.Select(v => Analyses.Response(v.Project, source, "OUT", 400, 500, cancel: Cancel).Decibels(0)).ToList();
        Assert.True(levels.Max() - levels.Min() > 20, $"VOL moves the level from {levels.Min():0} to {levels.Max():0} dB");
    }

    [Theory]
    [InlineData("class-a-transistor.cheeseboard", 60, 160)]
    [InlineData("class-a-tube.cheeseboard", 20, 80)]
    public void The_response_agrees_with_the_run_in_time(string file, double least, double most)
    {
        var project = Samples.Load(file);
        var source = Analyses.Sources(project).Single();
        // A signal too small to be bent, so the two must agree.
        var small = Analyses.Operated(project, null, new Dictionary<ComponentId, Core.Values.SignalSpec> { [source.Id] = new(Core.Values.Waveform.Sine, 1e-3, 1000) });
        var curve = Analyses.Response(small, source.Id, "OUT", 1000, 1001, 1, cancel: Cancel);
        var gain = curve.Gains[0].Magnitude;
        Assert.InRange(gain, least, most);
        var clip = AudioRenderer.Render(small, "OUT", 0.1, cancel: Cancel).Clip;
        Assert.InRange(clip.Peak / 1e-3, gain * 0.97, gain * 1.03);
    }

    [Fact]
    public void A_sweep_follows_a_divider_in_a_straight_line()
    {
        var project = Samples.Load("starter.cheeseboard");
        var (rc, source, _) = LowPass("dc 1V");
        var curve = Analyses.Transfer(rc, source, "OUT", -2, 2, 41, cancel: Cancel);
        Assert.Equal(41, curve.Outputs.Length);
        Assert.Equal(curve.Inputs, curve.Outputs, (a, b) => Math.Abs(a - b) < 1e-3);
        Assert.Empty(Analyses.Sources(project));
    }

    [Fact]
    public void A_sweep_finds_where_a_transistor_turns_on()
    {
        var history = new History(Project.Empty);
        var v = CircuitSimulationTests.Place(history, BuiltInParts.SignalSource(), "V1", "sine 1V 1kHz", 0);
        var supply = CircuitSimulationTests.Place(history, BuiltInParts.VoltageSource(), "V2", "9V", 40);
        var rb = CircuitSimulationTests.Place(history, BuiltInParts.Resistor(), "R1", "100k", 80);
        var rc = CircuitSimulationTests.Place(history, BuiltInParts.Resistor(), "R2", "10k", 120);
        var q = CircuitSimulationTests.Place(history, BuiltInParts.Bjt(pnp: false), "Q1", "2N3904", 160);
        CircuitSimulationTests.Connect(history, "IN", (v, "+"), (rb, "1"));
        CircuitSimulationTests.Connect(history, "VCC", (supply, "+"), (rc, "1"));
        CircuitSimulationTests.Connect(history, "B", (rb, "2"), (q, "B"));
        CircuitSimulationTests.Connect(history, "OUT", (rc, "2"), (q, "C"));
        CircuitSimulationTests.Connect(history, "GND", (v, "-"), (supply, "-"), (q, "E"));
        var curve = Analyses.Transfer(history.Current, v, "OUT", 0, 3, 31, cancel: Cancel);
        Assert.Equal(9, curve.Outputs[0], 2);
        Assert.InRange(curve.Outputs[^1], 0, 0.2);
        Assert.InRange(curve.Inputs[curve.Outputs.IndexOf(curve.Outputs.First(o => o < 8))], 0.5, 0.9);
    }

    [Fact]
    public void At_rest_the_parts_show_their_voltage_current_and_heat()
    {
        var rest = Analyses.AtRest(Samples.Load("starter.cheeseboard"));
        Assert.Equal(4.5, rest.Nets.Single(n => n.Net == "MID").Volts, 3);
        foreach (var part in rest.Parts.Where(p => p.Designator is "R1" or "R2"))
        {
            Assert.Equal(4.5, Math.Abs(part.Volts), 2);
            Assert.Equal(part.Volts * part.Amps, part.Watts, 9);
            Assert.True(part.Watts > 0);
        }
        // What the supplies put in comes out as heat: every part that is not a source takes some.
        var amp = Analyses.AtRest(Samples.Load("class-a-transistor.cheeseboard"));
        Assert.All(amp.Parts.Where(p => !p.Designator.StartsWith('V')), p => Assert.True(p.Watts > -1e-9, $"{p.Designator} makes {p.Watts} W"));
        Assert.InRange(amp.Parts.Single(p => p.Designator == "Q1").Watts, 1e-3, 50e-3);
        // The tube's currents follow from its neighbours': 0.8 mA from 170 V at the plate to 1.2 V at the cathode.
        var tube = Analyses.AtRest(Samples.Load("class-a-tube.cheeseboard"));
        Assert.InRange(tube.Parts.Single(p => p.Designator == "V2").Watts, 0.13, 0.14);
        Assert.Empty(tube.Untold);
    }

    [Fact]
    public void An_unknown_net_or_a_circuit_without_ground_is_refused()
    {
        var (project, source, _) = LowPass();
        Assert.Throws<SimulationException>(() => Analyses.Response(project, source, "nope", cancel: Cancel));
        Assert.Throws<SimulationException>(() => Analyses.AtRest(Project.Empty));
        Assert.Throws<OperationCanceledException>(() => Analyses.Response(project, source, "OUT", cancel: new CancellationToken(true)));
    }
}
