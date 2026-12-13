using System.Collections.Immutable;

namespace CheeseBoard.Simulation;

/// <summary>Probed nets' samples over a stretch of time, for a scope to draw.</summary>
/// <param name="Probes">The nets, in the order of <see cref="Values"/>.</param>
/// <param name="Times">The sample times, oldest first.</param>
/// <param name="Values">Per probe, a value for each time (NaN for a net the circuit does not have).</param>
public sealed record ScopeTrace(ImmutableArray<string> Probes, double[] Times, double[][] Values)
{
    public static ScopeTrace Empty { get; } = new([], [], []);
}

/// <summary>
/// A ring buffer of probe samples, written by the simulation thread and copied out by the UI. Setting the probes or
/// the interval clears it.
/// </summary>
public sealed class ScopeBuffer(int capacity = 4096)
{
    private readonly Lock _lock = new();
    private readonly double[] _times = new double[capacity];
    private double[][] _values = [];
    private ImmutableArray<string> _probes = [];
    private int _start;
    private int _count;
    private double _interval = 10e-6;

    public int Capacity { get; } = capacity;

    /// <summary>The nets sampled.</summary>
    public ImmutableArray<string> Probes
    {
        get
        {
            lock (_lock) return _probes;
        }
    }

    /// <summary>Simulated seconds between samples; the buffer spans <see cref="Capacity"/> of them.</summary>
    public double Interval
    {
        get
        {
            lock (_lock) return _interval;
        }
    }

    /// <summary>Samples these nets from now on, every <paramref name="interval"/> simulated seconds.</summary>
    public void Configure(IEnumerable<string> probes, double interval)
    {
        lock (_lock)
        {
            _probes = [.. probes];
            _interval = interval;
            _values = [.. _probes.Select(_ => new double[Capacity])];
            (_start, _count) = (0, 0);
        }
    }

    public void Clear()
    {
        lock (_lock) (_start, _count) = (0, 0);
    }

    /// <summary>Adds a sample: the time and a value per probe, read by <paramref name="read"/>.</summary>
    internal void Add(double time, Func<string, double> read)
    {
        lock (_lock)
        {
            if (_probes.IsEmpty) return;
            var i = (_start + _count) % Capacity;
            _times[i] = time;
            for (var p = 0; p < _probes.Length; ++p) _values[p][i] = read(_probes[p]);
            if (_count < Capacity) ++_count;
            else _start = (_start + 1) % Capacity;
        }
    }

    /// <summary>The samples of the last <paramref name="window"/> simulated seconds.</summary>
    public ScopeTrace Snapshot(double window)
    {
        lock (_lock)
        {
            if (_count == 0 || _probes.IsEmpty) return new(_probes, [], [.. _probes.Select(_ => Array.Empty<double>())]);
            var last = _times[(_start + _count - 1) % Capacity];
            var skip = 0;
            while (skip < _count - 1 && _times[(_start + skip) % Capacity] < last - window) ++skip;
            var n = _count - skip;
            var times = new double[n];
            var values = _probes.Select(_ => new double[n]).ToArray();
            for (var k = 0; k < n; ++k)
            {
                var i = (_start + skip + k) % Capacity;
                times[k] = _times[i];
                for (var p = 0; p < values.Length; ++p) values[p][k] = _values[p][i];
            }
            return new(_probes, times, values);
        }
    }
}
