using System.Numerics;

namespace CheeseBoard.Simulation;

/// <summary>
/// A circuit's equations for small signals, (G + jωC)·x = b: one per node and per branch current, with b driving a
/// source's branch with 1 V. Matrices are row by row.
/// </summary>
internal sealed class SmallSignals(int size, double[] conductances, double[] capacitances, int source)
{
    /// <summary>The node voltages and branch currents at a frequency in hertz.</summary>
    /// <exception cref="SimulationException">The equations have no single solution.</exception>
    public Complex[] Solve(double frequency)
    {
        var omega = 2 * Math.PI * frequency;
        var a = new Complex[size * size];
        for (var i = 0; i < a.Length; ++i) a[i] = new(conductances[i], omega * capacitances[i]);
        var x = new Complex[size];
        x[source] = 1;

        // Gaussian elimination, pivoting on the largest entry against its own row: a volt and a picoampere stand side by side.
        var scale = new double[size];
        for (var row = 0; row < size; ++row)
        {
            for (var column = 0; column < size; ++column) scale[row] = Math.Max(scale[row], Complex.Abs(a[row * size + column]));
        }
        for (var k = 0; k < size; ++k)
        {
            var (pivot, best) = (-1, 0.0);
            for (var row = k; row < size; ++row)
            {
                var weight = scale[row] > 0 ? Complex.Abs(a[row * size + k]) / scale[row] : 0;
                if (weight > best) (pivot, best) = (row, weight);
            }
            if (pivot < 0) throw new SimulationException("The circuit has no single answer to a small signal.");
            if (pivot != k)
            {
                for (var column = k; column < size; ++column) (a[k * size + column], a[pivot * size + column]) = (a[pivot * size + column], a[k * size + column]);
                (x[k], x[pivot]) = (x[pivot], x[k]);
                (scale[k], scale[pivot]) = (scale[pivot], scale[k]);
            }
            for (var row = k + 1; row < size; ++row)
            {
                // Most entries are empty.
                if (a[row * size + k] == Complex.Zero) continue;
                var factor = a[row * size + k] / a[k * size + k];
                for (var column = k + 1; column < size; ++column)
                {
                    if (a[k * size + column] != Complex.Zero) a[row * size + column] -= factor * a[k * size + column];
                }
                x[row] -= factor * x[k];
            }
        }
        for (var k = size - 1; k >= 0; --k)
        {
            for (var column = k + 1; column < size; ++column) x[k] -= a[k * size + column] * x[column];
            x[k] /= a[k * size + k];
        }
        return x;
    }
}
