using System.Collections.Immutable;
using CheeseBoard.Core.Geometry;

namespace CheeseBoard.Core.Documents;

/// <summary>
/// A component in the schematic: an instance of a library part.
/// </summary>
/// <param name="Id">The stable identity.</param>
/// <param name="PartId">The part, embedded in the project's library.</param>
/// <param name="Designator">The designator (R1, Q2); a prefix with <c>?</c> until annotated.</param>
/// <param name="Value">The value as the user wrote it (4k7, 100n, TL072).</param>
/// <param name="Placement">Where the symbol sits: offset, rotation, mirroring.</param>
public sealed record SchematicComponent(ComponentId Id, string PartId, string Designator, string Value, Transform Placement)
{
    /// <summary>More properties (tolerance, rating, a model override), by name.</summary>
    public ImmutableSortedDictionary<string, string> Properties { get; init; } = ImmutableSortedDictionary<string, string>.Empty;
}

/// <summary>
/// A straight wire segment. Wires connect where an end touches another wire (end or middle, a "T"), a pin, a label or a
/// power port; wires that only cross do not connect.
/// </summary>
public sealed record Wire(ElementId Id, Point A, Point B);

/// <summary>A net label: every point carrying the same name is one net.</summary>
/// <param name="Rotation">The text direction: R0 reads to the right of the point, R180 to the left, R90/R270 down/up.</param>
public sealed record NetLabel(ElementId Id, string Name, Point Position, Rotation Rotation = Rotation.R0);

/// <summary>How a power port is drawn.</summary>
public enum PowerStyle
{
    /// <summary>The ground symbol, pointing down.</summary>
    Ground,

    /// <summary>A supply rail bar, pointing up.</summary>
    Rail,
}

/// <summary>A power port (GND, +9V, B+): a global net name drawn as a power symbol.</summary>
public sealed record PowerPort(ElementId Id, string Net, Point Position, PowerStyle Style);

/// <summary>A single-sheet schematic. Its nets are derived (<see cref="Connectivity.SchematicNetlist"/>), never stored.</summary>
public sealed record Schematic(
    ImmutableArray<SchematicComponent> Components,
    ImmutableArray<Wire> Wires,
    ImmutableArray<NetLabel> Labels,
    ImmutableArray<PowerPort> Ports)
{
    public static Schematic Empty { get; } = new([], [], [], []);

    /// <summary>A component by id, or null.</summary>
    public SchematicComponent? Find(ComponentId id)
    {
        foreach (var c in Components)
        {
            if (c.Id == id) return c;
        }
        return null;
    }

    /// <summary>A component by designator, or null.</summary>
    public SchematicComponent? FindByDesignator(string designator)
    {
        foreach (var c in Components)
        {
            if (c.Designator == designator) return c;
        }
        return null;
    }
}
