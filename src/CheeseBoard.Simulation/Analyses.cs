using System.Collections.Immutable;
using System.Globalization;
using System.Numerics;
using CheeseBoard.Core.Connectivity;
using CheeseBoard.Core.Documents;
using CheeseBoard.Core.Library;
using CheeseBoard.Core.Values;
using CheeseBoard.Formats;

namespace CheeseBoard.Simulation;

/// <summary>A net's answer to a small signal at each frequency: its voltage for 1 V at the source.</summary>
/// <param name="Label">What tells it from the others of a family ("25 %", "10 kΩ"); empty for a single curve.</param>
/// <param name="Frequencies">In hertz, rising, evenly spaced on a logarithmic axis.</param>
/// <param name="Gains">The complex gain at each frequency.</param>
public sealed record FrequencyCurve(string Label, ImmutableArray<double> Frequencies, ImmutableArray<Complex> Gains)
{
    /// <summary>The gain in decibels; a dead net shows as −200 dB rather than minus infinity.</summary>
    public double Decibels(int i) => 20 * Math.Log10(Math.Max(Gains[i].Magnitude, 1e-10));

    /// <summary>The phase in degrees at each frequency, without jumps of 360°.</summary>
    public ImmutableArray<double> Phases()
    {
        var phases = ImmutableArray.CreateBuilder<double>(Gains.Length);
        foreach (var gain in Gains)
        {
            var phase = gain.Phase * 180 / Math.PI;
            if (phases.Count > 0) phase += 360 * Math.Round((phases[^1] - phase) / 360);
            phases.Add(phase);
        }
        return phases.MoveToImmutable();
    }

    /// <summary>Where the gain is highest.</summary>
    public int Peak => Enumerable.Range(0, Gains.Length).MaxBy(i => Gains[i].Magnitude);

    /// <summary>The −3 dB corners below and above the <see cref="Peak"/>; null where the curve does not fall that far.</summary>
    public (double? Low, double? High) Corners()
    {
        var limit = Decibels(Peak) - 20 * Math.Log10(Math.Sqrt(2));
        double? Find(int step)
        {
            for (var i = Peak; i + step >= 0 && i + step < Gains.Length; i += step)
            {
                var (a, b) = (Decibels(i), Decibels(i + step));
                if (b > limit) continue;
                var along = (a - limit) / Math.Max(a - b, 1e-12);
                return Math.Exp(Math.Log(Frequencies[i]) + along * (Math.Log(Frequencies[i + step]) - Math.Log(Frequencies[i])));
            }
            return null;
        }
        return (Find(-1), Find(1));
    }
}

/// <summary>A net's voltage for each steady voltage of a source.</summary>
public sealed record TransferCurve(string Label, ImmutableArray<double> Inputs, ImmutableArray<double> Outputs);

/// <summary>A part at rest: the voltage across it (its first pin to its last), the current into its first pin, its heat.</summary>
public sealed record PartAtRest(ComponentId Component, string Designator, string Value, double Volts, double Amps, double Watts);

/// <summary>The circuit at rest: every net's voltage, and the parts whose currents are known.</summary>
public sealed record OperatingPoint(ImmutableArray<(string Net, double Volts)> Nets, ImmutableArray<PartAtRest> Parts, ImmutableArray<string> Warnings)
{
    /// <summary>Simulated parts whose currents cannot be told, by designator (a tube connected straight to a supply).</summary>
    public ImmutableArray<string> Untold { get; init; } = [];
}

/// <summary>One member of a family of curves: the circuit with a part turned or changed.</summary>
public sealed record Variation(string Label, Project Project);

/// <summary>
/// The analyses that are not a run in time: the operating point, the frequency response (small signals round it) and the
/// DC sweep of a source. Each takes the circuit as the SPICE export writes it, like the live simulation.
/// </summary>
public static class Analyses
{
    /// <summary>The circuit with its controls and signal sources set to something else than the file says.</summary>
    public static Project Operated(Project project, IReadOnlyDictionary<ComponentId, double>? positions, IReadOnlyDictionary<ComponentId, SignalSpec>? signals = null) =>
        project with
        {
            Schematic = project.Schematic with
            {
                Components =
                [
                    .. project.Schematic.Components.Select(c =>
                        signals is not null && signals.TryGetValue(c.Id, out var signal) ? c with { Value = signal.ToText() }
                        : positions is not null && positions.TryGetValue(c.Id, out var position) && InputDevice.Of(project, c) is { Kind: not InputKind.Button } device
                            ? c with { Properties = c.Properties.SetItem("position", device.PositionText(position)) }
                            : c),
                ],
            },
        };

