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
        Assert.True(editor.Turn(bias.Component, -0.1));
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

    [Fact]
    public void On_the_drawing_a_drag_turns_a_pot_and_a_ctrl_click_still_selects_it()
    {
        var editor = new SchematicEditor(Example.All.Single(e => e.File == "vibrato.cheeseboard").Load());
        using var sim = new SimulationViewModel(editor);
        sim.IsRunning = true;
        PollUntil(sim, () => sim.Controls.Count > 0);
        var rv1 = editor.Project.Schematic.Components.Single(c => c.Designator == "RV1");
        var control = sim.Controls.Single(c => c.Component == rv1.Id);
        var start = control.Position;
        var at = rv1.Placement.Offset;
        var tolerance = CheeseBoard.Core.Geometry.Units.FromMm(0.5);
        Assert.True(editor.IsControlAt(at, tolerance));

        editor.PointerPressed(at, tolerance, EditorModifiers.None);
        editor.PointerMoved(at - new CheeseBoard.Core.Geometry.Point(0, 4 * CheeseBoard.Core.Geometry.Units.SchematicGrid));
        editor.PointerReleased(at);
        Assert.Equal(Math.Min(start + 0.25, 1), control.Position, 3);
        Assert.Same(rv1, editor.Project.Schematic.Components.Single(c => c.Designator == "RV1"));
        Assert.True(editor.Selection.IsEmpty);

        editor.PointerPressed(at, tolerance, EditorModifiers.Control);
        editor.PointerReleased(at);
        Assert.Contains(rv1.Id, editor.Selection.Components);
    }

    [Fact]
    public void On_the_drawing_a_press_holds_a_button_and_a_click_steps_a_rotary_switch()
    {
        var editor = new SchematicEditor(SampleCircuits.Inputs());
        using var sim = new SimulationViewModel(editor);
        sim.IsRunning = true;
        PollUntil(sim, () => sim.Controls.Count > 0 && editor.Frame is not null);
        var tolerance = CheeseBoard.Core.Geometry.Units.FromMm(0.5);
        CheeseBoard.Core.Documents.SchematicComponent Find(string part) => editor.Project.Schematic.Components.Single(c => c.PartId == $"cb:{part}");
        ControlItem Control(string part) => sim.Controls.Single(c => c.Component == Find(part).Id);

        var button = Find("button").Placement.Offset;
        editor.PointerPressed(button, tolerance, EditorModifiers.None);
        Assert.Equal(1, Control("button").Position);
        editor.PointerReleased(button);
        Assert.Equal(0, Control("button").Position);
        Assert.False(editor.Turn(Find("button").Id, 0.05));

        var rotary = Find("switch-rotary-3x4").Placement.Offset;
        for (var i = 0; i < 2; ++i)
        {
            editor.PointerPressed(rotary, tolerance, EditorModifiers.None);
            editor.PointerReleased(rotary);
        }
        Assert.Equal("3", Control("switch-rotary-3x4").Readout);
        Assert.True(editor.Turn(Find("switch-rotary-3x4").Id, -0.05));
        Assert.Equal("2", Control("switch-rotary-3x4").Readout);

        // Saved, the rotary stays there; the button has nothing to save.
        sim.SavePositions();
        Assert.Equal("2", Find("switch-rotary-3x4").Properties["position"]);
        Assert.False(Find("button").Properties.ContainsKey("position"));
    }

    [Fact]
    public void A_signal_source_is_played_live_on_the_drawing_and_in_the_properties_without_a_restart()
    {
        var editor = new SchematicEditor(Example.All.Single(e => e.File == "class-a-transistor.cheeseboard").Load());
        using var sim = new SimulationViewModel(editor);
        sim.IsRunning = true;
        PollUntil(sim, () => sim.Signals.Count > 0 && editor.Frame is { WarmingUp: false });
        var source = editor.Project.Schematic.Components.Single(c => c.Designator == "V1");
        var signal = Assert.Single(sim.Signals);
        var before = signal.Spec;

        // The wheel tunes it; a drag makes it louder, and it stays selected for its settings.
        Assert.True(editor.Turn(source.Id, 0.05));
        Assert.True(signal.Spec.Frequency > before.Frequency);
        editor.PointerPressed(source.Placement.Offset, CheeseBoard.Core.Geometry.Units.FromMm(0.5), EditorModifiers.None);
        editor.PointerMoved(source.Placement.Offset - new CheeseBoard.Core.Geometry.Point(0, 2 * CheeseBoard.Core.Geometry.Units.SchematicGrid));
        editor.PointerReleased(source.Placement.Offset);
        Assert.True(signal.Spec.Amplitude > before.Amplitude);
        Assert.Contains(source.Id, editor.Selection.Components);
        Assert.Equal(signal.Spec, sim.SignalSettings[source.Id]);

        // Typing a value, adding a layout: the same run goes on.
        var time = editor.Frame!.Time;
        Assert.True(editor.History.Do(SchematicEdits.SetValue(source.Id, "square 20mV 200Hz")));
        sim.Poll();
        Assert.Equal(new(CheeseBoard.Core.Values.Waveform.Square, 0.02, 200), signal.Spec);
        Assert.Empty(sim.SignalSettings);
        Assert.True(editor.History.Do(new Edit("Add a layout", p => p with { Layouts = [] })));
        Thread.Sleep(400);
        sim.Poll();
        Assert.True(editor.Frame is not null, sim.Status);
        Assert.True(editor.Frame.Time >= time);
        Assert.Same(signal, Assert.Single(sim.Signals));

        signal.Waveform = CheeseBoard.Core.Values.Waveform.Sine;
        sim.SavePositions();
        Assert.Equal("sine 20mV 200Hz", editor.Project.Schematic.Find(source.Id)!.Value);
    }

    [Fact]
    public void Save_positions_writes_them_into_the_file_as_one_edit_without_a_restart()
    {
        var editor = new SchematicEditor(Example.All.Single(e => e.File == "vibrato.cheeseboard").Load());
        using var sim = new SimulationViewModel(editor);
        sim.IsRunning = true;
        PollUntil(sim, () => sim.Controls.Count > 0 && editor.Frame is { WarmingUp: false });
        var rv3 = editor.Project.Schematic.Components.Single(c => c.Designator == "RV3").Id;
        sim.Controls.Single(c => c.Component == rv3).Position = 0.25;
        sim.SavePositions();
        Assert.Equal("0.25", editor.Project.Schematic.Find(rv3)!.Properties["position"]);
        Thread.Sleep(400);
        sim.Poll();
        Assert.StartsWith("t = ", sim.Status, StringComparison.Ordinal);
        Assert.True(editor.History.CanUndo);
        editor.History.Undo();
        Assert.Equal("0.35", editor.Project.Schematic.Find(rv3)!.Properties["position"]);
    }

    [Fact]
    public void Frames_carry_the_wire_currents()
    {
        var editor = new SchematicEditor(Example.All.Single(e => e.File == "class-a-transistor.cheeseboard").Load());
        using var sim = new SimulationViewModel(editor);
        sim.IsRunning = true;
        PollUntil(sim, () => editor.Frame is { WarmingUp: false });
        var frame = editor.Frame!;
        Assert.Equal(frame.Segments.Length, frame.Currents.Length);
        // The collector's pins touch R1's and C3's directly; the wires carry the bias divider's ~0.15 mA and the signal.
        Assert.InRange(frame.Currents.Max(Math.Abs), 5e-5, 1e-2);
    }

    [Fact]
    public void The_speed_slider_moves_by_powers_of_ten_and_stops_at_the_round_speeds()
    {
        using var sim = new SimulationViewModel(new SchematicEditor(CheeseBoard.Core.Documents.Project.Empty));
        sim.Speed = sim.Speeds[0];
        Assert.Equal(0, sim.SpeedExponent, 6);
        Assert.Equal("Real time", sim.SpeedLabel);
        sim.SpeedExponent = -2.4;
        Assert.Equal(Math.Pow(10, -2.4), sim.Speed.Speed, 9);
        Assert.Equal("1/250 speed", sim.SpeedLabel);
        // Near a round speed it takes the round one: the list's own choice.
        sim.SpeedExponent = -1.97;
        Assert.Same(sim.Speeds[2], sim.Speed);
        sim.SpeedExponent = -9;
        Assert.Equal(1e-5, sim.Speed.Speed, 12);
    }
}
