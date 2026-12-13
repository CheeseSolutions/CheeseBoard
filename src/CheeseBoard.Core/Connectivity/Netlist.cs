using System.Collections.Immutable;
using CheeseBoard.Core.Documents;

namespace CheeseBoard.Core.Connectivity;

/// <summary>A net: pins that are electrically one node.</summary>
/// <param name="Name">The net name: a label or power port name, or a generated <c>Net-(R1-1)</c>.</param>
/// <param name="Pins">The pins, ordered by designator and pin number.</param>
/// <param name="IsNamed">True if the name comes from a label or power port.</param>
public sealed record Net(string Name, ImmutableArray<PinRef> Pins, bool IsNamed)
{
    /// <summary>Every label and supply name on the net (several mean they are joined), supplies first.</summary>
    public ImmutableArray<string> Names { get; init; } = [];
}

/// <summary>The nets of a schematic. Derived from the document, never stored.</summary>
/// <param name="Nets">Every net with at least one pin, ordered by name.</param>
/// <param name="Unconnected">Pins on no wire, label or other pin.</param>
public sealed record Netlist(ImmutableArray<Net> Nets, ImmutableArray<PinRef> Unconnected)
{
    public static Netlist Empty { get; } = new([], []);

    /// <summary>The net each wire, label and power port is on, by its id; items that reach no pin are left out.</summary>
    public ImmutableDictionary<ElementId, string> ElementNets { get; init; } = ImmutableDictionary<ElementId, string>.Empty;

    /// <summary>The net of a pin, or null if the pin is unconnected.</summary>
    public Net? NetOf(PinRef pin)
    {
        foreach (var net in Nets)
        {
            if (net.Pins.Contains(pin)) return net;
        }
        return null;
    }

    /// <summary>A net by name, or null.</summary>
    public Net? Find(string name)
    {
        foreach (var net in Nets)
        {
            if (net.Name == name) return net;
        }
        return null;
    }
}
