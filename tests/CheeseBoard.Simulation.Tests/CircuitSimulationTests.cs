using CheeseBoard.Core.Documents;
using CheeseBoard.Core.Editing;
using CheeseBoard.Core.Geometry;
using CheeseBoard.Core.Library;

namespace CheeseBoard.Simulation.Tests;

public sealed class CircuitSimulationTests
{
    /// <summary>The smallest and largest value of a net over a time window, sampled every <paramref name="step"/>.</summary>
    private static (double Min, double Max) Swing(CircuitSimulation sim, string net, double from, double to, double step = 20e-6)
    {
        var (min, max) = (double.MaxValue, double.MinValue);
        sim.AdvanceTo(from);
        for (var t = from; t < to; t += step)
        {
            sim.AdvanceTo(t);
            var v = sim.Voltage(net);
            (min, max) = (Math.Min(min, v), Math.Max(max, v));
        }
        return (min, max);
    }

    [Fact]
    public void The_starter_settles_at_its_divider_and_stays()
    {
        using var sim = CircuitSimulation.Start(Samples.Load("starter.cheeseboard"));
        Assert.Equal(0, sim.Time, 9);
        Assert.Equal(4.5, sim.Voltage("MID"), 3);
        Assert.Equal(9, sim.Voltage("+9V"), 6);
        Assert.Equal(0, sim.Voltage("GND"));
        Assert.True(double.IsNaN(sim.Voltage("no such net")));
        sim.AdvanceTo(5e-3);
        Assert.InRange(sim.Time, 5e-3, 5e-3 + 20e-6);
        Assert.Equal(4.5, sim.Voltage("MID"), 3);
    }

    [Theory]
    [InlineData("starter.cheeseboard")]
    [InlineData("class-a-transistor.cheeseboard")]
    [InlineData("class-a-tube.cheeseboard")]
    [InlineData("vibrato.cheeseboard")]
    public void Pin_currents_add_up_to_nothing_on_every_net_without_a_supply(string file)
    {
        var project = Samples.Load(file);
        using var sim = CircuitSimulation.Start(project, new SimulationSettings(10e-6, PowerOn: file == "vibrato.cheeseboard"));
        // The vibrato's oscillator moves fast right after power-on; give it time to settle into its swing.
        sim.AdvanceTo(file == "vibrato.cheeseboard" ? 0.3 : 2e-3);
        var currents = sim.PinCurrents();
        Assert.NotEmpty(currents);
        var netlist = CheeseBoard.Core.Connectivity.SchematicNetlist.Compute(project);
        var supplies = project.Schematic.Ports.Select(p => p.Net).ToHashSet();
        var checkedNets = 0;
        foreach (var net in netlist.Nets.Where(n => !supplies.Contains(n.Name) && !n.Pins.Any(sim.OpaquePins.Contains)))
        {
            var largest = net.Pins.Max(p => Math.Abs(currents.GetValueOrDefault(p)));
            var sum = net.Pins.Sum(p => currents.GetValueOrDefault(p));
            // Capacitor currents come from the integration and match the rest to a fraction of a percent: plenty for dots.
            Assert.True(Math.Abs(sum) <= 1e-9 + largest * 1e-2, $"{file} {net.Name}: the pins' currents add up to {sum:G3} A (largest {largest:G3} A)");
            ++checkedNets;
        }
        Assert.True(checkedNets > 0);
        // The tube's pins are the ones the simulator cannot tell.
        Assert.Equal(file == "class-a-tube.cheeseboard", !sim.OpaquePins.IsEmpty);
    }

    [Fact]
    public void The_transistor_stage_amplifies_its_1kHz_signal()
    {
        using var sim = CircuitSimulation.Start(Samples.Load("class-a-transistor.cheeseboard"));
        var (min, max) = Swing(sim, "OUT", 10e-3, 15e-3);
        // 10 mV in; bypassed emitter: gain gm·(Rc‖RL) ≈ 36 mS · 3.2 kΩ ≈ 115, a little less in practice.
        var gain = (max - min) / 2 / 0.01;
        Assert.InRange(gain, 60, 160);
        Assert.InRange((max + min) / 2, -0.3, 0.3);
    }

    [Fact]
    public void The_tube_stage_amplifies_with_a_12AX7s_gain()
    {
        using var sim = CircuitSimulation.Start(Samples.Load("class-a-tube.cheeseboard"));
        var (min, max) = Swing(sim, "OUT", 10e-3, 13e-3);
        // 50 mV in; a 12AX7 with 100k plate load and bypassed cathode: about 50-65.
        Assert.InRange((max - min) / 2 / 0.05, 35, 75);
    }

