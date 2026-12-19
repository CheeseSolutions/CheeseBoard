using CheeseBoard.Core.Documents;
using CheeseBoard.Core.Editing;
using CheeseBoard.Core.Library;
using CheeseBoard.Core.Values;
using static CheeseBoard.Simulation.Tests.CircuitSimulationTests;

namespace CheeseBoard.Simulation.Tests;

public sealed class InputDeviceRunTests
{
    /// <summary>The pins to measure between, for every input device there is: a new one without a row here fails the test.</summary>
    private static (string A, string B)[] Contacts(Part part) => part.Spice!.Pins.Length == 2
        ? [(part.Spice.Pins[0], part.Spice.Pins[1])]
        : [.. part.Spice.MoreUnits.Insert(0, part.Spice.Pins).SelectMany(u => new[] { (u[0], u[1]) })];

    [Fact]
    public void Every_input_device_can_be_operated_during_a_run()
    {
        // Each contact is the lower leg of a divider: 10 V through 10k.
        var history = new History(Project.Empty);
        var supply = Place(history, BuiltInParts.Battery(), "V1", "10V", 0);
        Connect(history, "VCC", (supply, "+"));
        Connect(history, "GND", (supply, "-"));
        var measured = new List<(ComponentId Device, string Net, string A, string B)>();
        var x = 40;
        foreach (var part in BuiltInParts.All.Where(p => p.Spice?.Kind is SpiceKind.Potentiometer or SpiceKind.Switch or SpiceKind.LightResistor or SpiceKind.Thermistor))
        {
            var device = Place(history, part, $"X{x}", part.DefaultValue, x += 40);
            foreach (var (a, b) in Contacts(part))
            {
                var net = $"N{measured.Count}";
                var r = Place(history, BuiltInParts.Resistor(), $"R{measured.Count}", "10k", x += 20);
                Connect(history, "VCC", (r, "1"));
                Connect(history, net, (r, "2"), (device, a));
                Connect(history, "GND", (device, b));
                measured.Add((device, net, a, b));
            }
        }
        var project = history.Current;
        Assert.True(measured.Select(m => m.Device).Distinct().Count() >= 14);

        using var sim = CircuitSimulation.Start(project, new SimulationSettings(100e-6));
        foreach (var position in new[] { 0, 1, 0.3, 0.7, 0 })
        {
            foreach (var id in measured.Select(m => m.Device).Distinct()) Assert.True(sim.SetPosition(id, position));
            sim.AdvanceTo(sim.Time + 1e-3);
            foreach (var (id, net, a, b) in measured)
            {
                var device = InputDevice.Of(project, project.Schematic.Find(id)!)!;
                var ohms = device.At(position).Single(r => r.PinA == a && r.PinB == b).Ohms;
                // A pot's free end goes nowhere, so only the measured half counts.
                Assert.Equal(10 * ohms / (ohms + 10e3), sim.Voltage(net), 2);
            }
        }
    }

    [Fact]
    public void Parts_that_nothing_connects_to_ground_do_not_stop_the_rest()
    {
        // A foot switch with two poles unused, a transformer's open secondary, a lone capacitor.
        var history = new History(Project.Empty);
        var supply = Place(history, BuiltInParts.Battery(), "V1", "9V", 0);
        var foot = Place(history, BuiltInParts.FootSwitch(), "SW1", "", 40);
        var r = Place(history, BuiltInParts.Resistor(), "R1", "1k", 80);
        var transformer = Place(history, BuiltInParts.Transformer(), "T1", "1:1", 120);
        Place(history, BuiltInParts.Capacitor(), "C1", "1u", 160);
        Connect(history, "VCC", (supply, "+"), (foot, "1"));
        Connect(history, "OUT", (foot, "C"), (r, "1"), (transformer, "1"));
        Connect(history, "GND", (supply, "-"), (r, "2"), (transformer, "2"));
        using var sim = CircuitSimulation.Start(history.Current, new SimulationSettings(PowerOn: true));
        sim.AdvanceTo(5e-3);
        Assert.Equal(9, sim.Voltage("OUT"), 2);
        // Only the simulator's own netlist has the ties; an export says what is drawn.
        Assert.DoesNotContain("ISLAND", CheeseBoard.Formats.SpiceNetlistExporter.Write(history.Current).Text, StringComparison.Ordinal);
    }

