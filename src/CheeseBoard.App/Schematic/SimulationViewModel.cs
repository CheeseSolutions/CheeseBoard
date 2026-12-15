using System.Collections.Immutable;
using System.Collections.ObjectModel;
using System.Diagnostics;
using CheeseBoard.Core.Documents;
using CheeseBoard.Core.Editing;
using CheeseBoard.Core.Library;
using CheeseBoard.Core.Values;
using CheeseBoard.Simulation;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace CheeseBoard.App.Schematic;

/// <summary>A simulation speed choice: simulated seconds per wall second.</summary>
public sealed record SpeedChoice(string Label, double Speed)
{
    public override string ToString() => Label;
}

/// <summary>A scope timebase: the simulated time across the scope.</summary>
public sealed record TimebaseChoice(string Label, double Window)
{
    public override string ToString() => Label;
}

/// <summary>A net on the scope; <see cref="Index"/> picks its trace colour (the theme's series).</summary>
public sealed record ProbeItem(string Net, int Index);

/// <summary>
/// The live simulation of the open document: Run and pause, speed, the readout, the Controls panel. The window polls it
/// (<see cref="Poll"/>) about 30 times a second: the newest frame goes to the editor for the canvas, and an edit to the
/// circuit restarts the simulation shortly after (keeping the controls' positions); one that leaves the circuit as it is
/// (a board layout, a signal source's settings) does not.
/// </summary>
public sealed partial class SimulationViewModel : ObservableObject, ILiveControls, IDisposable
{
    private static readonly TimeSpan RestartDelay = TimeSpan.FromMilliseconds(300);

    private readonly SchematicEditor _editor;
    private readonly Dictionary<ComponentId, double> _positions = [];
    private readonly Dictionary<ComponentId, SignalSpec> _signals = [];
    private LiveSimulation? _live;
    private Project? _running;
    private long _changedAt;