    [Fact]
    public void Turning_a_pot_while_running_moves_the_bias()
    {
        var project = Samples.Load("vibrato.cheeseboard");
        var bias = project.Schematic.FindByDesignator("RV3")!.Id;
        using var sim = CircuitSimulation.Start(project, new SimulationSettings(50e-6));
        Assert.Contains(bias, sim.Controllable);
        sim.AdvanceTo(0.2);
        var before = sim.Voltage("LFO");
        Assert.True(sim.SetPosition(bias, 0.1));
        sim.AdvanceTo(0.4);
        Assert.True(sim.Voltage("LFO") > before + 1, $"LFO {before} V before, {sim.Voltage("LFO")} V after");
        Assert.False(sim.SetPosition(project.Schematic.FindByDesignator("R1")!.Id, 0.5));
    }

    [Fact]
    public void The_vibrato_LFO_oscillates()
    {
        var project = Samples.Load("vibrato.cheeseboard");
        using var sim = CircuitSimulation.Start(project, new SimulationSettings(50e-6, PowerOn: true));
        var collector = SpiceNet(project, "Q1", "C");
        var (min, max) = Swing(sim, collector, 1.0, 1.6, 1e-3);
        Assert.True(max - min > 1, $"the LFO collector swings {min:0.00}..{max:0.00} V");
    }

    [Fact]
    public void A_capacitor_charges_through_a_resistor_once_the_switch_closes()
    {
        // 9 V, a switch, 10k, 1 µF to ground: τ = 10 ms.
        var history = new History(Project.Empty);
        var v1 = Place(history, BuiltInParts.Battery(), "V1", "9V", 0);
        var s1 = Place(history, BuiltInParts.Switch(), "S1", "", 20);
        var r1 = Place(history, BuiltInParts.Resistor(), "R1", "10k", 40);
        var c1 = Place(history, BuiltInParts.Capacitor(), "C1", "1u", 60);
        history.Do(SchematicEdits.SetProperty(s1, "position", "off"));
        Connect(history, "SUPPLY", (v1, "+"), (s1, "1"));
        Connect(history, "SWITCHED", (s1, "2"), (r1, "1"));
        Connect(history, "TOP", (r1, "2"), (c1, "1"));
        Connect(history, "GND", (c1, "2"), (v1, "-"));
        const string top = "TOP";

        // From power-on the capacitor starts empty (at the operating point the open switch's 1 GΩ would have charged it).
        using var sim = CircuitSimulation.Start(history.Current, new SimulationSettings(PowerOn: true));
        sim.AdvanceTo(1e-3);
        Assert.InRange(sim.Voltage(top), -0.01, 0.01);
        Assert.True(sim.SetPosition(s1, 1));
        var start = sim.Time;
        sim.AdvanceTo(start + 10e-3);
        // One time constant: 63 % of 9 V.
        Assert.InRange(sim.Voltage(top), 9 * 0.632 - 0.15, 9 * 0.632 + 0.15);
        sim.AdvanceTo(start + 60e-3);
        Assert.InRange(sim.Voltage(top), 8.95, 9.01);
    }

    [Theory]
    [InlineData("J201", 0.9e-3, false)]
    [InlineData("2N5457", 2.1e-3, false)]
    [InlineData("MPF102", 11.8e-3, false)]
    [InlineData("J175", 36e-3, true)]
    [InlineData("NOSUCHJFET", 4e-3, false)]
    public void A_JFET_with_its_gate_at_its_source_conducts_its_IDSS(string model, double idss, bool pChannel)
    {
        // With RD or RS in its model SpiceSharp's JFET conducts nothing: this catches it for every model we ship.
        var history = new History(Project.Empty);
        var v1 = Place(history, BuiltInParts.Battery(), "V1", "5V", 0);
        var j1 = Place(history, BuiltInParts.Jfet(pChannel), "J1", model, 20);
        Connect(history, "DRAIN", (v1, pChannel ? "-" : "+"), (j1, "D"));
        Connect(history, "GND", (v1, pChannel ? "+" : "-"), (j1, "S"), (j1, "G"));
        using var sim = CircuitSimulation.Start(history.Current);
        sim.AdvanceTo(1e-4);
        var drain = sim.PinCurrents().Single(p => p.Key.Component == j1 && p.Key.Pin == history.Current.PartOf(history.Current.Schematic.Find(j1)!).Symbol.Pins.Single(x => x.Name == "D").Number).Value;
        Assert.InRange(Math.Abs(drain), idss * 0.9, idss * 1.1);
    }