    /// <summary>The components a signal can come from, in designator order.</summary>
    public static ImmutableArray<SchematicComponent> Sources(Project project) => [.. Ordered(project).Where(c => project.SpiceOf(c)?.Kind == SpiceKind.SignalSource)];

    /// <summary>The parts <see cref="Vary"/> can make a family of: input devices, resistors, capacitors, inductors.</summary>
    public static ImmutableArray<SchematicComponent> Variable(Project project) =>
        [.. Ordered(project).Where(c => InputDevice.Of(project, c) is { Kind: not InputKind.Button } || UnitOf(project, c) is not null)];

    private static IEnumerable<SchematicComponent> Ordered(Project project) => project.Schematic.Components.OrderBy(c => c.Designator, DesignatorComparer.Instance);

    private static Unit? UnitOf(Project project, SchematicComponent c) => project.SpiceOf(c)?.Kind switch
    {
        SpiceKind.Resistor => Unit.Ohm,
        SpiceKind.Capacitor => Unit.Farad,
        SpiceKind.Inductor => Unit.Henry,
        _ => null,
    };

    /// <summary>
    /// The circuit with one part at several settings: a pot at five points of its turn, a switch in each position, another
    /// part at a quarter, half, once, twice and four times its value.
    /// </summary>
    public static ImmutableArray<Variation> Vary(Project project, ComponentId component)
    {
        if (project.Schematic.Find(component) is not { } c) return [new("", project)];
        if (InputDevice.Of(project, c) is { Kind: not InputKind.Button } device)
        {
            var steps = device.Positions > 1 ? device.Positions : 5;
            return
            [
                .. Enumerable.Range(0, steps).Select(i => i / (steps - 1.0)).Select(position =>
                    new Variation(device.Readout(position), Operated(project, new Dictionary<ComponentId, double> { [component] = position }))),
            ];
        }
        if (UnitOf(project, c) is not { } unit || !ValueText.TryParse(c.Value, unit, out var value)) return [new("", project)];
        return
        [
            .. new[] { 0.25, 0.5, 1, 2, 4 }.Select(factor => ValueText.Format(value * factor, unit)).Select(text => new Variation(text, project with
            {
                Schematic = project.Schematic with { Components = [.. project.Schematic.Components.Select(x => x.Id == component ? x with { Value = text } : x)] },
            })),
        ];
    }

    /// <summary>A net's frequency response from a signal source, the other sources at rest.</summary>
    /// <exception cref="SimulationException">The circuit cannot be simulated, or the net is not part of it.</exception>
    public static FrequencyCurve Response(Project project, ComponentId source, string net, double from = 10, double to = 100e3, int perDecade = 30, string label = "", CancellationToken cancel = default)
    {
        if (!(from > 0 && to > from)) throw new ArgumentException("The frequencies must rise from above 0.");
        var component = project.Schematic.Find(source) ?? throw new SimulationException("The source of the signal is gone.");
        using var sim = CircuitSimulation.Start(Quiet(project));
        if (sim.Unknown(net) is not { } unknown) throw new SimulationException($"The net {net} has no voltage: no simulated part connects to it.");
        var equations = sim.Linearise(SpiceNetlistExporter.Prefixed('V', component.Designator));
        var steps = (int)Math.Ceiling(Math.Log10(to / from) * perDecade);
        var (frequencies, gains) = (ImmutableArray.CreateBuilder<double>(steps + 1), ImmutableArray.CreateBuilder<Complex>(steps + 1));
        for (var i = 0; i <= steps; ++i)
        {
            cancel.ThrowIfCancellationRequested();
            var frequency = from * Math.Pow(to / from, (double)i / steps);
            frequencies.Add(frequency);
            gains.Add(unknown < 0 ? Complex.Zero : equations.Solve(frequency)[unknown]);
        }
        return new(label, frequencies.ToImmutable(), gains.ToImmutable());
    }

