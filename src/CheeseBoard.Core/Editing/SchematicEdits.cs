using System.Collections.Immutable;
using CheeseBoard.Core.Documents;
using CheeseBoard.Core.Geometry;
using CheeseBoard.Core.Library;

namespace CheeseBoard.Core.Editing;

/// <summary>The edits of the schematic. Each returns an <see cref="Edit"/> for <see cref="History.Do"/>.</summary>
public static class SchematicEdits
{
    /// <summary>
    /// Places a new component of a part (added to the project's library), designated <c>prefix?</c>. A newer copy of a
    /// part replaces the project's, unless its pins moved: the wires of the components there would come off, so the
    /// newer one joins under its own id.
    /// </summary>
    public static Edit AddComponent(Part part, Transform placement, ComponentId id) => new($"Add {part.Name}", p =>
    {
        var added = part;
        for (var n = 2; p.FindPart(added.Id) is { } present && !SamePins(present, added); ++n) added = part with { Id = $"{part.Id}~{n}" };
        return p.WithPart(added) with
        {
            Schematic = p.Schematic with
            {
                Components = p.Schematic.Components.Add(new(id, added.Id, part.ReferencePrefix + "?", part.DefaultValue, placement)),
            },
        };
    });

    /// <summary>Whether two copies of a part have the same pins in the same places: wires fit both.</summary>
    internal static bool SamePins(Part a, Part b) =>
        a.Symbol.Pins.Select(p => (p.Number, p.Position)).ToHashSet().SetEquals(b.Symbol.Pins.Select(p => (p.Number, p.Position)));

    /// <summary>Adds a wire segment; a zero-length wire changes nothing.</summary>
    public static Edit AddWire(Point a, Point b, ElementId id) => new("Add wire", p => a == b ? p : p with
    {
        Schematic = p.Schematic with { Wires = p.Schematic.Wires.Add(new(id, a, b)) },
    });

    /// <summary>Adds a net label.</summary>
    public static Edit AddLabel(string name, Point position, Rotation rotation, ElementId id) => new($"Add label {name}", p => p with
    {
        Schematic = p.Schematic with { Labels = p.Schematic.Labels.Add(new(id, name, position, rotation)) },
    });

    /// <summary>Adds a power port.</summary>
    public static Edit AddPort(string net, Point position, PowerStyle style, ElementId id) => new($"Add {net}", p => p with
    {
        Schematic = p.Schematic with { Ports = p.Schematic.Ports.Add(new(id, net, position, style)) },
    });

    /// <summary>
    /// Moves components, wires, labels and ports by an offset. Successive moves of the same selection merge into one
    /// undo step (a drag).
    /// </summary>
    public static Edit Move(Selection selection, Point delta) => new($"Move {selection.Describe()}", p =>
    {
        if (delta == Point.Zero) return p;
        var s = p.Schematic;
        return p with
        {
            Schematic = s with
            {
                Components = Map(s.Components, c => selection.Contains(c.Id), c => c with { Placement = c.Placement with { Offset = c.Placement.Offset + delta } }),
                Wires = Map(s.Wires, w => selection.Contains(w.Id), w => w with { A = w.A + delta, B = w.B + delta }),
                Labels = Map(s.Labels, l => selection.Contains(l.Id), l => l with { Position = l.Position + delta }),
                Ports = Map(s.Ports, o => selection.Contains(o.Id), o => o with { Position = o.Position + delta }),
            },
        };
    }, $"move:{selection.Key}");

    /// <summary>
    /// Like <see cref="Move"/>, but unselected wires stay attached: a wire end on a moved pin, label, port or wire end
    /// moves with it (the wire stretches). Successive drags of the same selection merge into one undo step.
    /// </summary>
    public static Edit Drag(Selection selection, Point delta) => new($"Move {selection.Describe()}", p =>
    {
        if (delta == Point.Zero) return p;
        var s = p.Schematic;
        var moving = new HashSet<Point>();
        foreach (var c in s.Components.Where(c => selection.Contains(c.Id)))
        {
            moving.UnionWith(SchematicGeometry.PinEnds(p, c).Select(e => e.At));
        }
        moving.UnionWith(s.Wires.Where(w => selection.Contains(w.Id)).SelectMany(w => (Point[])[w.A, w.B]));
        moving.UnionWith(s.Labels.Where(l => selection.Contains(l.Id)).Select(l => l.Position));
        moving.UnionWith(s.Ports.Where(o => selection.Contains(o.Id)).Select(o => o.Position));
        var moved = Move(selection, delta).Apply(p);
        return moved with
        {
            Schematic = moved.Schematic with
            {
                Wires = Map(moved.Schematic.Wires, w => !selection.Contains(w.Id) && (moving.Contains(w.A) || moving.Contains(w.B)), w => w with
                {
                    A = moving.Contains(w.A) ? w.A + delta : w.A,
                    B = moving.Contains(w.B) ? w.B + delta : w.B,
                }),
            },
        };
    }, $"move:{selection.Key}");

    /// <summary>Rotates components a quarter turn clockwise in place.</summary>
    public static Edit Rotate(IReadOnlySet<ComponentId> ids) => new("Rotate", p => p with
    {
        Schematic = p.Schematic with
        {
            Components = Map(p.Schematic.Components, c => ids.Contains(c.Id), c => c with { Placement = c.Placement with { Rotation = c.Placement.Rotation.Clockwise() } }),
        },
    });

    /// <summary>Turns net labels a quarter turn clockwise: the side of the point their text is on.</summary>
    public static Edit RotateLabels(IReadOnlySet<ElementId> ids) => new("Rotate", p => p with
    {
        Schematic = p.Schematic with
        {
            Labels = Map(p.Schematic.Labels, l => ids.Contains(l.Id), l => l with { Rotation = l.Rotation.Clockwise() }),
        },
    });