    private static (CircuitSimulation Sim, ComponentId Source) Generator(string value)
    {
        var history = new History(Project.Empty);
        var source = Place(history, BuiltInParts.SignalSource(), "V1", value, 0);
        var load = Place(history, BuiltInParts.Resistor(), "R1", "1k", 20);
        Connect(history, "OUT", (source, "+"), (load, "1"));
        Connect(history, "GND", (source, "-"), (load, "2"));
        return (CircuitSimulation.Start(history.Current, new SimulationSettings(5e-6)), source);
    }

    // Rising passes through zero a second, and the largest and smallest value, over a time.
    private static (double Hertz, double Low, double High, double Jump) Measure(CircuitSimulation sim, double seconds)
    {
        var (start, last, crossings) = (sim.Time, sim.Voltage("OUT"), new List<double>());
        var (low, high, jump) = (last, last, 0.0);
        while (sim.Time < start + seconds)
        {
            var before = sim.Time;
            Assert.True(sim.Step());
            var v = sim.Voltage("OUT");
            if (last < 0 && v >= 0) crossings.Add(before + (sim.Time - before) * -last / (v - last));
            (low, high, jump, last) = (Math.Min(low, v), Math.Max(high, v), Math.Max(jump, Math.Abs(v - last)), v);
        }
        return (crossings.Count > 1 ? (crossings.Count - 1) / (crossings[^1] - crossings[0]) : 0, low, high, jump);
    }

    [Fact]
    public void A_signal_source_changes_while_it_plays_without_a_jump()
    {
        var (sim, source) = Generator("sine 1V 1kHz");
        using var _ = sim;
        var before = Measure(sim, 10.3e-3);
        Assert.Equal(1000, before.Hertz, 0);
        Assert.Equal(1, before.High, 2);

        // Another frequency goes on from where the wave was: no step is longer than the wave's own slope allows.
        Assert.True(sim.SetSignal(source, new SignalSpec(Waveform.Sine, 1, 2500)));
        var faster = Measure(sim, 10e-3);
        Assert.InRange(faster.Hertz, 2490, 2510);
        Assert.InRange(faster.Jump, 0, 2 * Math.PI * 2500 * 5e-6 * 1.1);

        Assert.True(sim.SetSignal(source, new SignalSpec(Waveform.Sine, 3, 2500, 0.5)));
        Measure(sim, 1e-3);
        var louder = Measure(sim, 5e-3);
        Assert.Equal(3.5, louder.High, 1);
        Assert.Equal(-2.5, louder.Low, 1);
    }

    [Fact]
    public void A_signal_source_changes_its_waveform_while_it_plays()
    {
        var (sim, source) = Generator("square 1V 500Hz");
        using var _ = sim;
        // A square is at one of its levels all the time: its mean square is its amplitude's.
        Assert.Equal(1, MeanSquare(sim, 20e-3), 2);
        sim.SetSignal(source, new SignalSpec(Waveform.Triangle, 1, 500));
        Measure(sim, 2e-3);
        Assert.Equal(1 / 3.0, MeanSquare(sim, 20e-3), 2);
        sim.SetSignal(source, new SignalSpec(Waveform.Dc, 2, 500));
        Measure(sim, 2e-3);
        Assert.Equal(2, sim.Voltage("OUT"), 6);
        sim.SetSignal(source, new SignalSpec(Waveform.Sine, 1, 500));
        Measure(sim, 2e-3);
        Assert.Equal(0.5, MeanSquare(sim, 20e-3), 2);
        Assert.False(sim.SetSignal(ComponentId.New(), SignalSpec.Default));
    }

