using System.Collections.Immutable;
using System.Globalization;
using CheeseBoard.Core.Documents;
using CheeseBoard.Core.Library;
using CheeseBoard.Core.Values;
using CheeseBoard.Formats;
using SpiceSharp.Behaviors;
using SpiceSharp.Components;
using SpiceSharp.Entities;
using SpiceSharp.Simulations;
using SpiceSharpParser;
using SpiceSharpParser.Common;

namespace CheeseBoard.Simulation;

/// <summary>How a simulation starts and steps.</summary>
/// <param name="MaxStep">The longest time step in seconds: 10–20 µs keeps 1 kHz detail and runs faster than real time.</param>
/// <param name="PowerOn">
/// Start as if just switched on, every capacitor empty, instead of at the settled operating point. Oscillators need it:
/// from an exact operating point there is no disturbance for them to grow from.
/// </param>
public sealed record SimulationSettings(double MaxStep = 10e-6, bool PowerOn = false)
{
    public static SimulationSettings Default { get; } = new();
}

/// <summary>A simulation that could not be built or could not go on (no convergence).</summary>
public sealed class SimulationException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>
/// An endless transient simulation of a project's schematic (SpiceSharp): <see cref="AdvanceTo"/> runs it forward,
/// <see cref="Voltage"/> reads a net, <see cref="SetPosition"/> operates an input device while it runs. The
/// circuit is the SPICE export (<see cref="SpiceNetlistExporter"/>), so the simulator and the exported netlist use the
/// same models. Not thread-safe: one thread owns it (the live loop).
/// </summary>
public sealed class CircuitSimulation : IDisposable
{
    /// <summary>How long the supplies take to come up at power-on, in seconds.</summary>
    private const double SupplyRise = 1e-3;

    private readonly Transient _transient;
    private readonly IEnumerator<int> _run;
    private readonly ImmutableDictionary<string, string> _nodes;
    private readonly Dictionary<string, int> _index = new(StringComparer.Ordinal);
    private readonly Dictionary<ComponentId, Control> _controls;
    private readonly Dictionary<ComponentId, LiveSignal> _signals;
    private readonly SpiceSharp.Circuit _circuit;
    private readonly ImmutableDictionary<string, ElementPins> _elements;
    private List<(ImmutableArray<PinRef> Pins, Func<double>[] Read, CurrentKind Kind)>? _currents;
    private IBiasingSimulationState? _state;
    private readonly IReadOnlyList<BehaviourDriver> _behaviours;
    private bool _ended;

    private CircuitSimulation(Transient transient, SpiceSharp.Circuit circuit, ImmutableDictionary<string, string> nodes,
        Dictionary<ComponentId, Control> controls, Dictionary<ComponentId, LiveSignal> signals, SpiceNetlist netlist, IReadOnlyList<BehaviourDriver> behaviours)
    {
        _behaviours = behaviours;
        _signals = signals;
        _elements = netlist.Elements;
        OpaquePins = netlist.OpaquePins;
        var warnings = netlist.Warnings.AddRange(behaviours.Where(b => b.IsIdle).Select(b => b.Idle));
        _transient = transient;
        _circuit = circuit;
        _nodes = nodes;
        _controls = controls;
        Warnings = warnings;
        // The parser attaches the device models and the temperature in the events before the setup and the temperature
        // pass, raised only for the stages the run reports; the caller sees the time points alone.
        const int stages = Transient.BeforeSetup | Transient.BeforeTemperature | Transient.ExportTransient;
        _run = ((ISimulationWithEvents)transient).InvokeEvents(transient.Run(circuit, stages)).Where(code => code == Transient.ExportTransient).GetEnumerator();
    }

