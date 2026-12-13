using System.Collections.Immutable;
using CheeseBoard.Core.Documents;
using CheeseBoard.Core.Geometry;

namespace CheeseBoard.Core.Checks;

public enum Severity
{
    Info,
    Warning,
    Error,
}

/// <summary>
/// A problem a check found. Derived from the document, never stored.
/// </summary>
/// <param name="Severity">How bad it is: errors stop a circuit working, warnings probably do.</param>
/// <param name="Code">A stable code (ERC010) for filtering and overrides.</param>
/// <param name="Message">What is wrong, for people, naming the parts (R1 pin 2).</param>
/// <param name="At">Where on the schematic to mark it, if anywhere.</param>
public sealed record Diagnostic(Severity Severity, string Code, string Message, Point? At)
{
    /// <summary>The components involved (to select them).</summary>
    public ImmutableArray<ComponentId> Components { get; init; } = [];

    /// <summary>The wires, labels and ports involved (on a layout: its wires).</summary>
    public ImmutableArray<ElementId> Elements { get; init; } = [];

    /// <summary>On a layout, the holes to mark.</summary>
    public ImmutableArray<GridPoint> Holes { get; init; } = [];
}

/// <summary>A check over a project: ERC now, layout DRC and simulation sanity later.</summary>
public interface ICheck
{
    IEnumerable<Diagnostic> Run(CheckContext context);
}

/// <summary>What checks look at: the project and its derived nets, computed once.</summary>
public sealed class CheckContext(Project project)
{
    public Project Project { get; } = project;

    public Connectivity.Netlist Netlist { get; } = Connectivity.SchematicNetlist.Compute(project);
}
