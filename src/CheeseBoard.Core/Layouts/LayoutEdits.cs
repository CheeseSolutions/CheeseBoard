using System.Collections.Immutable;
using CheeseBoard.Core.Documents;
using CheeseBoard.Core.Editing;
using CheeseBoard.Core.Geometry;

namespace CheeseBoard.Core.Layouts;

/// <summary>The edits of layouts. Each returns an <see cref="Edit"/> for <see cref="History.Do"/>.</summary>
public static class LayoutEdits
{
    private static Edit On(ElementId layout, string description, Func<Layout, Layout> change, string? mergeKey = null) =>
        new(description, p => p.FindLayout(layout) is { } l ? p.WithLayout(change(l)) : p, mergeKey);

    /// <summary>Adds a layout (after the others).</summary>
    public static Edit AddLayout(Layout layout) => new($"Add {layout.Name}", p => p.WithLayout(layout));

    public static Edit RemoveLayout(ElementId layout) => new("Delete layout", p => p with { Layouts = p.Layouts.RemoveAll(l => l.Id == layout) });

    public static Edit RenameLayout(ElementId layout, string name) => On(layout, $"Rename to {name}", l => l with { Name = name }, $"layout-name:{layout}");

    /// <summary>Changes the board's size or pitch; parts and wires stay where they are (DRC flags what falls off).</summary>
    public static Edit SetBoard(ElementId layout, BoardSpec board) => On(layout, "Resize board", l => l with { Board = l.Kind == LayoutKind.Breadboard ? board with { Rows = Breadboard.Rows } : board }, $"layout-board:{layout}");

    /// <summary>Changes a PCB's rules. Tracks there keep their width.</summary>
    public static Edit SetRules(ElementId layout, PcbRules rules) => On(layout, "Change board rules", l => l with { Pcb = rules }, $"layout-rules:{layout}");

    /// <summary>Sets the width of tracks.</summary>
    public static Edit SetTrackWidth(ElementId layout, IReadOnlyCollection<ElementId> tracks, long width) => On(layout, "Change track width",
        l => l with { Wires = [.. l.Wires.Select(w => w is PcbTrack t && tracks.Contains(t.Id) ? t with { Width = width } : w)] }, $"track-width:{string.Join(',', tracks.Select(t => t.Value).Order())}");

    /// <summary>
    /// The holes a layout's contents need, corner to corner: every placed part's pads and the body that hangs over them
    /// (a body may reach half a pitch past its outer holes, to the board's edge), and every wire. Null when the board is
    /// empty.
    /// </summary>
    public static (GridPoint Min, GridPoint Max)? ContentBounds(Project project, Layout layout)
    {
        var holes = new List<GridPoint>();
        foreach (var part in BoardAnalysis.PlacedParts(project, layout))
        {
            holes.AddRange(part.Pads.Select(p => p.Hole));
            var body = part.Body;
            holes.Add(new((int)Math.Floor(body.Min.X + 0.5 + 1e-9), (int)Math.Floor(body.Min.Y + 0.5 + 1e-9)));
            holes.Add(new((int)Math.Ceiling(body.Max.X - 0.5 - 1e-9), (int)Math.Ceiling(body.Max.Y - 0.5 - 1e-9)));
        }
        holes.AddRange(layout.Wires.SelectMany(w => w.Holes));
        if (holes.Count == 0) return null;
        return (new(holes.Min(h => h.X), holes.Min(h => h.Y)), new(holes.Max(h => h.X), holes.Max(h => h.Y)));
    }

    /// <summary>
    /// Shrinks (or grows) the board to just what its contents need, plus <paramref name="margin"/> holes all round,
    /// moving every part and wire with it (locked ones too: the circuit keeps its shape). An empty board stays as it is.
    /// </summary>
    public static Edit Crop(ElementId layout, int margin = 0) => new("Crop board", p =>
    {
        // A breadboard comes as it is.
        if (p.FindLayout(layout) is not { Kind: not LayoutKind.Breadboard } l || ContentBounds(p, l) is not var (min, max)) return p;
        // A PCB keeps room for its fill and pads at the edge.
        if (l.Kind == LayoutKind.Pcb) margin = Math.Max(1, margin);
        var delta = new GridPoint(margin - min.X, margin - min.Y);
        return p.WithLayout(l with
        {
            Board = l.Board with { Columns = Math.Max(2, max.X - min.X + 1 + 2 * margin), Rows = Math.Max(2, max.Y - min.Y + 1 + 2 * margin) },
            Parts = [.. l.Parts.Select(part => part.Placement is { } at ? part with { Placement = at with { Position = at.Position + delta } } : part)],
            Wires = [.. l.Wires.Select(w => w.Map(h => h + delta))],
        });
    });

    /// <summary>Puts a component on the board (from the tray) or moves it to a placement, keeping its footprint and lock.</summary>
    public static Edit Place(ElementId layout, ComponentId component, BoardPlacement placement) => On(layout, "Place part", l =>
        l.WithPart((l.Find(component) ?? new(component, null, null)) with { Placement = placement }));

