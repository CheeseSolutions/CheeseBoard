using System.Collections.Immutable;
using CheeseBoard.Core.Layouts;
using CheeseBoard.Core.Library;

namespace CheeseBoard.Core.Documents;

/// <summary>
/// The whole document. Immutable: every edit makes a new one (<see cref="Editing.History"/>), so undo, background analysis
/// and automation work on consistent snapshots.
/// </summary>
/// <param name="Name">The project name.</param>
/// <param name="Library">Every part the schematic uses, embedded so the file is self-contained.</param>
/// <param name="Schematic">The schematic, the source of truth for parts and connectivity.</param>
public sealed record Project(string Name, ImmutableArray<Part> Library, Schematic Schematic)
{
    public static Project Empty { get; } = new("Untitled", [], Schematic.Empty);

    /// <summary>The physical layouts (perfboards), in tab order.</summary>
    public ImmutableArray<Layout> Layouts { get; init; } = [];

    /// <summary>A layout by id, or null.</summary>
    public Layout? FindLayout(ElementId id)
    {
        foreach (var layout in Layouts)
        {
            if (layout.Id == id) return layout;
        }
        return null;
    }

    /// <summary>The project with a layout replaced (by id) or added.</summary>
    public Project WithLayout(Layout layout)
    {
        for (var i = 0; i < Layouts.Length; ++i)
        {
            if (Layouts[i].Id == layout.Id) return this with { Layouts = Layouts.SetItem(i, layout) };
        }
        return this with { Layouts = Layouts.Add(layout) };
    }

    /// <summary>A part by id, or null.</summary>
    public Part? FindPart(string id)
    {
        foreach (var p in Library)
        {
            if (p.Id == id) return p;
        }
        return null;
    }

    /// <summary>
    /// How a component is simulated, or null if it is not. Files from before parts knew their SPICE mapping take it from
    /// the built-in part of the same id.
    /// </summary>
    public SpiceModel? SpiceOf(SchematicComponent component) => FindPart(component.PartId)?.Spice ?? BuiltInParts.Find(component.PartId)?.Spice;

    /// <summary>The part of a component.</summary>
    /// <exception cref="KeyNotFoundException">The part is not in the project's library.</exception>
    public Part PartOf(SchematicComponent component) =>
        FindPart(component.PartId) ?? throw new KeyNotFoundException($"part '{component.PartId}' of {component.Designator} is missing from the project");

    /// <summary>The project with the part in its library, replacing a part with the same id.</summary>
    public Project WithPart(Part part)
    {
        for (var i = 0; i < Library.Length; ++i)
        {
            if (Library[i].Id == part.Id) return Library[i] == part ? this : this with { Library = Library.SetItem(i, part) };
        }
        return this with { Library = Library.Add(part) };
    }
}
