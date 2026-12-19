using CheeseBoard.Core.Values;
using SpiceSharp.Components;
using SpiceSharp.Entities;
using SpiceSharp.ParameterSets;
using SpiceSharp.Simulations;
using SpiceSharp.Simulations.IntegrationMethods;

namespace CheeseBoard.Simulation;

/// <summary>
/// A signal source whose settings can change while the simulation runs. A new frequency goes on from the phase the wave
/// is at, and a change of level or shape glides over a millisecond: no jump the solver would stumble on, or that would
/// click.
/// </summary>
internal sealed class LiveSignal : ParameterSet<IWaveformDescription>, IWaveformDescription
{
    private const double Glide = 1e-3;

    /// <summary>How long a square wave takes from one level to the other.</summary>
    private const double Edge = 1e-7;

    private IIntegrationMethod? _method;
    private SignalSpec _spec;
    private double _since, _phase, _from;
    private bool _gliding;
    private AudioClip? _clip;
    private double _clipFrom;

    /// <param name="spec">The signal to start with.</param>
    /// <param name="powerOn">Whether the run starts from power-on: a DC level then comes up from 0 like a supply.</param>
    public LiveSignal(SignalSpec spec, bool powerOn)
    {
        _spec = spec;
        _gliding = powerOn && spec.Waveform == Waveform.Dc;
    }

    public SignalSpec Spec
    {
        get => _spec;
        set
        {
            if (value == _spec) return;
            var now = _method?.Time ?? 0;
            _from = At(now);
            (_phase, _since) = (PhaseAt(now), now);
            _gliding = true;
            _spec = value;
        }
    }

    /// <summary>Plays a sound from a moment on instead of the waveform: once, its peak at the amplitude, quiet otherwise.</summary>
    public void Play(AudioClip clip, double from) => (_clip, _clipFrom) = (clip, from);

    // Straight lines between the samples: smooth enough below a few kilohertz, which is what an amplifier is fed.
    private double Sample(AudioClip clip, double time)
    {
        var samples = clip.Samples.Span;
        var at = (time - _clipFrom) * clip.SampleRate;
        if (at < 0 || at >= samples.Length - 1 || clip.IsSilent) return 0;
        var i = (int)at;
        return (samples[i] + (samples[i + 1] - samples[i]) * (at - i)) / clip.Peak;
    }

    /// <summary>The simulation clones its circuit's parameters: the clone must stay this signal, or changing it would do nothing.</summary>
    public override IWaveformDescription Clone() => this;

    public IWaveform Create(IBindingContext context)
    {
        context.TryGetState(out _method);
        return new Instance(this, _method);
    }

    private double PhaseAt(double time) => _spec.Waveform == Waveform.Dc ? _phase : _phase + (time - _since) * _spec.Frequency;

    private double At(double time)
    {
        var value = Wave(time);
        var along = (time - _since) / Glide;
        return _gliding && along < 1 ? _from + (value - _from) * Math.Max(along, 0) : value;
    }

    // The shapes start as the SPICE export's do: a sine at its middle, going up; a square going up; a triangle at the bottom.
    private double Wave(double time)
    {
        var cycle = PhaseAt(time);
        cycle -= Math.Floor(cycle);
        var level = _clip is { } clip ? Sample(clip, time) : _spec.Waveform switch
        {
            Waveform.Sine => Math.Sin(2 * Math.PI * cycle),
            Waveform.Triangle => cycle < 0.5 ? 4 * cycle - 1 : 3 - 4 * cycle,
            Waveform.Square => Square(cycle / _spec.Frequency, 1 / _spec.Frequency),
            _ => 1,
        };
        return _spec.Offset + _spec.Amplitude * level;
    }

    private static double Square(double time, double period)
    {
        var edge = Math.Min(Edge, period / 100);
        var half = period / 2;
        return time < edge ? 2 * time / edge - 1 : time < half ? 1 : time < half + edge ? 1 - 2 * (time - half) / edge : -1;
    }

    // The next corner of the wave after a time: the solver should land on it rather than step across.
    private double? NextCorner(double time)
    {
        if (_clip is not null || _spec.Waveform is not (Waveform.Square or Waveform.Triangle)) return null;
        var period = 1 / _spec.Frequency;
        var edge = _spec.Waveform == Waveform.Square ? Math.Min(Edge, period / 100) : 0;
        var cycle = PhaseAt(time);
        var into = (cycle - Math.Floor(cycle)) * period;
        // A corner the solver has just reached counts as behind.
        var past = into + Math.Max(1e-12, time * 1e-12);
        double[] corners = edge > 0 ? [edge, period / 2, period / 2 + edge, period] : [period / 2, period];
        return time + corners.FirstOrDefault(c => c > past, period + (edge > 0 ? edge : period / 2)) - into;
    }

    private sealed class Instance(LiveSignal signal, IIntegrationMethod? method) : IWaveform
    {
        private double _announced = -1;

        public double Value { get; private set; } = signal.At(0);

        public void Probe() => Value = signal.At(method?.Time ?? 0);

        public void Accept()
        {
            if (method is not IBreakpointMethod { Breakpoints: { } breakpoints }) return;
            // Once each: the solver keeps breakpoints however close they are, and two a rounding error apart leave it no step to take.
            if (signal.NextCorner(method.Time) is not { } corner || Math.Abs(corner - _announced) < 1e-10) return;
            _announced = corner;
            // After a change the corner may come before every breakpoint there is. SpiceSharp (3.2.3, Breakpoints.SetBreakpoint)
            // then takes the gap behind it for zero, until a later breakpoint is set. If none is, because the signal turned
            // into a sine or DC meanwhile, it goes on from the corner in its smallest steps, and one that fails ends the
            // run. With the present as the first breakpoint the corner is the second, and its gap is right.
            if (corner < breakpoints.First) breakpoints.SetBreakpoint(method.Time);
            breakpoints.SetBreakpoint(corner);
        }
    }
}
