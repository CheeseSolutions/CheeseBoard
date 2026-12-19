using System.Diagnostics;
using CheeseBoard.Core.Documents;

namespace CheeseBoard.Simulation.Tests;

public sealed class LiveSimulationTests
{
    private static SimulationFrame WaitFor(LiveSimulation live, Func<SimulationFrame, bool> condition, double seconds = 20)
    {
        var deadline = DateTime.UtcNow.AddSeconds(seconds);
        while (DateTime.UtcNow < deadline)
        {
            Assert.Null(live.Error);
            if (live.Latest is { } frame && condition(frame)) return frame;
            Thread.Sleep(10);
        }
        throw new TimeoutException($"no such frame in {seconds} s; the last: {live.Latest}");
    }

    [Fact]
    public void Warms_up_then_follows_the_wall_clock_and_pauses()
    {
        using var live = new LiveSimulation(Samples.Load("class-a-transistor.cheeseboard"), speed: 0.05, warmUp: 1);
        var first = WaitFor(live, f => !f.WarmingUp);
        var wall = Stopwatch.StartNew();
        Assert.True(first.Time >= 1);
        // After a second the output capacitor has charged: the output swings about 0.95 V either side of 0 V. (After 0.2 s
        // it still sits more than a volt too high.)
        Assert.InRange(first.Voltage("OUT"), -1.5, 1.5);
        Assert.Equal(9, first.Voltage("+9V"), 3);

        Thread.Sleep(1000);
        var later = live.Latest!;
        // At 0.05x, 1 s of wall time is 50 ms simulated: less on a busy machine, never more than the time that has passed.
        Assert.InRange(later.Time - first.Time, 0.02, (wall.Elapsed.TotalSeconds * 0.05) + 0.005);

        live.IsPaused = true;
        Thread.Sleep(100);
        var paused = live.Latest!.Time;
        Thread.Sleep(300);
        Assert.Equal(paused, live.Latest!.Time);
        live.IsPaused = false;
        WaitFor(live, f => f.Time > paused + 0.005);
    }

    [Fact]
    public void A_frame_carries_the_current_at_each_pin()
    {
        var project = Samples.Load("class-a-transistor.cheeseboard");
        var q1 = project.Schematic.FindByDesignator("Q1")!.Id;
        using var live = new LiveSimulation(project, speed: 0.05, warmUp: 0.2);
        var frame = WaitFor(live, f => !f.WarmingUp);
        // The stage idles near 1 mA: collector and emitter carry it, the base a hundredth.
        var pins = frame.PinCurrents.Where(p => p.Key.Component == q1).Select(p => Math.Abs(p.Value)).Order().ToArray();
        Assert.Equal(3, pins.Length);
        Assert.InRange(pins[0], 1e-7, 1e-4);
        Assert.InRange(pins[2], 3e-4, 3e-3);
    }

    [Fact]
    public void A_pot_turned_while_running_moves_the_circuit()
    {
        var project = Samples.Load("vibrato.cheeseboard");
        var bias = project.Schematic.FindByDesignator("RV3")!.Id;
        using var live = new LiveSimulation(project, speed: 1, warmUp: 0.2, settings: new SimulationSettings(50e-6));
        var before = WaitFor(live, f => !f.WarmingUp).Voltage("LFO");
        Assert.Contains(bias, live.Controllable);
        live.SetPosition(bias, 0.1);
        WaitFor(live, f => f.Voltage("LFO") > before + 1);
    }

    [Fact]
    public void Starting_positions_apply_from_the_first_frame()
    {
        var project = Samples.Load("vibrato.cheeseboard");
        var bias = project.Schematic.FindByDesignator("RV3")!.Id;
        double Settled(double position)
        {
            using var live = new LiveSimulation(project, speed: 1, warmUp: 0.2, positions: new Dictionary<ComponentId, double> { [bias] = position },
                settings: new SimulationSettings(50e-6));
            return WaitFor(live, f => !f.WarmingUp).Voltage("LFO");
        }
        Assert.True(Settled(0.1) > Settled(0.9) + 1);
    }

    [Fact]
    public void A_circuit_that_cannot_run_says_why()
    {
        using var live = new LiveSimulation(Project.Empty);
        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (live.Error is null && DateTime.UtcNow < deadline) Thread.Sleep(10);
        Assert.Contains("ground", live.Error, StringComparison.Ordinal);
    }
}
