using System.Collections.Immutable;
using CheeseBoard.Core.Documents;
using CheeseBoard.Core.Geometry;
using CheeseBoard.Core.Layouts;

namespace CheeseBoard.Core.Editing;

/// <summary>
/// Pieces of a circuit to use again. A snippet is a small project: the schematic items that were selected, and from
/// each layout the parts of them that are placed there with the wires between them. So any project is a snippet too.
/// </summary>
public static class Snippets
{
    private const long G = Units.SchematicGrid;

    /// <summary>The selected items of a project as a snippet, or null if no component is selected.</summary>
    public static Project? Take(Project project, Selection selection, string name)
    {
        if (selection.Components.IsEmpty) return null;
        var (library, fragment) = SchematicClipboard.Take(project, selection);
        return new Project(name, library, fragment) { Layouts = [.. project.Layouts.Select(l => Take(project, l, selection)).OfType<Layout>()] };
    }

    // The selected parts on a board and the wires between them, moved to the corner of a board just big enough.
    private static Layout? Take(Project project, Layout layout, Selection selection)
    {
        var placed = BoardAnalysis.PlacedParts(project, layout).Where(p => selection.Contains(p.Component.Id)).ToList();
        // One part alone is no layout.
        if (placed.Count < 2) return null;
        var pins = placed.SelectMany(p => p.Pads).Select(p => p.Hole).ToHashSet();

        // Wires that lead out of the piece go, one after the other, until every end is at one of its pins or wires.
        // Screw holes are the board's, not the circuit's.
        var wires = layout.Wires.Where(w => w is not MountingHole).ToList();
        while (wires.RemoveAll(w => !Holds(w, w.Ends.A) || !Holds(w, w.Ends.B)) > 0) { }
        bool Holds(BoardWire wire, GridPoint end) => pins.Contains(end) || wires.Any(w => w != wire && w.Holes.Contains(end));

        // What is left without any pin of the piece (a ring of wires elsewhere) goes too.
        var reached = pins.ToHashSet();
        var kept = new HashSet<BoardWire>();
        while (wires.FirstOrDefault(w => !kept.Contains(w) && w.Holes.Any(reached.Contains)) is { } next)
        {
            kept.Add(next);
            reached.UnionWith(next.Holes);
        }

        var bounds = placed.Select(p => p.Placement.Apply(p.Footprint.Bounds)).Concat(reached.Select(h => Rect2.FromCenter(h, 0.8, 0.8))).Aggregate((a, b) => a.Union(b));
        var corner = new GridPoint((int)Math.Ceiling(bounds.Min.X - 0.5 + 1e-9), (int)Math.Ceiling(bounds.Min.Y - 0.5 + 1e-9));
        // Bodies may stand over the edge of their holes by part of a pitch.
        while (bounds.Min.X - corner.X < -0.5 - 1e-9) corner -= new GridPoint(1, 0);
        while (bounds.Min.Y - corner.Y < -0.5 - 1e-9) corner -= new GridPoint(0, 1);
        var board = layout.Board with { Columns = (int)Math.Ceiling(bounds.Max.X - corner.X + 0.5 - 1e-9), Rows = (int)Math.Ceiling(bounds.Max.Y - corner.Y + 0.5 - 1e-9) };
        return Layout.Create(layout.Name, board) with
        {
            Kind = layout.Kind,
            Parts = [.. placed.Select(p => layout.Find(p.Component.Id)! with { Placement = p.Placement with { Position = p.Placement.Position - corner }, Locked = false })],
            Wires = [.. layout.Wires.Where(kept.Contains).Select(w => w.Map(h => h - corner))],
        };
    }

