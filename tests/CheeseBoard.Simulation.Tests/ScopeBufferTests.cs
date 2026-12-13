namespace CheeseBoard.Simulation.Tests;

public sealed class ScopeBufferTests
{
    [Fact]
    public void Keeps_the_newest_samples_and_cuts_to_the_window()
    {
        var scope = new ScopeBuffer(capacity: 100);
        scope.Configure(["A", "B"], 1e-3);
        for (var i = 0; i < 250; ++i) scope.Add(i * 1e-3, net => net == "A" ? i : -i);
        var all = scope.Snapshot(1);
        Assert.Equal(100, all.Times.Length);
        Assert.Equal(0.150, all.Times[0], 9);
        Assert.Equal(249, all.Values[0][^1]);
        Assert.Equal(-249, all.Values[1][^1]);

        var recent = scope.Snapshot(0.0095);
        Assert.Equal(10, recent.Times.Length);
        Assert.Equal(["A", "B"], recent.Probes);

        scope.Configure(["C"], 2e-3);
        Assert.Empty(scope.Snapshot(1).Times);
        Assert.Equal(2e-3, scope.Interval);
    }

    [Fact]
    public void The_live_loop_samples_the_probed_nets_evenly()
    {
        using var live = new LiveSimulation(Samples.Load("class-a-transistor.cheeseboard"), speed: 0.02, warmUp: 0.2);
        live.Scope.Configure(["OUT", "no such net"], 20e-6);
        var deadline = DateTime.UtcNow.AddSeconds(30);
        ScopeTrace trace;
        do
        {
            Assert.True(DateTime.UtcNow < deadline, live.Error ?? "no samples");
            Thread.Sleep(50);
            trace = live.Scope.Snapshot(3e-3);
        }
        while (trace.Times.Length < 140);

        var steps = trace.Times.Zip(trace.Times.Skip(1), (a, b) => b - a).ToList();
        Assert.All(steps, d => Assert.InRange(d, 19e-6, 45e-6));
        // 10 mV in, gain about 75 here: a ±0.75 V sine.
        var out_ = trace.Values[0];
        Assert.InRange(out_.Max() - out_.Min(), 0.9, 2.2);
        Assert.All(trace.Values[1], v => Assert.True(double.IsNaN(v)));
    }
}
