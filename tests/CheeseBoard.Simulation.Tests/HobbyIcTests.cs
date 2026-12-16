using CheeseBoard.Core.Documents;
using CheeseBoard.Core.Editing;
using CheeseBoard.Core.Library;
using static CheeseBoard.Simulation.Tests.CircuitSimulationTests;

namespace CheeseBoard.Simulation.Tests;

/// <summary>The ICs and modules with models of our own, in the circuit of their data sheet.</summary>
public sealed class HobbyIcTests
{
    private readonly History _history = new(Project.Empty);
    private long _x;

    private ComponentId Add(Part part, string designator, string value) => Place(_history, part, designator, value, _x += 30);

    private static (double Min, double Max, double Mean) Measure(CircuitSimulation sim, string net, double from, double to, double step)
    {
        sim.AdvanceTo(from);
        var (min, max, sum, n) = (double.MaxValue, double.MinValue, 0.0, 0);
        for (var t = from; t < to; t += step)
        {
            sim.AdvanceTo(t);
            var v = sim.Voltage(net);
            (min, max, sum, n) = (Math.Min(min, v), Math.Max(max, v), sum + v, n + 1);
        }
        return (min, max, sum / n);
    }

    [Theory]
    [InlineData("7805", "12V", 5)]
    [InlineData("LM7812CT", "15V", 12)]
    [InlineData("78L05", "9V", 5)]
    [InlineData("7809", "9V", 7.2)]
    [InlineData("7905", "12V", -5)]
    public void A_fixed_regulator_holds_its_voltage_or_drops_out(string value, string supply, double expected)
    {
        var (v1, u1, r1) = (Add(BuiltInParts.Battery(), "V1", supply), Add(BuiltInParts.Regulator(), "U1", value), Add(BuiltInParts.Resistor(), "R1", "100R"));
        var negative = expected < 0;
        Connect(_history, "RAW", (v1, negative ? "-" : "+"), (u1, "IN"));
        Connect(_history, "REG", (u1, "OUT"), (r1, "1"));
        Connect(_history, "GND", (v1, negative ? "+" : "-"), (u1, "GND"), (r1, "2"));
        using var sim = CircuitSimulation.Start(_history.Current);
        sim.AdvanceTo(1e-3);
        Assert.InRange(sim.Voltage("REG"), expected - 0.1, expected + 0.1);
        // The load's current comes out of the supply.
        var battery = sim.PinCurrents().Where(p => p.Key.Component == v1).Max(p => Math.Abs(p.Value));
        Assert.InRange(battery, Math.Abs(expected) / 100, Math.Abs(expected) / 100 + 0.01);
    }

    [Fact]
    public void A_regulator_from_power_on_comes_up_with_its_capacitors()
    {
        var (v1, u1, r1) = (Add(BuiltInParts.Battery(), "V1", "9V"), Add(BuiltInParts.Regulator(), "U1", "7805"), Add(BuiltInParts.Resistor(), "R1", "220R"));
        var (c1, c2) = (Add(BuiltInParts.Capacitor(), "C1", "330n"), Add(BuiltInParts.Capacitor(), "C2", "100n"));
        Connect(_history, "RAW", (v1, "+"), (u1, "IN"), (c1, "1"));
        Connect(_history, "REG", (u1, "OUT"), (r1, "1"), (c2, "1"));
        Connect(_history, "GND", (v1, "-"), (u1, "GND"), (r1, "2"), (c1, "2"), (c2, "2"));
        using var sim = CircuitSimulation.Start(_history.Current, new SimulationSettings(PowerOn: true));
        var (_, max, _) = Measure(sim, "REG", 0, 0.05, 1e-3);
        Assert.InRange(sim.Voltage("REG"), 4.9, 5.1);
        Assert.True(max < 5.3);
    }

    [Fact]
    public void An_LM317_is_set_by_its_resistors()
    {
        var (v1, u1) = (Add(BuiltInParts.Battery(), "V1", "15V"), Add(BuiltInParts.AdjustableRegulator(), "U1", "LM317"));
        var (r1, r2, load) = (Add(BuiltInParts.Resistor(), "R1", "240R"), Add(BuiltInParts.Resistor(), "R2", "1.5k"), Add(BuiltInParts.Resistor(), "R3", "100R"));
        Connect(_history, "RAW", (v1, "+"), (u1, "IN"));
        Connect(_history, "REG", (u1, "OUT"), (r1, "1"), (load, "1"));
        Connect(_history, "ADJ", (u1, "ADJ"), (r1, "2"), (r2, "1"));
        Connect(_history, "GND", (v1, "-"), (r2, "2"), (load, "2"));
        using var sim = CircuitSimulation.Start(_history.Current);
        sim.AdvanceTo(1e-3);
        Assert.InRange(sim.Voltage("REG"), 1.25 * (1 + (1500 / 240.0)) - 0.1, 1.25 * (1 + (1500 / 240.0)) + 0.25);
    }

