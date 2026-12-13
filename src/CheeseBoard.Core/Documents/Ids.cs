namespace CheeseBoard.Core.Documents;

/// <summary>
/// The stable identity of a schematic component. Layouts and the simulation refer to components by it, never by their
/// designator, so renaming R3 breaks nothing.
/// </summary>
public readonly record struct ComponentId(Guid Value)
{
    public static ComponentId New() => new(Guid.CreateVersion7());

    public override string ToString() => Value.ToString("N")[..8];
}

/// <summary>The stable identity of any other document element: a wire, a label, a power port, a layout.</summary>
public readonly record struct ElementId(Guid Value)
{
    public static ElementId New() => new(Guid.CreateVersion7());

    public override string ToString() => Value.ToString("N")[..8];
}

/// <summary>A pin of a component instance: the component and the symbol's pin number.</summary>
public readonly record struct PinRef(ComponentId Component, string Pin);
