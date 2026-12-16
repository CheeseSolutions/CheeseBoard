using CheeseBoard.Core.Geometry;

namespace CheeseBoard.Core.Layouts;

/// <summary>
/// The connections a board has before anything is put on it: a stripboard's copper strips, in the pieces its cuts leave, and
/// a breadboard's half columns and rails. A perfboard has none.
/// </summary>
public sealed class BoardConductors
{
    private static readonly BoardConductors None = new([], []);

    private readonly Dictionary<GridPoint, int> _index;
    private readonly List<IReadOnlyList<GridPoint>> _pieces;

    private BoardConductors(Dictionary<GridPoint, int> index, List<IReadOnlyList<GridPoint>> pieces) => (_index, _pieces) = (index, pieces);

    /// <summary>Each conductor's holes.</summary>
    public IReadOnlyList<IReadOnlyList<GridPoint>> Pieces => _pieces;

    /// <summary>The holes joined to this one by the board itself (itself included); none if it stands alone.</summary>
    public IReadOnlyList<GridPoint> At(GridPoint hole) => _index.TryGetValue(hole, out var i) ? _pieces[i] : [];

    /// <summary>The conductors of a layout's board, with its track cuts made.</summary>
    public static BoardConductors Of(Layout layout)
    {
        if (layout.Kind == LayoutKind.Breadboard) return Bread(layout.Board.Columns);
        if (layout.Kind != LayoutKind.Stripboard) return None;
        var cuts = Gaps(layout);
        var (index, pieces) = (new Dictionary<GridPoint, int>(), new List<IReadOnlyList<GridPoint>>());
        for (var y = 0; y < layout.Board.Rows; ++y)
        {
            var piece = new List<GridPoint>();
            for (var x = 0; x <= layout.Board.Columns; ++x)
            {
                var hole = new GridPoint(x, y);
                if (x < layout.Board.Columns && !cuts.Contains(hole))
                {
                    piece.Add(hole);
                    continue;
                }
                if (piece.Count == 0) continue;
                foreach (var h in piece) index[h] = pieces.Count;
                pieces.Add(piece);
                piece = [];
            }
        }
        return new(index, pieces);
    }

    /// <summary>The holes of a stripboard with no strip left: cut, or drilled away for a screw.</summary>
    internal static HashSet<GridPoint> Gaps(Layout layout) =>
        [.. layout.Wires.OfType<TrackCut>().Select(c => c.Hole), .. layout.Wires.OfType<MountingHole>().SelectMany(h => h.Drilled)];

    private static BoardConductors Bread(int columns)
    {
        var pieces = new List<IReadOnlyList<GridPoint>>();
        foreach (var top in (int[])[Breadboard.UpperRow, Breadboard.LowerRow])
        {
            for (var x = 0; x < columns; ++x) pieces.Add([.. Enumerable.Range(top, Breadboard.HalfRows).Select(y => new GridPoint(x, y))]);
        }
        foreach (var y in Breadboard.RailRows)
        {
            List<GridPoint> rail = [.. Enumerable.Range(0, columns).Select(x => new GridPoint(x, y)).Where(h => Breadboard.HasHole(columns, h))];
            if (rail.Count > 0) pieces.Add(rail);
        }
        var index = new Dictionary<GridPoint, int>();
        for (var i = 0; i < pieces.Count; ++i)
        {
            foreach (var hole in pieces[i]) index[hole] = i;
        }
        return new(index, pieces);
    }
}