    /// <summary>Mirrors components left/right in place.</summary>
    public static Edit Mirror(IReadOnlySet<ComponentId> ids) => new("Mirror", p => p with
    {
        Schematic = p.Schematic with
        {
            Components = Map(p.Schematic.Components, c => ids.Contains(c.Id), c => c with { Placement = c.Placement with { Mirrored = !c.Placement.Mirrored } }),
        },
    });

    /// <summary>Deletes components, wires, labels and ports. Parts no component uses any more leave the library.</summary>
    public static Edit Delete(Selection selection) => new($"Delete {selection.Describe()}", p =>
    {
        var s = p.Schematic;
        var components = s.Components.RemoveAll(c => selection.Contains(c.Id));
        var used = components.Select(c => c.PartId).ToHashSet();
        return p with
        {
            Library = p.Library.RemoveAll(part => !used.Contains(part.Id)),
            Schematic = s with
            {
                Components = components,
                Wires = s.Wires.RemoveAll(w => selection.Contains(w.Id)),
                Labels = s.Labels.RemoveAll(l => selection.Contains(l.Id)),
                Ports = s.Ports.RemoveAll(o => selection.Contains(o.Id)),
            },
        };
    });

    /// <summary>Renames a net label or a supply port (its net); an empty name changes nothing.</summary>
    public static Edit RenameNet(ElementId id, string name) => new($"Rename to {name.Trim()}", p =>
    {
        var s = p.Schematic;
        name = name.Trim();
        if (name.Length == 0) return p;
        if (s.Labels.FirstOrDefault(l => l.Id == id) is { } label)
        {
            return p with { Schematic = s with { Labels = s.Labels.Replace(label, label with { Name = name }) } };
        }
        if (s.Ports.FirstOrDefault(o => o.Id == id) is { } port)
        {
            return p with { Schematic = s with { Ports = s.Ports.Replace(port, port with { Net = name }) } };
        }
        return p;
    });

    /// <summary>Sets a component's value. A transistor whose lead order is known by its number (BC547B) gets that order.</summary>
    public static Edit SetValue(ComponentId id, string value) => new("Set value", p =>
    {
        value = value.Trim();
        if (p.Schematic.Find(id) is not { } c) return p;
        p = UpdateComponent(id, "Set value", x => x with { Value = value }).Apply(p);
        return p.FindPart(c.PartId) is { Spice: { } spice } part && Pinouts.HasPinout(part) && Pinouts.Find(spice.Kind, value) is { } leads
            ? SetPinout(id, leads).Apply(p) : p;
    });

    /// <summary>Puts a built-in transistor's leads in another order (CBE); its symbol and wires stay as they are.</summary>
    public static Edit SetPinout(ComponentId id, string pinout) => new($"Set leads to {pinout}", p =>
    {
        if (p.Schematic.Find(id) is not { } c || p.FindPart(c.PartId) is not { } part || Pinouts.PinoutOf(part) is not { } now || now == pinout) return p;
        var other = Pinouts.With(part, pinout);
        return UpdateComponent(id, "Set leads", x => x with { PartId = other.Id }).Apply(p.WithPart(other));
    });

    /// <summary>Sets a component's designator.</summary>
    public static Edit SetDesignator(ComponentId id, string designator) => UpdateComponent(id, "Rename", c => c with { Designator = designator.Trim() });

    /// <summary>Sets (or with an empty value removes) a component property.</summary>
    public static Edit SetProperty(ComponentId id, string name, string value) => UpdateComponent(id, $"Set {name}", c => c with
    {
        Properties = value.Length == 0 ? c.Properties.Remove(name) : c.Properties.SetItem(name, value),
    });

    /// <summary>
    /// Gives every component whose designator ends in <c>?</c> the lowest free number of its prefix, in reading order
    /// (top to bottom, then left to right).
    /// </summary>
    public static Edit Annotate() => new("Annotate", p =>
    {
        var taken = p.Schematic.Components.Select(c => c.Designator).ToHashSet();
        var next = new Dictionary<string, int>();
        var builder = p.Schematic.Components.ToBuilder();
        var order = Enumerable.Range(0, builder.Count)
            .Where(i => builder[i].Designator.EndsWith('?'))
            .OrderBy(i => builder[i].Placement.Offset.Y).ThenBy(i => builder[i].Placement.Offset.X);
        foreach (var i in order)
        {
            var prefix = builder[i].Designator.TrimEnd('?');
            var n = next.GetValueOrDefault(prefix, 1);
            while (taken.Contains(prefix + n))
            {
                ++n;
            }
            taken.Add(prefix + n);
            next[prefix] = n + 1;
            builder[i] = builder[i] with { Designator = prefix + n };
        }
        return p with { Schematic = p.Schematic with { Components = builder.ToImmutable() } };
    });

    private static Edit UpdateComponent(ComponentId id, string description, Func<SchematicComponent, SchematicComponent> update) =>
        new(description, p => p with { Schematic = p.Schematic with { Components = Map(p.Schematic.Components, c => c.Id == id, update) } });

    private static ImmutableArray<T> Map<T>(ImmutableArray<T> items, Func<T, bool> where, Func<T, T> update)
    {
        ImmutableArray<T>.Builder? builder = null;
        for (var i = 0; i < items.Length; ++i)
        {
            if (!where(items[i])) continue;
            builder ??= items.ToBuilder();
            builder[i] = update(items[i]);
        }
        // Unchanged arrays stay the same instance, so an edit that touches nothing leaves the snapshot equal.
        return builder?.ToImmutable() ?? items;
    }
}