    /// <summary>
    /// Puts a snippet into a project, at the free place of the drawing nearest to a point. Its nets get names of their
    /// own where the project has the name already (supplies and grounds join). On each layout that has room for the
    /// snippet's own piece of board, that goes down in one block; else its parts wait in the tray.
    /// </summary>
    /// <param name="project">The project it goes into.</param>
    /// <param name="snippet">The snippet.</param>
    /// <param name="near">Where about.</param>
    /// <param name="added">What it adds to the schematic, to select it.</param>
    public static Edit Insert(Project project, Project snippet, Point near, out Selection added)
    {
        var bounds = Extent(snippet) ?? new Rect(near, near);
        var offset = FreePlace(project, bounds, (near - bounds.Center).Snap(G));
        var insertion = new SchematicClipboard.Insertion(snippet.Library, snippet.Schematic, offset);
        added = insertion.Added;
        return new($"Insert {snippet.Name}", p =>
        {
            var taken = p.Schematic.Labels.Select(l => l.Name).Concat(p.Schematic.Ports.Select(o => o.Net)).ToHashSet(StringComparer.Ordinal);
            var own = snippet.Schematic.Labels.Select(l => l.Name).ToHashSet(StringComparer.Ordinal);
            // A label that names one of the snippet's supplies is that supply.
            var supplies = snippet.Schematic.Ports.Select(o => o.Net).ToHashSet(StringComparer.Ordinal);
            var names = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var name in own)
            {
                var free = name;
                if (taken.Contains(name) && !supplies.Contains(name) && SchematicDrafter.PowerStyleOf(name) is null)
                {
                    for (var n = 2; taken.Contains(free) || own.Contains(free) || names.ContainsValue(free); ++n) free = $"{name}_{n}";
                }
                names[name] = free;
            }
            var result = insertion.Apply(p, name => names[name]);
            foreach (var layout in p.Layouts)
            {
                var piece = snippet.Layouts.FirstOrDefault(l => l.Kind == layout.Kind && l.Board.Pitch == layout.Board.Pitch);
                if (piece is not null) result = result.WithLayout(Join(p, layout, snippet, piece, insertion.NewIds));
            }
            return result;
        });
    }

    // What is drawn where; labels and ports with room for their text and symbol.
    private static IEnumerable<Rect> Drawn(Project project)
    {
        var s = project.Schematic;
        return s.Components.Select(c => SchematicGeometry.Bounds(project, c))
            .Concat(s.Wires.Select(w => Rect.FromCorners(w.A, w.B)))
            .Concat(s.Labels.Select(l => new Rect(l.Position, l.Position).Inflate(2 * G)))
            .Concat(s.Ports.Select(o => new Rect(o.Position, o.Position).Inflate(3 * G)));
    }

    private static Rect? Extent(Project project) => Drawn(project).Aggregate((Rect?)null, (all, r) => all is { } a ? a.Union(r) : r);

    private static Point FreePlace(Project project, Rect bounds, Point offset)
    {
        var taken = Drawn(project).Select(r => r.Inflate(4 * G)).ToList();
        bool Free(Point by) => new Rect(bounds.Min + by, bounds.Max + by) is var at && !taken.Any(r => r.Overlaps(at));
        if (Free(offset)) return offset;
        // In rings outward; past everything there is there must be room.
        const int step = 4;
        for (var ring = 1; ring < 500; ++ring)
        {
            var best = (Distance: long.MaxValue, At: offset);
            for (var i = -ring; i <= ring; ++i)
            {
                foreach (var d in (Point[])[new(ring, i), new(i, ring), new(-ring, i), new(i, -ring)])
                {
                    var at = offset + (d * (step * G));
                    var distance = (d.X * d.X) + (d.Y * d.Y);
                    if (distance < best.Distance && Free(at)) best = (distance, at);
                }
            }
            if (best.Distance != long.MaxValue) return best.At;
        }
        return offset;
    }

    private static Layout Join(Project project, Layout layout, Project snippet, Layout piece, ImmutableDictionary<ComponentId, ComponentId> ids)
    {
        var parts = piece.Parts.Where(p => ids.ContainsKey(p.Component)).Select(p => p with { Component = ids[p.Component], Locked = false }).ToList();
        // On strips the piece would join whatever shares its rows.
        if (layout.Kind != LayoutKind.Perfboard || Room(project, layout, snippet, piece) is not { } by)
        {
            // The footprints at least.
            return layout with { Parts = layout.Parts.AddRange(parts.Where(p => p.Footprint is not null).Select(p => p with { Placement = null })) };
        }
        return layout with
        {
            Parts = layout.Parts.AddRange(parts.Select(p => p.Placement is { } at ? p with { Placement = at with { Position = at.Position + by } } : p)),
            // The user's, not the autorouter's: they are why one keeps a layout.
            Wires = layout.Wires.AddRange(piece.Wires.Select(w => w.Map(h => h + by) with { Id = ElementId.New(), Origin = WireOrigin.Manual })),
        };
    }

    // The place nearest to the middle of the board where nothing is under the piece, with a free row round it if it can be had.
    private static GridPoint? Room(Project project, Layout layout, Project snippet, Layout piece)
    {
        var mine = BoardAnalysis.PlacedParts(snippet, piece).ToList();
        if (mine.Count == 0) return null;
        var block = mine.Select(p => p.Placement.Apply(p.Footprint.Bounds)).Concat(piece.Wires.SelectMany(w => w.Holes).Select(h => Rect2.FromCenter(h, 0.8, 0.8))).Aggregate((a, b) => a.Union(b));
        var taken = BoardAnalysis.PlacedParts(project, layout).Select(p => p.Placement.Apply(p.Footprint.Bounds))
            .Concat(layout.Wires.SelectMany(w => w.Holes).Select(h => Rect2.FromCenter(h, 0.8, 0.8))).ToList();
        var middle = new Vec2((layout.Board.Columns - 1) / 2.0, (layout.Board.Rows - 1) / 2.0);
        foreach (var margin in (double[])[1, 0])
        {
            GridPoint? best = null;
            var distance = double.MaxValue;
            for (var y = -piece.Board.Rows; y <= layout.Board.Rows; ++y)
            {
                for (var x = -piece.Board.Columns; x <= layout.Board.Columns; ++x)
                {
                    var at = new Rect2(block.Min + new Vec2(x, y), block.Max + new Vec2(x, y));
                    if (!PlaceableParts.InsideBoard(at, layout.Board) || (at.Center - middle).Length is var d && d >= distance) continue;
                    var wide = at.Inflate(margin);
                    if (taken.Any(t => wide.Overlaps(t))) continue;
                    (best, distance) = (new(x, y), d);
                }
            }
            if (best is not null) return best;
        }
        return null;
    }
}