    /// <summary>Builds the circuit and solves its operating point (time 0).</summary>
    /// <exception cref="SimulationException">The circuit cannot be simulated, or has no operating point.</exception>
    public static CircuitSimulation Start(Project project, SimulationSettings? settings = null)
    {
        settings ??= SimulationSettings.Default;
        var step = settings.MaxStep.ToString("R", CultureInfo.InvariantCulture);
        // Endless: a stop time no one reaches; the run is pulled point by point.
        var netlist = SpiceNetlistExporter.Write(project, $".tran {step} 1e9 0 {step}" + (settings.PowerOn ? " uic" : ""), settings.PowerOn ? SupplyRise : 0, tieIslands: true);
        var model = Read(netlist);
        var transient = model.Simulations.OfType<Transient>().Single();
        var signals = LiveSignals(project, model.Circuit, settings.PowerOn);
        var simulation = new CircuitSimulation(transient, model.Circuit, netlist.Nodes, Controls(project), signals, netlist, BehaviourDriver.For(project, model.Circuit, settings.MaxStep));
        simulation.Pull();
        return simulation;
    }

    /// <summary>A netlist as SpiceSharp's circuit and simulations.</summary>
    internal static (SpiceSharp.Circuit Circuit, IReadOnlyList<ISimulation> Simulations) Read(SpiceNetlist netlist)
    {
        if (!netlist.Nodes.ContainsKey("GND")) throw new SimulationException("The circuit has no ground (GND) to measure from.");
        var parser = new SpiceNetlistParser();
        parser.Settings.Lexing.HasTitle = true;
        var parsed = parser.ParseNetlist(netlist.Text);
        if (parsed.ValidationResult.HasError) throw new SimulationException(Problems(parsed.ValidationResult));
        var model = new SpiceSharpReader().Read(parsed.FinalModel);
        if (model.ValidationResult.HasError) throw new SimulationException(Problems(model.ValidationResult));
        return (model.Circuit, [.. model.Simulations]);
    }

    private static string Problems(IEnumerable<SpiceSharpParser.Common.Validation.ValidationEntry> entries) =>
        "The circuit could not be simulated: " + string.Join("; ", entries.Where(e => e.Level == SpiceSharpParser.Common.Validation.ValidationEntryLevel.Error).Select(e => e.Message));

    /// <summary>What the export guessed or left out (unknown models, unreadable values).</summary>
    public ImmutableArray<string> Warnings { get; }

    /// <summary>The simulated time in seconds.</summary>
    public double Time => _transient.Time;

    /// <summary>Runs until the simulated time reaches <paramref name="time"/> (a little past it: the last step is whole).</summary>
    /// <exception cref="SimulationException">The simulator could not find a solution.</exception>
    public void AdvanceTo(double time)
    {
        while (!_ended && _transient.Time < time) Pull();
    }

    /// <summary>Runs one step of the simulator's own choosing (at most <see cref="SimulationSettings.MaxStep"/>); false once it ended.</summary>
    /// <exception cref="SimulationException">The simulator could not find a solution.</exception>
    public bool Step()
    {
        if (!_ended) Pull();
        return !_ended;
    }

    private void Pull()
    {
        try
        {
            if (!_run.MoveNext()) _ended = true;
            _state ??= _transient.GetState<IBiasingSimulationState>();
            foreach (var behaviour in _behaviours) behaviour.Step(Time, Voltage);
        }
        catch (Exception e) when (e is not SimulationException and not OutOfMemoryException)
        {
            _ended = true;
            throw new SimulationException($"The simulation stopped at {ValueText.Format(Time, Unit.None)}s: {e.Message}", e);
        }
    }

    /// <summary>A net's voltage to ground, by net name; NaN for a net the circuit does not have.</summary>
    public double Voltage(string net)
    {
        if (_state is null) return double.NaN;
        if (!_index.TryGetValue(net, out var i))
        {
            i = -1;
            if (_nodes.TryGetValue(net, out var node))
            {
                i = node == "0" ? 0 : Index(node);
            }
            _index[net] = i;
        }
        return i switch
        {
            0 => 0,
            < 0 => double.NaN,
            _ => _state.Solution[i],
        };
    }

    // The solution index of a node. A net that reaches only parts the simulator leaves out (a jack) has no node.
    private int Index(string node)
    {
        try
        {
            var variable = _state!.GetSharedVariable(node.ToLowerInvariant());
            return _state.Map.Contains(variable) ? _state.Map[variable] : -1;
        }
        catch (ArgumentException)
        {
            return -1;
        }
    }

