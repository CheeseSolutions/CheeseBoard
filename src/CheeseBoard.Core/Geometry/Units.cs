namespace CheeseBoard.Core.Geometry;

/// <summary>
/// Lengths are whole nanometres (<see cref="long"/>), as in KiCad: exact for both inch-based (0.1") and metric grids, so
/// geometry compares without float drift.
/// </summary>
public static class Units
{
    /// <summary>Nanometres in a millimetre.</summary>
    public const long Mm = 1_000_000;

    /// <summary>Nanometres in a mil (a thousandth of an inch).</summary>
    public const long Mil = 25_400;

    /// <summary>Nanometres in an inch.</summary>
    public const long Inch = 1000 * Mil;

    /// <summary>The standard hole pitch of perfboards, stripboards and breadboards: 0.1" (2.54 mm).</summary>
    public const long StandardPitch = 100 * Mil;

    /// <summary>The schematic connection grid: 50 mil (1.27 mm).</summary>
    public const long SchematicGrid = 50 * Mil;

    /// <summary>Millimetres to nanometres, rounded to the nearest nanometre.</summary>
    public static long FromMm(double mm) => (long)Math.Round(mm * Mm, MidpointRounding.AwayFromZero);

    /// <summary>Nanometres to millimetres.</summary>
    public static double ToMm(long nm) => (double)nm / Mm;

    /// <summary>Mils to nanometres, rounded to the nearest nanometre.</summary>
    public static long FromMils(double mils) => (long)Math.Round(mils * Mil, MidpointRounding.AwayFromZero);

    /// <summary>Rounds a length to the nearest multiple of <paramref name="grid"/> (halves away from zero).</summary>
    public static long Snap(long nm, long grid)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(grid);
        var q = Math.DivRem(nm, grid, out var r);
        if (2 * Math.Abs(r) >= grid) q += Math.Sign(r);
        return q * grid;
    }
}
