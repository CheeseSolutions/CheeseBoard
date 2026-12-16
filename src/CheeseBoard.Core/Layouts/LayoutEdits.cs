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
    public static Edit SetBoard(ElementId layout, BoardSpec board) => On(layout, "Resize board", l =>
    {
        if (l.Kind == LayoutKind.Breadboard) return l with { Board = board with { Rows = Breadboard.Rows } };
        // Screw holes in the corners stay in the corners.
        var corners = MountingHole.InCorners(l);
        if (corners.IsEmpty) return l with { Board = board };
        var moved = corners.Zip(MountingHole.Corners(board, corners[0].Size), (hole, at) => hole with { At = at }).ToDictionary(h => h.Id);
        return l with { Board = board, Wires = [.. l.Wires.Select(w => moved.GetValueOrDefault(w.Id) ?? w)] };
    }, $"layout-board:{layout}");

    /// <summary>
    /// Puts a screw hole in each corner (instead of those there already). Where a part or wire is in a corner, the board
    /// grows by as little as it takes to make room.
    /// </summary>
    public static Edit AddCornerHoles(ElementId layout, ScrewSize size) => new($"Add {MountingHole.NameOf(size)} holes", p =>
        p.FindLayout(layout) is { Kind: not LayoutKind.Breadboard } l ? p.WithLayout(WithCornerHoles(p, WithoutCornerHoles(l), size)) : p);

    /// <summary>Takes every screw hole away.</summary>
    public static Edit RemoveMountingHoles(ElementId layout) => On(layout, "Remove screw holes", l => l with { Wires = l.Wires.RemoveAll(w => w is MountingHole) });

    private static Layout WithoutCornerHoles(Layout layout)
    {
        var corners = MountingHole.InCorners(layout);
        return corners.IsEmpty ? layout : layout with { Wires = layout.Wires.RemoveAll(w => w is MountingHole h && corners.Contains(h)) };
    }

    private static Layout WithCornerHoles(Project project, Layout layout, ScrewSize size)
    {
        var parts = BoardAnalysis.PlacedParts(project, layout).SelectMany(part => part.Spaces).ToList();
        var most = MountingHole.Inset(size) + 3;
        (int Left, int Top, BoardSpec Board)? best = null;
        for (var left = 0; left <= most; ++left)
        {
            for (var right = 0; right <= most; ++right)
            {
                for (var top = 0; top <= most; ++top)
                {
                    for (var bottom = 0; bottom <= most; ++bottom)
                    {
                        var board = layout.Board with { Columns = layout.Board.Columns + left + right, Rows = layout.Board.Rows + top + bottom };
                        if (best is { } b && board.Columns * board.Rows >= b.Board.Columns * b.Board.Rows) continue;
                        if (Fits(board, new(left, top))) best = (left, top, board);
                    }
                }
            }
        }
        var (shift, grown) = best is { } found ? (new GridPoint(found.Left, found.Top), found.Board) : (GridPoint.Zero, layout.Board);
        return Shifted(layout, shift) with
        {
            Board = grown,
            Wires = [.. layout.Wires.Select(w => w.Map(h => h + shift)), .. MountingHole.Corners(grown, size).Select(at => new MountingHole(ElementId.New(), at, size))],
        };

        bool Fits(BoardSpec board, GridPoint by)
        {
            var holes = MountingHole.Corners(board, size).Select(at => new MountingHole(default, at - by, size)).ToList();
            for (var i = 0; i < holes.Count; ++i)
            {
                var hole = holes[i];
                if (parts.Any(hole.IsUnder) || layout.Wires.Any(w => IsInWay(w, hole))) return false;
                for (var j = i + 1; j < holes.Count; ++j)
                {
                    if (GridPoint.Distance(hole.At, holes[j].At) * Units.StandardPitch / 1e6 < hole.Head) return false;
                }
            }
            return true;
        }
    }

    private static Layout Shifted(Layout layout, GridPoint by) => layout with
    {
        Parts = [.. layout.Parts.Select(part => part.Placement is { } at ? part with { Placement = at with { Position = at.Position + by } } : part)],
        Wires = [.. layout.Wires.Select(w => w.Map(h => h + by))],
    };

    /// <summary>Whether a wire gets under a screw's head.</summary>
    internal static bool IsInWay(BoardWire wire, MountingHole hole)
    {
        static Vec2 Pitches(Point p) => new((double)p.X / Units.StandardPitch, (double)p.Y / Units.StandardPitch);
        var pitch = Units.StandardPitch / 1e6;
        var reach = hole.Head / 2;
        return wire switch
        {
            Jumper j => hole.DistanceTo(j.A, j.B) < reach,
            Trace { Path.Length: > 1 } t => t.Segments.Any(s => hole.DistanceTo(s.A, s.B) < reach),
            PcbTrack t => t.Segments.Any(s => (CopperItem.ToSegment(hole.At, Pitches(s.A), Pitches(s.B)) * pitch) - (t.Width / 2e6) < reach),
            Via v => ((Pitches(v.At) - hole.At).Length * pitch) - 0.45 < reach,
            MountingHole other => GridPoint.Distance(other.At, hole.At) * pitch < reach + (other.Head / 2),
            _ => wire.Holes.Intersect(hole.Holes).Any(),
        };
    }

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
        if (p.FindLayout(layout) is not { Kind: not LayoutKind.Breadboard } whole) return p;
        // Screw holes in the corners come in with the corners.
        var (corners, l) = (MountingHole.InCorners(whole), WithoutCornerHoles(whole));
        if (ContentBounds(p, l) is not var (min, max)) return p;
        // A PCB keeps room for its fill and pads at the edge.
        if (l.Kind == LayoutKind.Pcb) margin = Math.Max(1, margin);
        var delta = new GridPoint(margin - min.X, margin - min.Y);
        var cropped = Shifted(l, delta) with { Board = l.Board with { Columns = Math.Max(2, max.X - min.X + 1 + 2 * margin), Rows = Math.Max(2, max.Y - min.Y + 1 + 2 * margin) } };
        return p.WithLayout(corners.IsEmpty ? cropped : WithCornerHoles(p, cropped, corners[0].Size));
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
                ? p with { Placement = at with { Position = Turn(at.Position), Rotation = at.Rotation.Clockwise() } } : p)],
            Wires = [.. l.Wires.Select(w => wireSet.Contains(w.Id) ? w.Map(Turn) : w)],
        };
    });

    /// <summary>
    /// Chooses a component's footprint (null: the default). A part taken off the board leaves its wires in the holes its
    /// leads were in, so what is wired stays wired.
    /// </summary>
    public static Edit SetFootprint(ElementId layout, ComponentId component, string? footprint) => SetFootprints(layout, new Dictionary<ComponentId, string?> { [component] = footprint });

    /// <summary>Chooses several components' footprints in one step (<see cref="SetFootprint"/>).</summary>
    public static Edit SetFootprints(ElementId layout, IReadOnlyDictionary<ComponentId, string?> footprints) => new(footprints.Count == 1 ? "Change footprint" : "Change footprints", p =>
    {
        if (p.FindLayout(layout) is not { } l) return p;
        var before = BoardAnalysis.PlacedParts(p, l).ToDictionary(part => part.Component.Id);
        foreach (var (component, id) in footprints)
        {
            var part = (l.Find(component) ?? new(component, null, null)) with { Footprint = id };
            if (part.Placement is { } at && p.Schematic.Find(component) is { } c) part = part with { Placement = Keep(at, c, l.WithPart(part)) };
            l = l.WithPart(part);
        }
        return p.WithLayout(l);

        BoardPlacement Keep(BoardPlacement at, SchematicComponent c, Layout changed)
        {
            if (BoardAnalysis.FootprintOf(p, changed, c) is not { } now || !before.TryGetValue(c.Id, out var old)) return at with { Leads = null };
            if (!now.IsWires) return old.Footprint.IsWires ? new(at.Position) : at;
            var holes = now.Pads.Select(pad => old.Part.Symbol.Pins.Where(pin => now.PadsFor(pin.Number, pin.Name).Contains(pad))
                .SelectMany(pin => BoardAnalysis.PadsOf(old, pin.Number)).Select(was => (GridPoint?)at.Apply(was.Offset)).FirstOrDefault()).ToList();
            return holes.Any(h => h is null) || holes.Distinct().Count() < holes.Count ? at with { Leads = null } : BoardPlacement.OfWires([.. holes.Select(h => h!.Value)]);
        }
    });

    /// <summary>Moves one wire of an off-board part to another hole. A drag's moves merge into one undo step.</summary>
    public static Edit MoveLead(ElementId layout, ComponentId component, int lead, GridPoint hole) => new("Move wire", p =>
    {
        if (p.FindLayout(layout) is not { } l || BoardAnalysis.PlacedParts(p, l).FirstOrDefault(x => x.Component.Id == component) is not { Footprint.IsWires: true, Locked: false } part) return p;
        var holes = part.Pads.Select(pad => pad.Hole).ToList();
        if (lead < 0 || lead >= holes.Count) return p;
        holes[lead] = hole;
        return p.WithLayout(l.WithPart(l.Find(component)! with { Placement = BoardPlacement.OfWires(holes) }));
    }, $"layout-lead:{layout}:{component}:{lead}");

    public static Edit SetLocked(ElementId layout, IEnumerable<ComponentId> components, bool locked)
    {
        var set = components.ToHashSet();
        return On(layout, locked ? "Lock" : "Unlock", l => l with { Parts = [.. l.Parts.Select(p => set.Contains(p.Component) ? p with { Locked = locked } : p)] });
    }

    public static Edit AddWire(ElementId layout, BoardWire wire) => On(layout, wire switch { Jumper => "Add jumper", TrackCut => "Cut strip", PcbTrack => "Add track", Via => "Add via", MountingHole => "Add screw hole", _ => "Add trace" }, l => l with { Wires = l.Wires.Add(wire) });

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
