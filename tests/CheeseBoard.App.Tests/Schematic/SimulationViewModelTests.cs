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
