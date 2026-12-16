using CheeseBoard.Core.Connectivity;
using CheeseBoard.Core.Documents;
using CheeseBoard.Core.Library;
using CheeseBoard.Core.Values;
using CheeseBoard.Formats;
using SpiceSharp.Components;
using SpiceSharp.Entities;
using SpiceSharp.ParameterSets;
using SpiceSharp.Simulations;

namespace CheeseBoard.Simulation;

/// <summary>What one programmed part of a running circuit does.</summary>
public interface IPartBehaviour
{
    /// <summary>
    /// Called after every step of the simulator: the outputs set here are reached one step later, on a straight line.
    /// </summary>
    /// <param name="time">The simulated time in seconds.</param>
    /// <param name="inputs">The voltage at each pin of the part's symbol, in order; 0 for one not connected.</param>
    /// <param name="outputs">The voltage each output pin drives, in the same order; it keeps what was set before.</param>
    void Advance(double time, ReadOnlySpan<double> inputs, Span<double> outputs);
}

/// <summary>
/// Where programmed parts get their behaviour from. The app sets it to the script host, which also decides whether the
/// part's code may run; without it such parts stay idle.
/// </summary>
public static class PartBehaviours
{
    private static volatile Func<Part, SchematicComponent, (IPartBehaviour? Behaviour, string? Reason)>? _provider;

    /// <summary>Makes the behaviour of a component, or says why it has none.</summary>
    public static Func<Part, SchematicComponent, (IPartBehaviour? Behaviour, string? Reason)>? Provider
    {
        get => _provider;
        set => _provider = value;
    }
}

/// <summary>Runs a programmed part in a circuit: its pins' voltages in, its output sources' voltages out.</summary>
internal sealed class BehaviourDriver
{
    private readonly string _designator;
    private readonly string?[] _nets;
    private readonly Output?[] _outputs;
    private readonly IPartBehaviour? _behaviour;
    private readonly double[] _in, _out;

    private BehaviourDriver(string designator, string?[] nets, Output?[] outputs, IPartBehaviour? behaviour, string? reason)
    {
        (_designator, _nets, _outputs, _behaviour) = (designator, nets, outputs, behaviour);
        (_in, _out) = (new double[nets.Length], new double[nets.Length]);
        Idle = $"{designator} does nothing: {reason ?? "there is nothing to run its script"}";
    }

    public bool IsIdle => _behaviour is null;

    public string Idle { get; }

    public static IReadOnlyList<BehaviourDriver> For(Project project, SpiceSharp.Circuit circuit, double ramp)
    {
        var drivers = new List<BehaviourDriver>();
        Netlist? netlist = null;
        foreach (var c in project.Schematic.Components)
        {
            if (project.FindPart(c.PartId) is not { } part || project.SpiceOf(c)?.Kind != SpiceKind.Behaviour) continue;
            netlist ??= SchematicNetlist.Compute(project);
            var pins = part.Symbol.Pins;
            var outputs = new Output?[pins.Length];
            for (var i = 0; i < pins.Length; ++i)
            {
                if (pins[i].Type != PinType.Output || !circuit.TryGetEntity(SpiceNetlistExporter.BehaviourSource(c.Designator, pins[i].Number), out var entity) || entity is not VoltageSource source) continue;
                source.Parameters.Waveform = outputs[i] = new Output(ramp);
            }
            var (behaviour, reason) = PartBehaviours.Provider?.Invoke(part, c) ?? default;
            drivers.Add(new(c.Designator, [.. pins.Select(p => netlist.NetOf(new(c.Id, p.Number))?.Name)], outputs, behaviour, reason));
        }
        return drivers;
    }

    public void Step(double time, Func<string, double> voltage)
    {
        if (_behaviour is null) return;
        for (var i = 0; i < _nets.Length; ++i) _in[i] = _nets[i] is { } net && voltage(net) is var v && double.IsFinite(v) ? v : 0;
        try
        {
            _behaviour.Advance(time, _in, _out);
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            throw new SimulationException($"{_designator}'s script failed at {ValueText.Format(time, Unit.Second)}: {e.Message}", e);
        }
        for (var i = 0; i < _outputs.Length; ++i)
        {
            if (_outputs[i] is not { } output) continue;
            if (!double.IsFinite(_out[i])) throw new SimulationException($"{_designator}'s script sets an output to {_out[i]} at {ValueText.Format(time, Unit.Second)}");
            output.Go(time, _out[i]);
        }
    }

    /// <summary>A source that goes to a new voltage in a straight line, for the solver to follow.</summary>
    private sealed class Output(double ramp) : ParameterSet<IWaveformDescription>, IWaveformDescription
    {
        private double _from, _to, _since;

        public void Go(double time, double volts) => (_from, _to, _since) = (At(time), volts, time);

        private double At(double time) => _from + ((_to - _from) * Math.Clamp((time - _since) / ramp, 0, 1));

        // The simulation clones its circuit's parameters: the clone must stay this source.
        public override IWaveformDescription Clone() => this;

        public IWaveform Create(IBindingContext context)
        {
            context.TryGetState(out IIntegrationMethod? method);
            return new Instance(this, method);
        }

        private sealed class Instance(Output output, IIntegrationMethod? method) : IWaveform
        {
            public double Value { get; private set; } = output.At(0);

            public void Probe() => Value = output.At(method?.Time ?? 0);

            public void Accept()
            {
            }
        }
    }
}
