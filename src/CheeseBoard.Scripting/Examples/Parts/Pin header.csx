// A drawn symbol and a footprint from numbers: a header with as many pins as you like.
const int Pins = 6;
Part($"Pin header 1x{Pins}", prefix: "J", value: $"1x{Pins}", category: "Connectors");

for (var i = 0; i < Pins; ++i)
{
    Pin($"{i + 1}", $"{i + 1}", 0, i, Side.Left, length: 1.5);
    Circle(1.7, i, 0.2);
    Pad($"{i + 1}", i, 0);
}
Rect(1, -0.7, 2.4, Pins - 0.3);
Body(1, -0.7, 2.4, Pins - 0.3);
FootprintBody(-0.5, -0.5, Pins - 0.5, 0.5, heightMm: 8.5);