    /// <summary>Puts components back in the tray.</summary>
    public static Edit Unplace(ElementId layout, IEnumerable<ComponentId> components)
    {
        var set = components.ToHashSet();
        return On(layout, "Remove from board", l => l with { Parts = [.. l.Parts.Select(p => set.Contains(p.Component) ? p with { Placement = null } : p)] });
    }

    /// <summary>Moves parts and wires by whole holes. A drag's moves merge into one undo step.</summary>
    public static Edit Move(ElementId layout, IReadOnlyCollection<ComponentId> parts, IReadOnlyCollection<ElementId> wires, GridPoint delta)
    {
        var (partSet, wireSet) = (parts.ToHashSet(), wires.ToHashSet());
        return On(layout, "Move", l => l with
        {
            Parts = [.. l.Parts.Select(p => partSet.Contains(p.Component) && p.Placement is { } at && !p.Locked ? p with { Placement = at with { Position = at.Position + delta } } : p)],
            Wires = [.. l.Wires.Select(w => wireSet.Contains(w.Id) ? w.Map(h => h + delta) : w)],
        }, $"layout-move:{layout}:{string.Join(',', partSet.Select(p => p.Value).Order())}:{string.Join(',', wireSet.Select(w => w.Value).Order())}");
    }

    /// <summary>Turns parts (and wires) a quarter turn clockwise round the middle of their holes.</summary>
    public static Edit Rotate(ElementId layout, IReadOnlyCollection<ComponentId> parts, IReadOnlyCollection<ElementId> wires) => On(layout, "Rotate", l =>
    {
        var (partSet, wireSet) = (parts.ToHashSet(), wires.ToHashSet());
        var holes = l.Parts.Where(p => partSet.Contains(p.Component) && p.Placement is not null && !p.Locked).Select(p => p.Placement!.Value.Position)
            .Concat(l.Wires.Where(w => wireSet.Contains(w.Id)).SelectMany(w => w.Holes)).ToList();
        if (holes.Count == 0) return l;
        var centre = new GridPoint((int)Math.Round(holes.Average(h => h.X)), (int)Math.Round(holes.Average(h => h.Y)));
        GridPoint Turn(GridPoint h) => centre + Rotation.R90.Apply(h - centre);
        return l with
        {
            Parts = [.. l.Parts.Select(p => partSet.Contains(p.Component) && p.Placement is { } at && !p.Locked
                ? p with { Placement = new BoardPlacement(Turn(at.Position), at.Rotation.Clockwise()) } : p)],
            Wires = [.. l.Wires.Select(w => wireSet.Contains(w.Id) ? w.Map(Turn) : w)],
        };
    });

    /// <summary>Chooses a component's footprint (null: the default).</summary>
    public static Edit SetFootprint(ElementId layout, ComponentId component, string? footprint) => On(layout, "Change footprint", l =>
        l.WithPart((l.Find(component) ?? new(component, null, null)) with { Footprint = footprint }));

    public static Edit SetLocked(ElementId layout, IEnumerable<ComponentId> components, bool locked)
    {
        var set = components.ToHashSet();
        return On(layout, locked ? "Lock" : "Unlock", l => l with { Parts = [.. l.Parts.Select(p => set.Contains(p.Component) ? p with { Locked = locked } : p)] });
    }

    public static Edit AddWire(ElementId layout, BoardWire wire) => On(layout, wire switch { Jumper => "Add jumper", TrackCut => "Cut strip", PcbTrack => "Add track", Via => "Add via", _ => "Add trace" }, l => l with { Wires = l.Wires.Add(wire) });

    public static Edit RemoveWires(ElementId layout, IEnumerable<ElementId> wires)
    {
        var set = wires.ToHashSet();
        return On(layout, "Delete wires", l => l with { Wires = l.Wires.RemoveAll(w => set.Contains(w.Id)) });
    }

    /// <summary>Replaces the autorouter's wires (manual ones stay).</summary>
    public static Edit ReplaceAutoWires(ElementId layout, IEnumerable<BoardWire> wires)
    {
        var list = wires.ToImmutableArray();
        return On(layout, "Autoroute", l => l with { Wires = [.. l.Wires.Where(w => w.Origin == WireOrigin.Manual), .. list] });
    }

    /// <summary>Sets many placements at once (auto layout, quick place); locked parts keep theirs.</summary>
    public static Edit SetPlacements(ElementId layout, IReadOnlyDictionary<ComponentId, BoardPlacement> placements, string description = "Arrange parts") => On(layout, description, l =>
    {
        foreach (var (component, placement) in placements)
        {
            var part = l.Find(component) ?? new(component, null, null);
            if (!part.Locked) l = l.WithPart(part with { Placement = placement });
        }
        return l;
    });

    /// <summary>Deletes parts and wires from a layout: parts go back to the tray, wires go.</summary>
    public static Edit Delete(ElementId layout, IReadOnlyCollection<ComponentId> parts, IReadOnlyCollection<ElementId> wires)
    {
        var (partSet, wireSet) = (parts.ToHashSet(), wires.ToHashSet());
        return On(layout, "Delete", l => l with
        {
            Parts = [.. l.Parts.Select(p => partSet.Contains(p.Component) ? p with { Placement = null } : p)],
            Wires = l.Wires.RemoveAll(w => wireSet.Contains(w.Id)),
        });
    }
}
