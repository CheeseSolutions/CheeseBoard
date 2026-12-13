namespace CheeseBoard.Core.Values;

/// <summary>The IEC 60063 preferred number series (E6 ... E96).</summary>
public enum ESeries
{
    E6 = 6,
    E12 = 12,
    E24 = 24,
    E48 = 48,
    E96 = 96,
}

/// <summary>Values of the E series.</summary>
public static class ESeriesValues
{
    // E24 (and so E6, E12) are not the rounded geometric series: the standard fixes 2.7, 3.0, 3.3, ... by hand.
    private static readonly double[] E24Decade =
    [
        1.0, 1.1, 1.2, 1.3, 1.5, 1.6, 1.8, 2.0, 2.2, 2.4, 2.7, 3.0, 3.3, 3.6, 3.9, 4.3, 4.7, 5.1, 5.6, 6.2, 6.8, 7.5, 8.2, 9.1,
    ];

    /// <summary>The values of one decade, from 1.0 up to (not including) 10.</summary>
    public static IReadOnlyList<double> Decade(ESeries series) => series switch
    {
        ESeries.E6 or ESeries.E12 or ESeries.E24 => [.. E24Decade.Where((_, i) => i % (24 / (int)series) == 0)],
        // E48 and E96 are the geometric series rounded to three significant digits.
        _ => [.. Enumerable.Range(0, (int)series).Select(i => Math.Round(Math.Pow(10, (double)i / (int)series), 2))],
    };

    /// <summary>The series value closest to <paramref name="value"/> (on a logarithmic scale).</summary>
    public static double Nearest(double value, ESeries series)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(value);
        var exponent = Math.Floor(Math.Log10(value));
        var scale = Math.Pow(10, exponent);
        var best = 0.0;
        var bestDistance = double.MaxValue;
        // Also try the next decade's 1.0, so that 9.8 rounds to 10 in E12.
        foreach (var v in Decade(series).Append(10.0))
        {
            var distance = Math.Abs(Math.Log(v * scale / value));
            if (distance < bestDistance)
            {
                bestDistance = distance;
                best = v * scale;
            }
        }
        return Math.Round(best, 12 - (int)exponent);
    }
}
