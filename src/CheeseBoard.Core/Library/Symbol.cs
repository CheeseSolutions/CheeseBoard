using System.Collections.Immutable;
using CheeseBoard.Core.Geometry;

namespace CheeseBoard.Core.Library;

/// <summary>
/// The schematic drawing of a part: artwork and pins, in symbol-local nanometres with pin ends on the schematic grid.
/// </summary>
/// <param name="Pins">The pins.</param>
/// <param name="Body">The body outline: hit testing and where the designator and value go.</param>
/// <param name="Shapes">The artwork.</param>
/// <param name="ShowPinNumbers">True to draw pin numbers (ICs), false where they are obvious (a resistor).</param>
public sealed record Symbol(ImmutableArray<SymbolPin> Pins, Rect Body, ImmutableArray<Shape> Shapes, bool ShowPinNumbers = false)
{
    /// <summary>A pin by number, or null.</summary>
    public SymbolPin? FindPin(string number)
    {
        foreach (var pin in Pins)
        {
            if (pin.Number == number) return pin;
        }
        return null;
    }
}