    /// <summary>A net's steady voltage while a source goes from one voltage to another.</summary>
    /// <exception cref="SimulationException">The circuit cannot be simulated, or the net is not part of it.</exception>
    public static TransferCurve Transfer(Project project, ComponentId source, string net, double from, double to, int points = 101, string label = "", CancellationToken cancel = default)
    {
        if (!(to > from) || points < 2) throw new ArgumentException("The voltages must rise, over two points or more.");
        if (project.Schematic.Find(source) is null) throw new SimulationException("The source to sweep is gone.");
        var (inputs, outputs) = (ImmutableArray.CreateBuilder<double>(points), ImmutableArray.CreateBuilder<double>(points));
        for (var i = 0; i < points; ++i)
        {
            cancel.ThrowIfCancellationRequested();
            // An operating point each: SpiceSharp's own DC sweep crashes on transistors (3.2.3).
            var volts = from + (to - from) * i / (points - 1);
            using var sim = CircuitSimulation.Start(Operated(Quiet(project), null, new Dictionary<ComponentId, SignalSpec> { [source] = new(Waveform.Dc, volts, 1) }));
            var value = sim.Voltage(net);
            if (double.IsNaN(value)) throw new SimulationException($"The net {net} has no voltage: no simulated part connects to it.");
            inputs.Add(volts);
            outputs.Add(value);
        }
        return new(label, inputs.MoveToImmutable(), outputs.MoveToImmutable());
    }

    /// <summary>The circuit at rest: what a multimeter would show with no signal.</summary>
    /// <exception cref="SimulationException">The circuit cannot be simulated.</exception>
    public static OperatingPoint AtRest(Project project)
    {
        using var sim = CircuitSimulation.Start(Quiet(project));
        var netlist = SchematicNetlist.Compute(project);
        var currents = sim.PinCurrents();
        InferCurrents(project, netlist, sim.OpaquePins, currents);
        double At(PinRef pin) => netlist.NetOf(pin) is { } net && sim.Voltage(net.Name) is var v && double.IsFinite(v) ? v : 0;
        var parts = ImmutableArray.CreateBuilder<PartAtRest>();
        foreach (var c in Ordered(project))
        {
            var pins = (project.FindPart(c.PartId)?.Symbol.Pins ?? []).Select(p => new PinRef(c.Id, p.Number)).Where(currents.ContainsKey).Distinct().ToList();
            if (pins.Count < 2) continue;
            // All the currents into the part add up to nothing, so the heat is what they bring in, whatever 0 V is.
            parts.Add(new(c.Id, c.Designator, c.Value, At(pins[0]) - At(pins[^1]), currents[pins[0]], pins.Sum(p => At(p) * currents[p])));
        }
        var untold = project.Schematic.Components.Where(c => parts.All(p => p.Component != c.Id) && sim.OpaquePins.Any(p => p.Component == c.Id)).Select(c => c.Designator);
        return new([.. netlist.Nets.Where(n => n.Name != "GND").Select(n => (n.Name, sim.Voltage(n.Name))).Where(n => double.IsFinite(n.Item2)).OrderBy(n => n.Name, StringComparer.OrdinalIgnoreCase)], parts.ToImmutable(), sim.Warnings) { Untold = [.. untold] };
    }

    // The simulator does not tell the currents inside a tube or an op-amp. Each of its pins takes what its net's other
    // pins leave; the last unknown one, usually on ground or a supply, what the part's own pins leave.
    private static void InferCurrents(Project project, Netlist netlist, ImmutableHashSet<PinRef> opaque, Dictionary<PinRef, double> currents)
    {
        var supplies = project.Schematic.Ports.Select(p => p.Net).Append("GND").ToHashSet(StringComparer.Ordinal);
        foreach (var pins in opaque.GroupBy(p => p.Component))
        {
            var found = new Dictionary<PinRef, double>();
            var missing = new List<PinRef>();
            foreach (var pin in pins)
            {
                var net = netlist.NetOf(pin);
                if (net is null) found[pin] = 0;
                else if (supplies.Contains(net.Name) || net.Pins.Count(opaque.Contains) > 1) missing.Add(pin);
                else found[pin] = -net.Pins.Sum(p => currents.GetValueOrDefault(p));
            }
            if (missing.Count > 1) continue;
            foreach (var pin in missing) found[pin] = -found.Values.Sum();
            foreach (var (pin, amps) in found) currents[pin] = amps;
        }
    }

    // The signal sources rest at their offset: a square wave starts on one of its levels otherwise.
    private static Project Quiet(Project project) => project with
    {
        Schematic = project.Schematic with
        {
            Components =
            [
                .. project.Schematic.Components.Select(c => project.SpiceOf(c)?.Kind == SpiceKind.SignalSource && SignalSpec.TryParse(c.Value, out var s) && s.Waveform != Waveform.Dc
                    ? c with { Value = new SignalSpec(Waveform.Dc, s.Offset, 1).ToText() } : c),
            ],
        },
    };
}
