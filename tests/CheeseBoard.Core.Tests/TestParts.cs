using CheeseBoard.Core.Geometry;
using CheeseBoard.Core.Library;
using CheeseBoard.Core.Values;

namespace CheeseBoard.Core.Tests;

/// <summary>Small parts for tests: pins on the schematic grid, simple artwork.</summary>
internal static class TestParts
{
    public const long G = Units.SchematicGrid;

    /// <summary>A resistor lying horizontally: pin 1 at (−2, 0) grid, pin 2 at (2, 0).</summary>
    public static Part Resistor { get; } = new(
        "test:resistor", "Resistor", "Passives", "R",
        new Symbol(
            [new("1", "1", new(-2 * G, 0), new(-G, 0)), new("2", "2", new(2 * G, 0), new(G, 0))],
            new Rect(new(-G, -G / 2), new(G, G / 2)),
            [new RectShape(new Rect(new(-G, -G / 2), new(G, G / 2)))]),
        Unit.Ohm, "10k");

    /// <summary>An NPN transistor: base 2 at (−2, 0), collector 1 at (1, −2), emitter 3 at (1, 2).</summary>
    public static Part Npn { get; } = new(
        "test:npn", "NPN", "Transistors", "Q",
        new Symbol(
            [new("1", "C", new(G, -2 * G), new(G, -G)), new("2", "B", new(-2 * G, 0), new(-G, 0)), new("3", "E", new(G, 2 * G), new(G, G))],
            new Rect(new(-G, -G), new(G, G)),
            [new CircleShape(Point.Zero, G)]),
        Unit.None, "2N3904");

    public static Point At(long x, long y) => new(x * G, y * G);
}
