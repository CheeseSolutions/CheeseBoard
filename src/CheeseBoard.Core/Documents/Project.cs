using System.Collections.Immutable;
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

    /// <summary>A part by id, or null.</summary>
    public Part? FindPart(string id)
    {
        foreach (var p in Library)
        {
            if (p.Id == id) return p;
        }
        return null;
    }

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