    [Fact]
    public void A_bridge_rectifies_both_halves()
    {
        var (v1, d1) = (Add(BuiltInParts.SignalSource(), "V1", "sine 12V 50Hz"), Add(BuiltInParts.BridgeRectifier(), "D1", "KBP206"));
        var (c1, r1) = (Add(BuiltInParts.ElectrolyticCapacitor(), "C1", "1000u"), Add(BuiltInParts.Resistor(), "R1", "100R"));
        Connect(_history, "A", (v1, "+"), (d1, "AC1"));
        Connect(_history, "B", (v1, "-"), (d1, "AC2"));
        Connect(_history, "DC", (d1, "+"), (c1, "+"), (r1, "1"));
        Connect(_history, "GND", (d1, "-"), (c1, "-"), (r1, "2"));
        using var sim = CircuitSimulation.Start(_history.Current, new SimulationSettings(PowerOn: true));
        var (min, max, _) = Measure(sim, "DC", 0.2, 0.26, 1e-3);
        Assert.InRange(max, 9.8, 11);
        Assert.InRange(max - min, 0.3, 1.2);
    }

    [Theory]
    [InlineData("10k", "68k", "100n", 98.8)]
    [InlineData("1k", "470k", "1u", 1.53)]
    public void A_555_blinks_at_the_rate_of_its_formula(string ra, string rb, string c, double hertz)
    {
        var (v1, u1) = (Add(BuiltInParts.Battery(), "V1", "9V"), Add(BuiltInParts.Timer555(), "U1", "NE555"));
        var (r1, r2, c1, r3) = (Add(BuiltInParts.Resistor(), "R1", ra), Add(BuiltInParts.Resistor(), "R2", rb), Add(BuiltInParts.Capacitor(), "C1", c), Add(BuiltInParts.Resistor(), "R3", "1k"));
        Connect(_history, "VCC", (v1, "+"), (u1, "VCC"), (u1, "RESET"), (r1, "1"));
        Connect(_history, "DIS", (u1, "DIS"), (r1, "2"), (r2, "1"));
        Connect(_history, "CAP", (u1, "THR"), (u1, "TRIG"), (r2, "2"), (c1, "1"));
        Connect(_history, "OUT", (u1, "OUT"), (r3, "1"));
        Connect(_history, "GND", (v1, "-"), (u1, "GND"), (c1, "2"), (r3, "2"));
        using var sim = CircuitSimulation.Start(_history.Current, new SimulationSettings(PowerOn: true));
        var period = 1 / hertz;
        sim.AdvanceTo(2 * period);
        var rises = new List<double>();
        var high = sim.Voltage("OUT") > 4;
        for (var t = 2 * period; t < 7.5 * period; t += period / 200)
        {
            sim.AdvanceTo(t);
            var now = sim.Voltage("OUT") > 4;
            if (now && !high) rises.Add(t);
            high = now;
        }
        Assert.True(rises.Count >= 4, $"{rises.Count} pulses");
        Assert.InRange((rises.Count - 1) / (rises[^1] - rises[0]), hertz * 0.95, hertz * 1.05);
    }

    [Theory]
    [InlineData(false, 20)]
    [InlineData(true, 200)]
    public void An_LM386_amplifies(bool gainCapacitor, double gain)
    {
        var (v1, v2, u1) = (Add(BuiltInParts.Battery(), "V1", "9V"), Add(BuiltInParts.SignalSource(), "V2", "sine 10mV 1kHz"), Add(BuiltInParts.Lm386(), "U1", "LM386"));
        var (c1, ls, c2) = (Add(BuiltInParts.ElectrolyticCapacitor(), "C1", "220u"), Add(BuiltInParts.Speaker(), "LS1", "8R"), Add(BuiltInParts.ElectrolyticCapacitor(), "C2", "10u"));
        Connect(_history, "VCC", (v1, "+"), (u1, "VS"));
        Connect(_history, "IN", (v2, "+"), (u1, "IN+"));
        Connect(_history, "OUT", (u1, "OUT"), (c1, "+"));
        Connect(_history, "SPK", (c1, "-"), (ls, "1"));
        Connect(_history, "GND", (v1, "-"), (v2, "-"), (u1, "GND"), (u1, "IN-"), (ls, "2"));
        if (gainCapacitor) Connect(_history, "G1", (u1, "GAIN1"), (c2, "+"));
        if (gainCapacitor) Connect(_history, "G8", (u1, "GAIN8"), (c2, "-"));
        using var sim = CircuitSimulation.Start(_history.Current);
        var (min, max, mean) = Measure(sim, "OUT", 0.05, 0.055, 10e-6);
        Assert.InRange((max - min) / 0.02, gain * 0.85, gain * 1.05);
        Assert.InRange(mean, 4.2, 4.8);
    }

    [Fact]
    public void Both_halves_of_a_dual_triode_work()
    {
        var (v1, u1) = (Add(BuiltInParts.Battery(), "V1", "250V"), Add(BuiltInParts.DualTriode(), "V2", "12AX7"));
        foreach (var (half, i) in new[] { ("A", 1), ("B", 2) })
        {
            var (rp, rk) = (Add(BuiltInParts.Resistor(), $"R{i}", "100k"), Add(BuiltInParts.Resistor(), $"R{i + 2}", "1.5k"));
            Connect(_history, "HT", (rp, "1"));
            Connect(_history, "P" + half, (rp, "2"), (u1, "P" + half));
            Connect(_history, "K" + half, (rk, "1"), (u1, "K" + half));
            Connect(_history, "GND", (rk, "2"), (u1, "G" + half));
        }
        Connect(_history, "HT", (v1, "+"));
        Connect(_history, "GND", (v1, "-"));
        using var sim = CircuitSimulation.Start(_history.Current);
        sim.AdvanceTo(1e-3);
        Assert.InRange(sim.Voltage("PA"), 120, 200);
        Assert.Equal(sim.Voltage("PA"), sim.Voltage("PB"), 3);
    }
}
