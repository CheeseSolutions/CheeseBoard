using CheeseBoard.Core.Geometry;

namespace CheeseBoard.Core.Layouts;

/// <summary>What the quick placer has to know of a board with conductors of its own: whose leads are where on them.</summary>
internal abstract class BoardLeads
{
    /// <summary>The leads of a layout's kind of board; null where every hole stands alone.</summary>
    public static BoardLeads? For(Layout layout) => layout.Kind switch
    {
        LayoutKind.Stripboard => new StripLeads(layout),
        LayoutKind.Breadboard => new ColumnLeads(layout),
        _ => null,
    };

    /// <summary>Puts a part's leads down.</summary>
    public abstract void Add(PlaceablePart part, BoardPlacement placement);

    /// <summary>About what it takes to join two holes of a net.</summary>
    public abstract double Distance(GridPoint a, GridPoint b);

    /// <summary>What a part costs at a place for the leads around it; null where it cannot be.</summary>
    public abstract double? Fit(PlaceablePart part, BoardPlacement placement);

    /// <summary>A stripboard: there has to be a hole for a cut between any two nets.</summary>
    private sealed class StripLeads(Layout layout) : BoardLeads
    {
        private readonly Dictionary<GridPoint, string?> _nets = [];
        private readonly HashSet<GridPoint> _cuts = [.. layout.Wires.OfType<TrackCut>().Select(c => c.Hole)];

        public override void Add(PlaceablePart part, BoardPlacement placement)
        {
            for (var i = 0; i < part.Footprint.Pads.Length; ++i) _nets.TryAdd(placement.Apply(part.Footprint.Pads[i].Offset), part.PadNets[i]);
        }

        // Along a strip costs nothing to speak of, another strip a link.
        public override double Distance(GridPoint a, GridPoint b) => a.Y == b.Y ? Math.Abs(a.X - b.X) * 0.1 : 4 + (Math.Abs(a.Y - b.Y) * 0.3) + (Math.Abs(a.X - b.X) * 0.1);

        public override double? Fit(PlaceablePart part, BoardPlacement placement)
        {
            var mine = new Dictionary<GridPoint, string?>();
            for (var i = 0; i < part.Footprint.Pads.Length; ++i) mine[placement.Apply(part.Footprint.Pads[i].Offset)] = part.PadNets[i];
            var cost = 0.0;
            foreach (var (hole, net) in mine)
            {
                foreach (var step in (int[])[-1, 1])
                {
                    for (var x = hole.X + step; x >= 0 && x < layout.Board.Columns; x += step)
                    {
                        var at = new GridPoint(x, hole.Y);
                        if (_cuts.Contains(at)) break;
                        if (!mine.TryGetValue(at, out var other) && !_nets.TryGetValue(at, out other)) continue;
                        if (net is not null && net == other) break;
                        if (Math.Abs(x - hole.X) == 1) return null;
                        cost += 1;
                        break;
                    }
                }
            }
            return cost;
        }
    }

    /// <summary>A breadboard: one net to a half column, with a hole left for the wire that takes it further. Rails are for wires.</summary>
    private sealed class ColumnLeads : BoardLeads
    {
        private readonly BoardConductors _columns;
        private readonly Dictionary<GridPoint, string> _nets = [];
        private readonly HashSet<GridPoint> _taken = [];
        private int _loose;

        public ColumnLeads(Layout layout)
        {
            _columns = BoardConductors.Of(layout);
            foreach (var hole in layout.Wires.SelectMany(w => w.Holes)) _taken.Add(hole);
        }

        // A lead on no net is a net of its own.
        private string Net(string? net) => net ?? $"\u0001{++_loose}";

        private static GridPoint Key(IReadOnlyList<GridPoint> column) => column[0];

        public override void Add(PlaceablePart part, BoardPlacement placement)
        {
            for (var i = 0; i < part.Footprint.Pads.Length; ++i)
            {
                var hole = placement.Apply(part.Footprint.Pads[i].Offset);
                _taken.Add(hole);
                if (_columns.At(hole) is { Count: > 0 } column) _nets.TryAdd(Key(column), Net(part.PadNets[i]));
            }
            _taken.UnionWith(part.Covered(placement));
        }

        public override double Distance(GridPoint a, GridPoint b) =>
            _columns.At(a) is { Count: > 0 } column && _columns.At(b) is { Count: > 0 } other && Key(column) == Key(other) ? 0 : 4 + (GridPoint.Distance(a, b) * 0.3);

        public override double? Fit(PlaceablePart part, BoardPlacement placement)
        {
            var mine = new Dictionary<GridPoint, string>();
            var holes = new HashSet<GridPoint>(part.Covered(placement));
            for (var i = 0; i < part.Footprint.Pads.Length; ++i)
            {
                var hole = placement.Apply(part.Footprint.Pads[i].Offset);
                if (!Breadboard.IsTerminal(hole.Y) || _columns.At(hole) is not { Count: > 0 } column) return null;
                holes.Add(hole);
                var (key, net) = (Key(column), Net(part.PadNets[i]));
                if (_nets.TryGetValue(key, out var there) && there != net) return null;
                if (!mine.TryAdd(key, net) && mine[key] != net) return null;
            }
            var cost = 0.0;
            foreach (var column in holes.Select(_columns.At).Where(c => c.Count > 0).DistinctBy(Key))
            {
                if (!mine.ContainsKey(Key(column)) && !_nets.ContainsKey(Key(column))) continue;
                var free = column.Count(h => !_taken.Contains(h) && !holes.Contains(h));
                cost += free switch { 0 => 12, 1 => 2, _ => 0 };
            }
            return cost;
        }
    }
}