    [Fact]
    public void A_direct_coupled_oscillator_starts_from_power_on()
    {
        // A gain stage straight into an emitter follower, three RC sections back to its base: with a supply that is
        // there at once the solver finds no first step.
        var history = new History(Project.Empty);
        var x = 0;
        ComponentId Add(Part part, string designator, string value) => Place(history, part, designator, value, x += 20);
        var v1 = Add(BuiltInParts.Battery(), "V1", "9V");
        var (q1, q2) = (Add(BuiltInParts.Bjt(pnp: false), "Q1", "BC547B"), Add(BuiltInParts.Bjt(pnp: false), "Q2", "BC547B"));
        var (r1, r2, r3) = (Add(BuiltInParts.Resistor(), "R1", "35k"), Add(BuiltInParts.Resistor(), "R2", "22k"), Add(BuiltInParts.Resistor(), "R3", "10k"));
        var (r4, r5) = (Add(BuiltInParts.Resistor(), "R4", "56k"), Add(BuiltInParts.Resistor(), "R5", "3.3M"));
        var (c1, c2, c3) = (Add(BuiltInParts.Capacitor(), "C1", "680n"), Add(BuiltInParts.Capacitor(), "C2", "680n"), Add(BuiltInParts.Capacitor(), "C3", "680n"));
        Connect(history, "VCC", (v1, "+"), (r3, "1"), (q2, "C"));
        Connect(history, "COLLECTOR", (r3, "2"), (q1, "C"), (q2, "B"), (r5, "1"));
        Connect(history, "BASE", (q1, "B"), (r5, "2"), (c3, "2"));
        Connect(history, "LFO", (q2, "E"), (r4, "1"), (c1, "1"));
        Connect(history, "ONE", (c1, "2"), (r1, "1"), (c2, "1"));
        Connect(history, "TWO", (c2, "2"), (r2, "1"), (c3, "1"));
        Connect(history, "GND", (v1, "-"), (q1, "E"), (r1, "2"), (r2, "2"), (r4, "2"));
        using var sim = CircuitSimulation.Start(history.Current, new SimulationSettings(50e-6, PowerOn: true));
        var (min, max) = Swing(sim, "LFO", 2, 3, 1e-3);
        Assert.True(max - min > 4, $"the LFO swings {min:0.00}..{max:0.00} V");
    }

    [Fact]
    public void A_circuit_without_ground_is_refused_with_a_reason()
    {
        var history = new History(Project.Empty);
        Place(history, BuiltInParts.Resistor(), "R1", "1k", 0);
        var e = Assert.Throws<SimulationException>(() => CircuitSimulation.Start(history.Current));
        Assert.Contains("ground", e.Message, StringComparison.Ordinal);
    }

    internal static ComponentId Place(History history, Part part, string designator, string value, long xMm)
    {
        var id = ComponentId.New();
        history.Do(SchematicEdits.AddComponent(part, new Transform(new Point(Units.FromMm(xMm), 0), Rotation.R0), id));
        history.Do(SchematicEdits.SetDesignator(id, designator));
        history.Do(SchematicEdits.SetValue(id, value));
        return id;
    }

    internal static Point Pin(Project p, ComponentId id, string name)
    {
        var c = p.Schematic.Find(id)!;
        var number = p.PartOf(c).Symbol.Pins.Single(x => x.Name == name || x.Number == name).Number;
        return SchematicGeometry.PinEnds(p, c).Single(e => e.Pin == number).At;
    }

    // Joins pins by a net label on each: no wires that could cross other pins.
    internal static void Connect(History history, string net, params (ComponentId Id, string Pin)[] pins)
    {
        foreach (var (id, pin) in pins)
        {
            history.Do(SchematicEdits.AddLabel(net, Pin(history.Current, id, pin), Rotation.R0, ElementId.New()));
        }
    }

    private static string Net(Project p, ComponentId id, string pin)
    {
        var c = p.Schematic.Find(id)!;
        var number = p.PartOf(c).Symbol.Pins.Single(x => x.Name == pin || x.Number == pin).Number;
        return Core.Connectivity.SchematicNetlist.Compute(p).NetOf(new(id, number))!.Name;
    }

    private static string SpiceNet(Project p, string designator, string pin) => Net(p, p.Schematic.FindByDesignator(designator)!.Id, pin);
}
