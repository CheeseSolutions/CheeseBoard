using System.Collections.Immutable;
using CheeseBoard.Core.Connectivity;
using CheeseBoard.Core.Documents;
using CheeseBoard.Core.Values;

namespace CheeseBoard.Simulation;

/// <summary>A rendered clip and what the netlist had to guess for it.</summary>
public sealed record AudioRender(AudioClip Clip, ImmutableArray<string> Warnings);

/// <summary>A sound to play through a signal source in place of its waveform.</summary>
/// <param name="Source">The signal source: the sound's loudest sample becomes its amplitude.</param>
/// <param name="Clip">The sound; it plays once, from the start of the recording.</param>
public sealed record AudioInput(ComponentId Source, AudioClip Clip);

/// <summary>
/// Simulates a circuit offline, as fast as it goes, and records a net as sound. A circuit too heavy for real time still
/// sounds right: it only takes longer to render.
/// </summary>
public static class AudioRenderer
{
    public const int SampleRate = 48000;

    /// <summary>
    /// Simulated before recording: oscillators start and coupling capacitors settle. Longer than the live simulation's,
    /// as a circuit still finding its bias can be heard (the vibrato sample wobbles far too much in its first second).
    /// </summary>
    public const double WarmUp = 1;

    /// <summary>The corner of the high-pass that takes out the DC and slow drift, in hertz: below hearing.</summary>
    private const double HighPass = 10;

    /// <summary>Filtered but not kept: the last of the warm-up, so the high-pass has forgotten where in a wave it started.</summary>
    private const int PreRoll = SampleRate / 10;

    /// <param name="project">The circuit.</param>
    /// <param name="net">The net to record, by name.</param>
    /// <param name="seconds">How much to record.</param>
    /// <param name="positions">Pot and switch positions (0 to 1); others stay as the file has them.</param>
    /// <param name="progress">Told the fraction done, 0 to 1, on the calling thread.</param>
    /// <param name="signals">What signal sources play, where it is not what the file says.</param>
    /// <param name="input">A sound to play through a signal source, or null for what the sources play themselves.</param>
    /// <param name="cancel">Stops the render.</param>
    /// <exception cref="SimulationException">The circuit cannot be simulated, or the net is not part of it.</exception>
    /// <exception cref="OperationCanceledException">Cancelled.</exception>
    public static AudioRender Render(Project project, string net, double seconds, IReadOnlyDictionary<ComponentId, double>? positions = null,
        Action<double>? progress = null, IReadOnlyDictionary<ComponentId, SignalSpec>? signals = null, AudioInput? input = null, CancellationToken cancel = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(seconds);
        using var sim = CircuitSimulation.Start(project, new SimulationSettings(PowerOn: true));
        foreach (var (id, position) in positions ?? ImmutableDictionary<ComponentId, double>.Empty) sim.SetPosition(id, position);
        foreach (var (id, signal) in signals ?? ImmutableDictionary<ComponentId, SignalSpec>.Empty) sim.SetSignal(id, signal);
        if (input is not null && !sim.Play(input.Source, input.Clip, WarmUp)) throw new SimulationException("The sound has no signal source to play through.");
        if (double.IsNaN(sim.Voltage(net))) throw new SimulationException($"The net {net} has no voltage to listen to: no simulated part connects to it.");

        var total = WarmUp + seconds;
        var settled = WarmUp - (double)PreRoll / SampleRate;
        while (sim.Time < settled)
        {
            cancel.ThrowIfCancellationRequested();
            sim.AdvanceTo(Math.Min(settled, sim.Time + total / 200));
            progress?.Invoke(Math.Min(1, sim.Time / total));
        }

        // The solver picks its own time steps. Each sample is the average over its interval, with straight lines between
        // the solver's points: no jitter from steps that fall beside the sample times, and less aliasing than a point.
        var samples = new float[Math.Max(1, (int)Math.Round(seconds * SampleRate))];
        var start = sim.Time;
        var (time, volts) = (start, sim.Voltage(net));
        var (sampleStart, area) = (start, 0.0);
        var decay = Math.Exp(-2 * Math.PI * HighPass / SampleRate);
        var (last, filtered) = (double.NaN, 0.0);
        for (var i = -PreRoll; i < samples.Length;)
        {
            if (!sim.Step()) throw new SimulationException("The simulation ended early.");
            var (nextTime, nextVolts) = (sim.Time, sim.Voltage(net));
            while (i < samples.Length && start + (double)(i + PreRoll + 1) / SampleRate is var end && end <= nextTime)
            {
                var atEnd = nextTime > time ? volts + (nextVolts - volts) * (end - time) / (nextTime - time) : nextVolts;
                area += (volts + atEnd) / 2 * (end - time);
                var value = area / (end - sampleStart);
                // The filter starts at the first value, so the DC itself never shows.
                filtered = double.IsNaN(last) ? 0 : decay * (filtered + value - last);
                last = value;
                if (i >= 0) samples[i] = (float)filtered;
                ++i;
                (time, volts, sampleStart, area) = (end, atEnd, end, 0);
                if (i % (SampleRate / 50) == 0)
                {
                    cancel.ThrowIfCancellationRequested();
                    progress?.Invoke(Math.Min(1, (end - start + settled) / total));
                }
            }
            area += (volts + nextVolts) / 2 * (nextTime - time);
            (time, volts) = (nextTime, nextVolts);
        }
        return new(new AudioClip(samples, SampleRate), sim.Warnings);
    }

    /// <summary>The nets worth listening to: every net but ground, the named ones first, the supplies last.</summary>
    public static ImmutableArray<string> Nets(Project project)
    {
        var supplies = project.Schematic.Ports.Select(p => p.Net).ToHashSet(StringComparer.Ordinal);
        return
        [
            .. SchematicNetlist.Compute(project).Nets
                .Where(n => n.Name != "GND")
                .OrderBy(n => supplies.Contains(n.Name) ? 2 : n.IsNamed ? 0 : 1)
                .ThenBy(n => n.Name, StringComparer.OrdinalIgnoreCase)
                .Select(n => n.Name),
        ];
    }

    /// <summary>The net to listen to unless told otherwise: one called OUT (or OUTPUT), else the first of <see cref="Nets"/>.</summary>
    public static string? DefaultNet(IReadOnlyList<string> nets) =>
        nets.FirstOrDefault(n => n.Equals("OUT", StringComparison.OrdinalIgnoreCase) || n.Equals("OUTPUT", StringComparison.OrdinalIgnoreCase)) ?? (nets.Count > 0 ? nets[0] : null);
}
