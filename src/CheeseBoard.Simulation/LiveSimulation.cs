using System.Collections.Concurrent;
using System.Collections.Immutable;
using System.Diagnostics;
using CheeseBoard.Core.Connectivity;
using CheeseBoard.Core.Documents;
using CheeseBoard.Core.Values;

namespace CheeseBoard.Simulation;

/// <summary>What the live simulation shows at a moment: published by its thread, read by the UI.</summary>
/// <param name="Time">The simulated time in seconds.</param>
/// <param name="Voltages">Every net's voltage, by net name.</param>
/// <param name="Rate">Simulated seconds per wall second over the last moments (below the speed: it cannot keep up).</param>
/// <param name="WarmingUp">Still in the warm-up after power-on.</param>
public sealed record SimulationFrame(double Time, ImmutableDictionary<string, double> Voltages, double Rate, bool WarmingUp)
{
    public double Voltage(string net) => Voltages.TryGetValue(net, out var v) ? v : double.NaN;

    /// <summary>The wire pieces, for current dots: the same array for every frame of a run.</summary>
    public ImmutableArray<WireSegment> Segments { get; init; } = [];

    /// <summary>The current along each of <see cref="Segments"/>, in amperes, positive from A to B.</summary>
    public ImmutableArray<double> Currents { get; init; } = [];

    /// <summary>The current into each part at each pin, in amperes (a tube's pins are not listed: its model hides them).</summary>
    public IReadOnlyDictionary<PinRef, double> PinCurrents { get; init; } = ImmutableDictionary<PinRef, double>.Empty;
}

/// <summary>
/// A circuit simulated live (Falstad-style) on a thread of its own. It starts from power-on and runs a warm-up as fast
/// as it can, so oscillators start and coupling capacitors settle, then paces simulated time to the wall clock times
/// <see cref="Speed"/>, publishing a <see cref="Latest"/> frame many times a second. Changes to pots, switches and signals are queued
/// and applied between steps. A failure stops it and leaves the reason in <see cref="Error"/>.
/// </summary>
public sealed class LiveSimulation : IDisposable
{
    /// <summary>The longest wall time one tick may compute, so the UI stays fed when the circuit is slow.</summary>
    private static readonly TimeSpan Budget = TimeSpan.FromMilliseconds(40);

    private static readonly TimeSpan Tick = TimeSpan.FromMilliseconds(15);

    private readonly ConcurrentQueue<Action<CircuitSimulation>> _changes = new();
    private readonly CancellationTokenSource _stop = new();
    private readonly Thread _thread;
    private readonly ManualResetEventSlim _running = new(true);
    private volatile SimulationFrame? _latest;
    private volatile string? _error;
    private double _speed;

    /// <param name="project">The circuit.</param>
    /// <param name="speed">Simulated seconds per wall second (1 is real time).</param>
    /// <param name="warmUp">Simulated seconds run as fast as possible after power-on.</param>
    /// <param name="positions">Pot and switch positions to apply from the start.</param>
    /// <param name="settings">The time step.</param>
    /// <param name="signals">What signal sources play from the start, where it is not what the file says.</param>
    public LiveSimulation(Project project, double speed = 0.01, double warmUp = 0.3, IReadOnlyDictionary<ComponentId, double>? positions = null,
        SimulationSettings? settings = null, IReadOnlyDictionary<ComponentId, SignalSpec>? signals = null)
    {
        _speed = speed;
        WarmUp = warmUp;
        var start = (settings ?? SimulationSettings.Default) with { PowerOn = true };
        foreach (var (id, position) in positions ?? new Dictionary<ComponentId, double>()) SetPosition(id, position);
        foreach (var (id, signal) in signals ?? new Dictionary<ComponentId, SignalSpec>()) SetSignal(id, signal);
        _thread = new Thread(() => Run(project, start)) { IsBackground = true, Name = "CheeseBoard simulation" };
        _thread.Start();
    }

    /// <summary>The probed nets' samples, for the scopes (<see cref="ScopeBuffer.Configure"/> picks the nets).</summary>
    public ScopeBuffer Scope { get; } = new();

    /// <summary>The newest frame, or null before the first.</summary>
    public SimulationFrame? Latest => _latest;

    /// <summary>Why the simulation stopped, or null while it runs.</summary>
    public string? Error => _error;

    public double WarmUp { get; }

    /// <summary>The warnings of the netlist (unknown models, unreadable values), once built.</summary>
    public ImmutableArray<string> Warnings { get; private set; } = [];

    /// <summary>The components that <see cref="SetPosition"/> can change, once built.</summary>
    public ImmutableArray<ComponentId> Controllable { get; private set; } = [];