    public SimulationViewModel(SchematicEditor editor)
    {
        _editor = editor;
        _editor.LiveControls = this;
        _editor.NetProbed += (_, net) => ToggleProbe(net);
        Speed = Speeds[2];
        Timebase = Timebases[1];
        _editor.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName != nameof(SchematicEditor.History)) return;
            // A new document: forget the old one's knobs and stop.
            _positions.Clear();
            _signals.Clear();
            Probes.Clear();
            ProbesChanged();
            IsRunning = false;
        };
    }

    public IReadOnlyList<SpeedChoice> Speeds { get; } =
    [
        new("Real time", 1),
        new("1/10 speed", 0.1),
        new("1/100 speed", 0.01),
        new("1/1000 speed", 0.001),
    ];

    public IReadOnlyList<TimebaseChoice> Timebases { get; } =
    [
        new("1 ms", 1e-3),
        new("5 ms", 5e-3),
        new("20 ms", 20e-3),
        new("100 ms", 0.1),
        new("500 ms", 0.5),
        new("2 s", 2),
    ];

    /// <summary>The nets on the scope, in trace order.</summary>
    public ObservableCollection<ProbeItem> Probes { get; } = [];

    /// <summary>Whether the scope panel is shown (it opens with the first probe).</summary>
    [ObservableProperty]
    public partial bool ScopeOpen { get; set; }

    [ObservableProperty]
    public partial TimebaseChoice Timebase { get; set; } = null!;

    /// <summary>The newest scope samples, for the scope view.</summary>
    [ObservableProperty]
    public partial ScopeTrace Trace { get; private set; } = ScopeTrace.Empty;

    partial void OnTimebaseChanged(TimebaseChoice value) => ConfigureScope();

    /// <summary>Puts a net on the scope, or takes it off if it is there.</summary>
    [RelayCommand]
    public void ToggleProbe(string net)
    {
        if (Probes.FirstOrDefault(p => p.Net == net) is { } existing)
        {
            Probes.Remove(existing);
        }
        else
        {
            // The lowest colour no other probe uses.
            var index = Enumerable.Range(0, 8).FirstOrDefault(i => Probes.All(p => p.Index != i));
            Probes.Add(new ProbeItem(net, index));
            ScopeOpen = true;
        }
        ProbesChanged();
    }

    [RelayCommand]
    private void RemoveProbe(ProbeItem probe)
    {
        Probes.Remove(probe);
        ProbesChanged();
    }

    private void ProbesChanged()
    {
        _editor.ProbedNets = [.. Probes.Select(p => (p.Net, p.Index))];
        ConfigureScope();
    }

    // The buffer holds 4096 samples: spread them over twice the window, so the scope is full right after a change.
    private void ConfigureScope()
    {
        Timebase ??= Timebases[1];
        // Whatever was drawn belongs to the probes as they were.
        Trace = ScopeTrace.Empty;
        if (_live is null) return;
        _live.Scope.Configure(Probes.Select(p => p.Net), Math.Max(Timebase.Window * 2 / _live.Scope.Capacity, 5e-6));
        Trace = ScopeTrace.Empty;
    }

    /// <summary>The input devices of the running circuit: pots, switches, buttons, sensors.</summary>
    public ObservableCollection<ControlItem> Controls { get; } = [];

    /// <summary>The signal sources of the running circuit.</summary>
    public ObservableCollection<SignalItem> Signals { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasControls))]
    public partial bool IsRunning { get; set; }

    public bool HasControls => IsRunning && Controls.Count + Signals.Count > 0;

    [ObservableProperty]
    public partial bool IsPaused { get; set; }

    [ObservableProperty]
    public partial SpeedChoice Speed { get; set; } = null!;

    /// <summary>"t = 1.25 s", "Warming up", or why it stopped.</summary>
    [ObservableProperty]
    public partial string Status { get; private set; } = "";

    /// <summary>Why the last run stopped, or null.</summary>
    [ObservableProperty]
    public partial string? Error { get; private set; }

    partial void OnSpeedChanged(SpeedChoice value)
    {
        if (_live is not null) _live.Speed = value.Speed;
        OnPropertyChanged(nameof(SpeedExponent));
        OnPropertyChanged(nameof(SpeedLabel));
    }

    /// <summary>The slowest speed the slider reaches, as a power of ten: 10 µs of the circuit a second.</summary>
    public const double SlowestExponent = -5;

    /// <summary>
    /// The speed as a power of ten, for the slider: 0 is real time, −3 a thousandth. The slider's steps are even to the
    /// eye whatever the range, and it stops at the round speeds (a tenth, a hundredth, …) when it comes close to one.
    /// </summary>
    public double SpeedExponent
    {
        get => Speed is null ? 0 : Math.Log10(Speed.Speed);
        set
        {
            var exponent = Math.Clamp(value, SlowestExponent, 0);
            if (Math.Abs(exponent - Math.Round(exponent)) < 0.04) exponent = Math.Round(exponent);
            if (Speed is not null && Math.Abs(exponent - Math.Log10(Speed.Speed)) < 1e-6) return;
            var speed = Math.Pow(10, exponent);
            Speed = Speeds.FirstOrDefault(s => Math.Abs(s.Speed - speed) < speed * 1e-6) ?? new SpeedChoice(LabelFor(speed), speed);
        }
    }

    /// <summary>"Real time", "1/250 speed": what the slider is set to.</summary>
    public string SpeedLabel => Speed?.Label ?? "";

    // 1/250, 1/3 200: two digits are plenty for a slider.
    private static string LabelFor(double speed)
    {
        if (speed >= 0.999) return "Real time";
        var slower = 1 / speed;
        var step = Math.Pow(10, Math.Floor(Math.Log10(slower)) - 1);
        var rounded = Math.Round(slower / step) * step;
        return FormattableString.Invariant($"1/{rounded:#,0.#} speed").Replace(',', '\u2009');
    }

    partial void OnIsPausedChanged(bool value)
    {
        if (_live is not null) _live.IsPaused = value;
    }

    partial void OnIsRunningChanged(bool value)
    {
        // A run starts running: a pause left on from the last one would look like a simulation that does not start.
        if (value) IsPaused = false;
        if (value) Start();
        else Stop();
    }

    /// <summary>What the running circuit's netlist had to guess or leave out (an unknown model, an unreadable value).</summary>
    [ObservableProperty]
    public partial string? Warning { get; private set; }

    [RelayCommand]
    private void Restart()
    {
        if (!IsRunning) IsRunning = true;
        else Start();
    }

    private bool _warned;

    [RelayCommand]
    private void ToggleRunning() => IsRunning = !IsRunning;

    private void Start()
    {
        Stop();
        Error = null;
        Speed ??= Speeds[2];
        _running = _editor.Project;
        foreach (var c in _running.Schematic.Components)
        {
            if (InputDevice.Of(_running, c) is not { } device) continue;
            // A button is never left held, and an edit may have left a control fewer positions.
            _positions[c.Id] = device.Kind != InputKind.Button && _positions.TryGetValue(c.Id, out var left) ? device.Snap(left) : device.Start;
        }
        // A probe whose net is gone (renamed, rewired, deleted) would draw nothing for ever: take it off.
        var nets = CheeseBoard.Core.Connectivity.SchematicNetlist.Compute(_running).Nets.Select(n => n.Name).ToHashSet(StringComparer.Ordinal);
        foreach (var gone in Probes.Where(p => !nets.Contains(p.Net)).ToList()) Probes.Remove(gone);
        _editor.ProbedNets = [.. Probes.Select(p => (p.Net, p.Index))];
        _live = new LiveSimulation(_running, Speed.Speed, positions: _positions, signals: _signals) { IsPaused = IsPaused };
        ConfigureScope();
        (_warned, Warning) = (false, null);
        Status = "Starting";
    }

    private void Stop()
    {
        _live?.Dispose();
        _live = null;
        _running = null;
        Controls.Clear();
        Signals.Clear();
        OnPropertyChanged(nameof(HasControls));
        _editor.Frame = null;
        if (Error is null) Status = "";
    }

    /// <summary>Called by the window's timer: shows the newest frame, restarts after edits, reports a failure.</summary>
    public void Poll()
    {
        if (_live is null) return;
        if (!ReferenceEquals(_running, _editor.Project) && !TakeOver(_editor.Project))
        {
            // Wait until the edits pause (a drag makes many), then restart from the new circuit.
            if (_changedAt == 0) _changedAt = Stopwatch.GetTimestamp();
            if (Stopwatch.GetElapsedTime(_changedAt) >= RestartDelay)
            {
                _changedAt = 0;
                Start();
            }
            return;
        }
        if (_live.Error is { } error)
        {
            Error = error;
            Status = "Stopped: " + error;
            IsRunning = false;
            return;
        }
        if (_live.Latest is not { } frame) return;
        if (!_warned && !_live.Warnings.IsEmpty)
        {
            _warned = true;
            Warning = _live.Warnings.Length == 1
                ? $"Simulating with a guess: {_live.Warnings[0]}"
                : $"Simulating with {_live.Warnings.Length} guesses; the first: {_live.Warnings[0]}";
        }
        if (Controls.Count + Signals.Count == 0) FillControls();
        _editor.Frame = frame;
        if (Probes.Count > 0 && !IsPaused) Trace = _live.Scope.Snapshot(Timebase.Window);
        Status = frame.WarmingUp
            ? "Warming up"
            : $"t = {ValueText.Format(frame.Time, Unit.Second)}" + (IsPaused ? " · paused" : frame.Rate < Speed.Speed * 0.7 ? $" · slower than {Speed.Label}: the circuit is heavy" : "");
    }

    /// <summary>Where the controls were last left while running (empty before the first run: the file's positions hold).</summary>
    public ImmutableDictionary<ComponentId, double> Positions => _positions.ToImmutableDictionary();

    /// <summary>The circuit with its signal sources playing what they were last set to while running, for Listen.</summary>
    public ImmutableDictionary<ComponentId, SignalSpec> SignalSettings => _signals.ToImmutableDictionary();

    private void FillControls()
    {
        foreach (var c in _running!.Schematic.Components.OrderBy(c => c.Designator, DesignatorComparer.Instance))
        {
            if (InputDevice.Of(_running, c) is { } device)
            {
                var label = c.Value.Length > 0 ? $"{c.Designator} ({c.Value})" : c.Designator;
                Controls.Add(new ControlItem(c.Id, label, device, _positions.GetValueOrDefault(c.Id, device.Start), item =>
                {
                    _positions[item.Component] = item.Position;
                    _live?.SetPosition(item.Component, item.Position);
                }));
            }
            else if (_running.SpiceOf(c)?.Kind == SpiceKind.SignalSource)
            {
                Signals.Add(new SignalItem(c.Id, c.Designator, _signals.GetValueOrDefault(c.Id, SpecOf(c)), item =>
                {
                    _signals[item.Component] = item.Spec;
                    _live?.SetSignal(item.Component, item.Spec);
                }));
            }
        }
        OnPropertyChanged(nameof(HasControls));
    }

    private static SignalSpec SpecOf(SchematicComponent c) => SignalSpec.TryParse(c.Value, out var spec) ? spec : SignalSpec.Default;

    LiveControl? ILiveControls.Find(ComponentId component) =>
        Controls.FirstOrDefault(c => c.Component == component) is { } item ? new(item.Position, item.Device, item.Readout)
        : Signals.FirstOrDefault(c => c.Component == component) is { } signal ? new(signal.Level, null, signal.Spec.ToText())
        : null;

    void ILiveControls.Operate(ComponentId component, double position)
    {
        if (Controls.FirstOrDefault(c => c.Component == component) is { } item) item.Position = position;
        else if (Signals.FirstOrDefault(c => c.Component == component) is { } signal) signal.Level = position;
    }

    void ILiveControls.Tune(ComponentId component, double delta)
    {
        if (Signals.FirstOrDefault(c => c.Component == component) is { } signal) signal.Pitch += delta;
    }

    /// <summary>
    /// Writes the controls' positions (the <c>position</c> property) and the signal sources' settings (their values)
    /// into the file, as one edit: the next run, the SPICE export and the netlist start from them. The running
    /// simulation goes on undisturbed. A button has no position to keep.
    /// </summary>
    [RelayCommand]
    public void SavePositions()
    {
        if (_running is null) return;
        var edits = new List<Edit>();
        foreach (var item in Controls.Where(c => !c.IsButton))
        {
            if (_running.Schematic.Find(item.Component) is not { } c) continue;
            var text = item.Device.PositionText(item.Position);
            if (c.Properties.GetValueOrDefault("position") != text) edits.Add(SchematicEdits.SetProperty(c.Id, "position", text));
        }
        foreach (var item in Signals)
        {
            if (_running.Schematic.Find(item.Component) is { } c && SpecOf(c) != item.Spec) edits.Add(SchematicEdits.SetValue(c.Id, item.Spec.ToText()));
        }
        if (edits.Count > 0) _editor.Do(SchematicEditor.Combine("Save control positions", [.. edits]));
    }

    /// <summary>
    /// Takes over an edit that leaves the circuit as it is: a layout, a saved position, or what a signal source plays,
    /// which the running simulation changes to. False if the circuit changed and must be simulated anew.
    /// </summary>
    private bool TakeOver(Project project)
    {
        var (before, after) = (_running!, project);
        if (before.Library != after.Library || before.Schematic.Wires != after.Schematic.Wires || before.Schematic.Labels != after.Schematic.Labels
            || before.Schematic.Ports != after.Schematic.Ports || before.Schematic.Components.Length != after.Schematic.Components.Length)
        {
            return false;
        }

        var signals = new List<SchematicComponent>();
        for (var i = 0; i < before.Schematic.Components.Length; ++i)
        {
            var (a, b) = (before.Schematic.Components[i], after.Schematic.Components[i]);
            if (ReferenceEquals(a, b)) continue;
            if (a.Id != b.Id || a.Designator != b.Designator || a.PartId != b.PartId || a.Placement != b.Placement) return false;
            if (!a.Properties.Remove("position").SequenceEqual(b.Properties.Remove("position"))) return false;
            if (a.Value == b.Value) continue;
            if (before.SpiceOf(a)?.Kind != SpiceKind.SignalSource) return false;
            signals.Add(b);
        }
        _running = after;
        foreach (var c in signals)
        {
            if (Signals.FirstOrDefault(s => s.Component == c.Id) is { } item)
            {
                item.Spec = SpecOf(c);
            }
            else
            {
                _live?.SetSignal(c.Id, SpecOf(c));
            }
            // The file says it now: an undo must not find the old setting still in force.
            _signals.Remove(c.Id);
        }
        return true;
    }

    public void Dispose() => Stop();
}