    [Fact]
    public void A_signal_source_may_change_at_any_moment_of_a_run()
    {
        var project = Samples.Load("class-a-transistor.cheeseboard");
        var source = project.Schematic.FindByDesignator("V1")!.Id;
        var random = new Random(1);
        using var sim = CircuitSimulation.Start(project, new SimulationSettings(PowerOn: true));
        for (var i = 0; i < 2000; ++i)
        {
            var spec = new SignalSpec((Waveform)random.Next(4), Math.Pow(10, -3 + 4 * random.NextDouble()), Math.Pow(10, 1 + 3 * random.NextDouble()));
            sim.SetSignal(source, spec);
            try
            {
                sim.AdvanceTo(sim.Time + 2e-3 * random.NextDouble());
            }
            catch (SimulationException e)
            {
                Assert.Fail($"change {i} to {spec.ToText()} at {sim.Time}: {e.Message}");
            }
        }
    }

    [Theory]
    [InlineData(Waveform.Triangle)]
    [InlineData(Waveform.Square)]
    public void A_corner_of_a_wave_that_is_gone_does_not_stall_the_run(Waveform waveform)
    {
        var project = Samples.Load("class-a-transistor.cheeseboard");
        var source = project.Schematic.FindByDesignator("V1")!.Id;
        using var sim = CircuitSimulation.Start(project, new SimulationSettings(PowerOn: true));
        sim.SetSignal(source, new SignalSpec(Waveform.Dc, 0.01, 1000));
        sim.AdvanceTo(20e-3);
        // Long enough for the solver to hear of the wave's first corner, not to reach it.
        sim.SetSignal(source, new SignalSpec(waveform, 0.01, 1000));
        sim.AdvanceTo(sim.Time + 50e-6);
        sim.SetSignal(source, new SignalSpec(Waveform.Sine, 0.01, 1000));

        // From a step near the smallest (1e-14 s) the solver has nowhere to go when it fails.
        var smallest = double.PositiveInfinity;
        while (sim.Time < 22e-3)
        {
            var before = sim.Time;
            sim.Step();
            smallest = Math.Min(smallest, sim.Time - before);
        }
        Assert.True(smallest > 1e-10, $"a step of {smallest:g3} s");
    }

    private static double MeanSquare(CircuitSimulation sim, double seconds)
    {
        var (start, area, last) = (sim.Time, 0.0, sim.Voltage("OUT"));
        while (sim.Time < start + seconds)
        {
            var before = sim.Time;
            sim.Step();
            var v = sim.Voltage("OUT");
            area += (last * last + v * v) / 2 * (sim.Time - before);
            last = v;
        }
        return area / (sim.Time - start);
    }

    [Fact]
    public void The_tremolos_speed_spreads_over_its_whole_knob()
    {
        var project = Samples.Load("tremolo.cheeseboard");
        var speed = project.Schematic.FindByDesignator("SPEED")!;
        Assert.Equal("C100k", speed.Value);
        Assert.Equal("A100k", project.Schematic.FindByDesignator("VOL")!.Value);
        var rates = new[] { 0, 0.25, 0.5, 0.75, 1 }.Select(p => Rate(project, speed.Id, p)).ToArray();
        var ratios = rates.Zip(rates.Skip(1)).Select(r => r.Second / r.First).ToArray();
        var text = string.Join(", ", rates.Select(r => r.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture)));
        // Every quarter turn speeds it up, and none does more than half of the whole (in octaves).
        Assert.All(ratios, r => Assert.True(r > 1.05, text));
        Assert.True(Math.Log(ratios.Max()) < 0.5 * Math.Log(rates[^1] / rates[0]), text);
    }

    private static double Rate(Project project, ComponentId speed, double position)
    {
        using var sim = CircuitSimulation.Start(project, new SimulationSettings(200e-6, PowerOn: true));
        sim.SetPosition(speed, position);
        sim.AdvanceTo(2);
        var samples = new List<(double T, double V)>();
        while (sim.Time < 7)
        {
            sim.AdvanceTo(sim.Time + 2e-3);
            samples.Add((sim.Time, sim.Voltage("LFO")));
        }
        var middle = (samples.Min(s => s.V) + samples.Max(s => s.V)) / 2;
        var rises = samples.Zip(samples.Skip(1)).Where(p => p.First.V < middle && p.Second.V >= middle).Select(p => p.Second.T).ToList();
        Assert.True(rises.Count > 2, $"no LFO at {position}");
        return (rises.Count - 1) / (rises[^1] - rises[0]);
    }
}
