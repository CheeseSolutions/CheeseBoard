// How far the gain strays with real parts: 20 circuits, every resistor within 5 % and every capacitor within 10 %.
// The document is left as it was.
var net = Nets.Contains("OUT") ? "OUT" : Nets.First(n => n != "GND");
var random = new Random(1);
var nominal = Parts.Where(p => (p.Name.StartsWith("R") || p.Name.StartsWith("C")) && p.Number > 0)
    .Select(p => (Part: p, Value: p.Value, Number: p.Number)).ToList();

var gains = new List<double>();
for (var i = 0; i < 20; ++i)
{
    foreach (var (part, _, number) in nominal)
    {
        var tolerance = part.Name.StartsWith("R") ? 0.05 : 0.10;
        part.Number = number * (1 + tolerance * (2 * random.NextDouble() - 1));
    }
    gains.Add(Gain(net, 1000));
}
foreach (var (part, value, _) in nominal) part.Value = value;

Print($"Gain to {net} at 1 kHz: {Gain(net, 1000):0.0} dB as drawn");
Print($"With real parts: {gains.Min():0.0} to {gains.Max():0.0} dB");