    /// <summary>Simulated seconds per wall second.</summary>
    public double Speed
    {
        get => Volatile.Read(ref _speed);
        set => Volatile.Write(ref _speed, Math.Max(value, 1e-6));
    }

    /// <summary>Whether simulated time moves; paused, the last frame stays.</summary>
    public bool IsPaused
    {
        get => !_running.IsSet;
        set
        {
            if (value) _running.Reset();
            else _running.Set();
        }
    }

    /// <summary>Operates an input device (0 to 1); applied before the next step.</summary>
    public void SetPosition(ComponentId component, double position) => _changes.Enqueue(sim => sim.SetPosition(component, position));

    /// <summary>Changes what a signal source plays; applied before the next step.</summary>
    public void SetSignal(ComponentId component, SignalSpec signal) => _changes.Enqueue(sim => sim.SetSignal(component, signal));

    private void Run(Project project, SimulationSettings settings)
    {
        try
        {
            using var sim = CircuitSimulation.Start(project, settings);
            Warnings = sim.Warnings;
            Controllable = [.. sim.Controllable];
            _wires = new WireCurrentModel(project, sim.OpaquePins);
            ApplyChanges(sim);
            // Warm-up: as fast as possible, publishing now and then so the UI shows progress.
            var clock = Stopwatch.StartNew();
            while (sim.Time < WarmUp && !_stop.IsCancellationRequested)
            {
                sim.AdvanceTo(Math.Min(WarmUp, sim.Time + WarmUp / 20));
                ApplyChanges(sim);
                Publish(sim, sim.Time / Math.Max(clock.Elapsed.TotalSeconds, 1e-9), warmingUp: true);
            }
            var nextSample = sim.Time;
            var wall = Stopwatch.StartNew();
            var (lastWall, lastTime, rate) = (0.0, sim.Time, Speed);
            var target = sim.Time;
            while (!_stop.IsCancellationRequested)
            {
                if (!_running.IsSet)
                {
                    _running.Wait(_stop.Token);
                    wall.Restart();
                    (lastWall, lastTime) = (0, sim.Time);
                    target = sim.Time;
                    continue;
                }
                var now = wall.Elapsed.TotalSeconds;
                target += (now - lastWall) * Speed;
                var tickStart = Stopwatch.GetTimestamp();
                // Step towards the target, but never longer than the budget: behind, simulated time slows instead.
                while (sim.Time < target && Stopwatch.GetElapsedTime(tickStart) < Budget)
                {
                    ApplyChanges(sim);
                    // Stop at each scope sample time: the scopes get evenly spaced samples whatever the pace.
                    var interval = Scope.Interval;
                    if (nextSample < sim.Time - interval) nextSample = sim.Time;
                    sim.AdvanceTo(Math.Min(Math.Min(target, nextSample), sim.Time + Math.Max(settings.MaxStep, (target - sim.Time) / 8)));
                    if (sim.Time >= nextSample)
                    {
                        Scope.Add(sim.Time, sim.Voltage);
                        nextSample += interval;
                    }
                }
                ApplyChanges(sim);
                if (sim.Time < target) target = sim.Time;
                var elapsed = now - lastWall;
                if (elapsed > 0) rate = 0.8 * rate + 0.2 * ((sim.Time - lastTime) / elapsed);
                (lastWall, lastTime) = (now, sim.Time);
                Publish(sim, rate, warmingUp: false);
                var rest = Tick - Stopwatch.GetElapsedTime(tickStart);
                if (rest > TimeSpan.Zero) _stop.Token.WaitHandle.WaitOne(rest);
            }
        }
        catch (OperationCanceledException)
        {
            // Stopped while paused.
        }
        catch (SimulationException e)
        {
            _error = e.Message;
        }
    }

    private void ApplyChanges(CircuitSimulation sim)
    {
        while (_changes.TryDequeue(out var change)) change(sim);
    }

    private WireCurrentModel? _wires;

    private void Publish(CircuitSimulation sim, double rate, bool warmingUp)
    {
        var pins = sim.PinCurrents();
        _latest = new SimulationFrame(sim.Time, sim.Voltages(), rate, warmingUp)
        {
            Segments = _wires?.Segments ?? [],
            Currents = _wires is null ? [] : [.. _wires.Solve(pins)],
            PinCurrents = pins,
        };
    }

    /// <summary>Stops the thread and waits for it.</summary>
    public void Dispose()
    {
        _stop.Cancel();
        _running.Set();
        _thread.Join();
        _stop.Dispose();
        _running.Dispose();
    }
}
