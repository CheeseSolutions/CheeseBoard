using CheeseBoard.Core.Geometry;

namespace CheeseBoard.Core.Library;

/// <summary>The electrical role of a pin, for the electrical rules check.</summary>
public enum PinType
{
    Passive,
    Input,
    Output,
    Bidirectional,
    PowerIn,
    PowerOut,
    NotConnected,
}

/// <summary>
/// A pin of a symbol.
/// </summary>
/// <param name="Number">The pin number: matched against footprint pads and SPICE model nodes (KiCad numbering).</param>
/// <param name="Name">The pin name (K, B, THR, ...), can equal the number.</param>
/// <param name="Position">The connection point (the outer end of the pin), symbol-local, on the schematic grid.</param>
/// <param name="Inner">Where the pin line meets the body, symbol-local.</param>
/// <param name="Type">The electrical type.</param>
/// <param name="NameVisible">True to draw the name inside the body (IC boxes).</param>
public sealed record SymbolPin(string Number, string Name, Point Position, Point Inner, PinType Type = PinType.Passive, bool NameVisible = false);
