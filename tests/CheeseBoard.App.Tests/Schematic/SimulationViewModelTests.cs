using CheeseBoard.App.Schematic;
using CheeseBoard.Core.Editing;

namespace CheeseBoard.App.Tests.Schematic;

public sealed class SimulationViewModelTests
{
    private static void PollUntil(SimulationViewModel sim, Func<bool> condition, double seconds = 30)
    {
        var deadline = DateTime.UtcNow.AddSeconds(seconds);
        while (!condition())
        {
            Assert.True(DateTime.UtcNow < deadline, $"timed out; status: {sim.Status}");
            Thread.Sleep(20);
            sim.Poll();
        }
    }

    [Fact]
    public void Runs_the_document_with_its_controls_and_restarts_after_an_edit()
    {
        var editor = new SchematicEditor(Example.All.Single(e => e.File == "vibrato.cheeseboard").Load());
        using var sim = new SimulationViewModel(editor) { };
        sim.IsRunning = true;
        sim.Speed = sim.Speeds[0];
        PollUntil(sim, () => editor.Frame is { WarmingUp: false });
        Assert.StartsWith("t = ", sim.Status, StringComparison.Ordinal);
        Assert.True(sim.HasControls);
        Assert.Equal(["RV1 (25k)", "RV2 (25k)", "RV3 (25k)"], sim.Controls.Select(c => c.Label));

        // The wheel over a pot turns it.
        var bias = sim.Controls.Single(c => c.Label.StartsWith("RV3", StringComparison.Ordinal));
        var start = bias.Position;
        Assert.True(editor.Turn!(bias.Component, -0.1));
        Assert.Equal(start - 0.1, bias.Position, 6);
        var lfo = editor.Frame!.Voltage("LFO");
        bias.Position = 0.05;
        PollUntil(sim, () => editor.Frame!.Voltage("LFO") > lfo + 1);

        // An edit restarts it, keeping the knob.
        var before = editor.Frame!.Time;
        var r1 = editor.Project.Schematic.FindByDesignator("R1")!.Id;
        Assert.True(editor.History.Do(SchematicEdits.SetValue(r1, "120k")));
        PollUntil(sim, () => editor.Frame is null || editor.Frame.Time < before);
        PollUntil(sim, () => editor.Frame is { WarmingUp: false } && sim.Controls.Count == 3);
        Assert.Equal(0.05, sim.Controls.Single(c => c.Component == bias.Component).Position, 6);

        sim.IsRunning = false;
        Assert.Null(editor.Frame);
        Assert.False(sim.HasControls);
    }

    [Fact]
    public void The_probe_tool_puts_nets_on_the_scope_and_samples_arrive()
    {
        var editor = new SchematicEditor(Example.All.Single(e => e.File == "class-a-transistor.cheeseboard").Load());
        using var sim = new SimulationViewModel(editor);
        editor.SelectTool(SchematicTool.Probe);
        var label = editor.Project.Schematic.Labels.Single(l => l.Name == "OUT");
        editor.PointerPressed(label.Position, CheeseBoard.Core.Geometry.Units.FromMm(0.5), EditorModifiers.None);
        Assert.Equal(["OUT"], sim.Probes.Select(p => p.Net));
        Assert.True(sim.ScopeOpen);
        sim.ToggleProbe("+9V");
        Assert.Equal([("OUT", 0), ("+9V", 1)], editor.ProbedNets);

        sim.Timebase = sim.Timebases[0];
        sim.Speed = sim.Speeds[1];
        sim.IsRunning = true;
        PollUntil(sim, () => sim.Trace.Times.Length > 50);
        Assert.Equal(["OUT", "+9V"], sim.Trace.Probes);
        Assert.All(sim.Trace.Values[1], v => Assert.Equal(9, v, 3));

        // Clicking a probed net again takes it off, and the colour is free for the next.
        editor.PointerPressed(label.Position, CheeseBoard.Core.Geometry.Units.FromMm(0.5), EditorModifiers.None);
        sim.ToggleProbe("GND");
        Assert.Equal([("+9V", 1), ("GND", 0)], editor.ProbedNets);
        sim.RemoveProbeCommand.Execute(sim.Probes[0]);
        Assert.Equal(["GND"], sim.Probes.Select(p => p.Net));
    }

    [Fact]
    public void A_circuit_that_cannot_run_stops_with_the_reason()
    {
        var editor = new SchematicEditor(CheeseBoard.Core.Documents.Project.Empty);
        using var sim = new SimulationViewModel(editor);
        sim.IsRunning = true;
        PollUntil(sim, () => !sim.IsRunning);
        Assert.Contains("ground", sim.Error, StringComparison.Ordinal);
        Assert.StartsWith("Stopped: ", sim.Status, StringComparison.Ordinal);
    }
}