    /// <summary>
    /// The circuit's equations for small signals round its operating point: conductances and capacitances, so that
    /// (G + jωC)·x = b, where b drives the source with 1 V. For a simulation just started, not from power-on, its signals
    /// steady; it is of no use afterwards. SpiceSharp's own AC analysis crashes on transistors and on the tubes' behavioural
    /// sources (3.2.3), while its solver for time runs holds the same numbers: the conductances at the operating point, and
    /// with a time step every capacitance times the step's slope on top.
    /// </summary>
    internal SmallSignals Linearise(string source)
    {
        var time = _transient.GetState<IIntegrationMethod>();
        var size = _state!.Solution.Length;
        var solution = new double[size + 1];
        for (var i = 1; i <= size; ++i) solution[i] = _state.Solution[i];
        var loads = _transient.EntityBehaviors.SelectMany(b => b.OfType<IBiasingBehavior>()).ToList();
        double[] Matrix()
        {
            // At exactly the operating point both times: what differs is the capacitances, not the rounding of a step.
            for (var i = 1; i <= size; ++i) _state.Solution[i] = solution[i];
            _state.Solver.Reset();
            foreach (var behavior in loads) behavior.Load();
            var matrix = new double[size * size];
            for (var row = 1; row <= size; ++row)
            {
                for (var column = 1; column <= size; ++column) matrix[(row - 1) * size + column - 1] = _state.Solver.FindElement(new SpiceSharp.Algebra.MatrixLocation(row, column))?.Value ?? 0;
            }
            return matrix;
        }
        var conductances = Matrix();
        if (!Step()) throw new SimulationException("The simulation ended early.");
        var slope = time.Slope;
        var capacitances = Matrix();
        for (var i = 0; i < capacitances.Length; ++i) capacitances[i] = (capacitances[i] - conductances[i]) / slope;
        if (!_transient.EntityBehaviors.TryGetBehaviors(source, out var driven) || !driven.TryGetValue<IBranchedBehavior<double>>(out var branched))
        {
            throw new SimulationException("The source of the signal is gone.");
        }
        return new(size, conductances, capacitances, _state.Map[branched.Branch] - 1);
    }

    /// <summary>The place of a net in <see cref="Linearise"/>'s equations: −1 for ground, null for one the circuit does not have.</summary>
    internal int? Unknown(string net)
    {
        if (double.IsNaN(Voltage(net))) return null;
        return _index[net] - 1;
    }

    /// <summary>Every net's voltage now, by net name.</summary>
    public ImmutableDictionary<string, double> Voltages() => _nodes.Keys.ToImmutableDictionary(n => n, Voltage);

    /// <summary>Pins whose current the simulator cannot tell (a tube's): the rest of their net's current goes there.</summary>
    public ImmutableHashSet<PinRef> OpaquePins { get; }

    /// <summary>
    /// The current into each component at each pin, in amperes (positive into the part), for every simulated part but
    /// subcircuits (<see cref="OpaquePins"/>). Pins of parts the simulator leaves out carry nothing and are not listed.
    /// </summary>
    public Dictionary<PinRef, double> PinCurrents()
    {
        var result = new Dictionary<PinRef, double>();
        if (_state is null) return result;
        _currents ??= CurrentReaders();
        foreach (var (pins, read, kind) in _currents)
        {
            var a = read[0]();
            switch (kind)
            {
                case CurrentKind.TwoTerminal:
                    Add(pins[0], a);
                    Add(pins[1], -a);
                    break;
                case CurrentKind.Mosfet:
                    Add(pins[0], a);
                    Add(pins[2], -a);
                    break;
                default:
                    var b = read[1]();
                    Add(pins[0], a);
                    Add(pins[1], b);
                    Add(pins[2], -a - b);
                    break;
            }
        }
        return result;

        void Add(PinRef pin, double amps)
        {
            if (double.IsFinite(amps)) result[pin] = result.GetValueOrDefault(pin) + amps;
        }
    }

