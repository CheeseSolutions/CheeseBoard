using System.Collections.Concurrent;
using System.Globalization;
using CheeseBoard.Core.Geometry;

namespace CheeseBoard.Core.Layouts;

/// <summary>
/// A solderless breadboard on the hole grid: two power rails at the top, rows a–e, the gap that ICs straddle, rows f–j,
/// two rails at the bottom. The five holes of a half column are joined, and each rail along its length (its holes come in
/// fives). The number of rows is fixed; the columns are not.
/// </summary>
public static class Breadboard
{
    /// <summary>Grid rows, with the empty ones between the rails and the halves.</summary>
    public const int Rows = 18;

    /// <summary>The first grid row of each half (a, f).</summary>
    public const int UpperRow = 3, LowerRow = 10;

    /// <summary>Holes in a half column.</summary>
    public const int HalfRows = 5;

    /// <summary>The grid rows of the rails; the first of each pair is +, the second −.</summary>
    public static IReadOnlyList<int> RailRows { get; } = [0, 1, 16, 17];

    public static bool IsRail(int row) => row is 0 or 1 or 16 or 17;

    public static bool IsPlus(int row) => row is 0 or 16;

    public static bool IsTerminal(int row) => row is (>= UpperRow and < UpperRow + HalfRows) or (>= LowerRow and < LowerRow + HalfRows);

    /// <summary>Whether a board of so many columns has a hole there.</summary>
    public static bool HasHole(int columns, GridPoint hole)
    {
        if (hole.X < 0 || hole.X >= columns) return false;
        if (IsTerminal(hole.Y)) return true;
        if (!IsRail(hole.Y)) return false;
        // Fives with a gap between them, in the middle of the board's length.
        var fives = (columns + 1) / 6;
        var x = hole.X - ((columns - ((6 * fives) - 1)) / 2);
        return x >= 0 && x < (6 * fives) - 1 && x % 6 != 5;
    }

    /// <summary>A row's name: a to j, + and − for the rails, nothing for the rows without holes.</summary>
    public static string RowLabel(int row) =>
        IsRail(row) ? (IsPlus(row) ? "+" : "−")
        : !IsTerminal(row) ? ""
        : ((char)('a' + (row >= LowerRow ? row - LowerRow + HalfRows : row - UpperRow))).ToString(CultureInfo.InvariantCulture);

    /// <summary>
    /// The nets the rails are for: ground on −, and the supply on + (the one with a supply's name and the most pins, or
    /// just the one with the most pins if that is many).
    /// </summary>
    public static (string? Plus, string? Minus) RailNets(IEnumerable<(string Name, int Pins)> nets)
    {
        var all = nets.OrderByDescending(n => n.Pins).ThenBy(n => n.Name, StringComparer.Ordinal).ToList();
        var minus = all.FirstOrDefault(n => n.Name.ToUpperInvariant() is "GND" or "0" or "VSS" or "GROUND").Name;
        var rest = all.Where(n => n.Name != minus).ToList();
        var plus = rest.FirstOrDefault(n => n.Pins > 1 && (n.Name[0] == '+' || n.Name.ToUpperInvariant() is "VCC" or "VDD" or "B+")).Name
            ?? rest.FirstOrDefault(n => n.Pins > 3).Name;
        return (plus, minus);
    }

    private static readonly ConcurrentDictionary<string, bool> Fitting = new(StringComparer.Ordinal);

    /// <summary>
    /// Whether a footprint goes into a breadboard somehow: every lead in a hole of the halves, and no two of them joined. A
    /// tube socket does not.
    /// </summary>
    public static bool Fits(Footprint footprint) => Fitting.GetOrAdd(footprint.Id, _ =>
    {
        foreach (var rotation in (Rotation[])[Rotation.R0, Rotation.R90, Rotation.R180, Rotation.R270])
        {
            for (var row = -Rows; row < 2 * Rows; ++row)
            {
                var holes = footprint.Pads.Select(p => (p.Name, At: new BoardPlacement(new(0, row), rotation).Apply(p.Offset))).ToList();
                if (holes.All(h => IsTerminal(h.At.Y)) && holes.GroupBy(h => (h.At.X, h.At.Y >= LowerRow)).All(g => g.Select(h => h.Name).Distinct().Count() == 1)) return true;
            }
        }
        return false;
    });
}