    private List<(ImmutableArray<PinRef>, Func<double>[], CurrentKind)> CurrentReaders()
    {
        var readers = new List<(ImmutableArray<PinRef>, Func<double>[], CurrentKind)>();
        foreach (var (name, element) in _elements)
        {
            if (!_transient.EntityBehaviors.TryGetBehaviors(name, out var behaviors)) continue;
            string[] properties = element.Kind switch
            {
                CurrentKind.Bjt => ["ic", "ib"],
                CurrentKind.Jfet => ["id", "ig"],
                CurrentKind.Mosfet => ["id"],
                _ => ["i"],
            };
            try
            {
                readers.Add((element.Pins, [.. properties.Select(behaviors.CreatePropertyGetter<double>)], element.Kind));
            }
            catch (Exception e) when (e is ArgumentException or InvalidOperationException or KeyNotFoundException)
            {
                // A device without that property: its pins read as opaque would be wrong, as zero is; leave it out.
            }
        }
        return readers;
    }

    /// <summary>The components <see cref="SetPosition"/> can change: every <see cref="InputDevice"/>.</summary>
    public IReadOnlyCollection<ComponentId> Controllable => _controls.Keys;

    /// <summary>Operates an input device while the simulation runs: 0 to 1, as <see cref="InputDevice"/> has it.</summary>
    /// <returns>False if the component is not an input device of this circuit.</returns>
    public bool SetPosition(ComponentId component, double position)
    {
        if (!_controls.TryGetValue(component, out var control)) return false;
        foreach (var r in control.Device.At(position)) SetResistance(control.Name + r.Suffix, r.Ohms);
        return true;
    }

    /// <summary>Changes what a signal source plays while the simulation runs.</summary>
    /// <returns>False if the component is not a signal source of this circuit.</returns>
    public bool SetSignal(ComponentId component, SignalSpec signal)
    {
        if (!_signals.TryGetValue(component, out var live)) return false;
        live.Spec = signal;
        return true;
    }

    /// <summary>
    /// Plays a sound once through a signal source from a moment on, its loudest sample at the source's amplitude and
    /// round its offset; the source is quiet before and after.
    /// </summary>
    /// <returns>False if the component is not a signal source of this circuit.</returns>
    public bool Play(ComponentId component, AudioClip clip, double from)
    {
        if (!_signals.TryGetValue(component, out var live)) return false;
        live.Play(clip, from);
        return true;
    }

    // The netlist's SIN and PULSE sources become ones that can change.
    private static Dictionary<ComponentId, LiveSignal> LiveSignals(Project project, SpiceSharp.Circuit circuit, bool powerOn)
    {
        var signals = new Dictionary<ComponentId, LiveSignal>();
        foreach (var c in project.Schematic.Components)
        {
            if (project.SpiceOf(c)?.Kind != SpiceKind.SignalSource) continue;
            if (!circuit.TryGetEntity(SpiceNetlistExporter.Prefixed('V', c.Designator), out var entity) || entity is not VoltageSource source) continue;
            var spec = SignalSpec.TryParse(c.Value, out var s) ? s : SignalSpec.Default;
            source.Parameters.Waveform = signals[c.Id] = new LiveSignal(spec, powerOn);
        }
        return signals;
    }

    private void SetResistance(string element, double resistance)
    {
        if (!_transient.EntityBehaviors.TryGetBehaviors(element, out var behaviors)) return;
        // The running behaviours have their own copy of the parameters (the reader clones entities per simulation): set
        // it there, and on the entity for a restart. Resistors precompute their conductance: recompute it.
        behaviors.SetParameter("resistance", resistance);
        if (_circuit.TryGetEntity(element, out var entity)) entity.SetParameter("resistance", resistance);
        if (behaviors.TryGetValue<ITemperatureBehavior>(out var temperature)) temperature.Temperature();
    }

    public void Dispose() => _run.Dispose();

    /// <summary>An input device, and the SPICE name its resistors start with.</summary>
    private sealed record Control(string Name, InputDevice Device);

    private static Dictionary<ComponentId, Control> Controls(Project project)
    {
        var controls = new Dictionary<ComponentId, Control>();
        foreach (var c in project.Schematic.Components)
        {
            if (InputDevice.Of(project, c) is { } device) controls[c.Id] = new(SpiceNetlistExporter.Prefixed('R', c.Designator), device);
        }
        return controls;
    }
}
