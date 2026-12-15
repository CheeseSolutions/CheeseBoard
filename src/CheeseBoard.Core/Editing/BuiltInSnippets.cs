using CheeseBoard.Core.Documents;
using CheeseBoard.Core.Library;

namespace CheeseBoard.Core.Editing;

/// <summary>A few stages every amplifier or pedal has, drawn by the <see cref="SchematicDrafter"/>.</summary>
public static class BuiltInSnippets
{
    /// <summary>The snippets with a line about each.</summary>
    public static IReadOnlyList<(Project Snippet, string Description)> All { get; } =
    [
        (Draw("Common-emitter stage",
            ("Q1", BuiltInParts.Bjt(pnp: false), "2N3904", "B=B C=C E=E"),
            ("R1", BuiltInParts.Resistor(), "100k", "1=+9V 2=B"), ("R2", BuiltInParts.Resistor(), "22k", "1=B 2=GND"),
            ("R3", BuiltInParts.Resistor(), "4k7", "1=+9V 2=C"), ("R4", BuiltInParts.Resistor(), "1k", "1=E 2=GND"),
            ("C1", BuiltInParts.Capacitor(), "100n", "1=IN 2=B"), ("C2", BuiltInParts.Capacitor(), "100n", "1=C 2=OUT")),
            "One transistor, 4 times the signal, turned over"),
        (Draw("Emitter follower",
            ("Q1", BuiltInParts.Bjt(pnp: false), "2N3904", "B=B C=+9V E=E"),
            ("R1", BuiltInParts.Resistor(), "470k", "1=+9V 2=B"), ("R2", BuiltInParts.Resistor(), "470k", "1=B 2=GND"),
            ("R3", BuiltInParts.Resistor(), "10k", "1=E 2=GND"),
            ("C1", BuiltInParts.Capacitor(), "100n", "1=IN 2=B"), ("C2", BuiltInParts.Capacitor(), "1u", "1=E 2=OUT")),
            "A buffer: the same signal with more drive"),
        (Draw("JFET buffer",
            ("J1", BuiltInParts.Jfet(pChannel: false), "2N5457", "G=G D=+9V S=S"),
            ("R1", BuiltInParts.Resistor(), "1M", "1=G 2=VREF"), ("R2", BuiltInParts.Resistor(), "10k", "1=S 2=GND"),
            ("R3", BuiltInParts.Resistor(), "100k", "1=+9V 2=VREF"), ("R4", BuiltInParts.Resistor(), "100k", "1=VREF 2=GND"),
            ("C1", BuiltInParts.Capacitor(), "22n", "1=IN 2=G"), ("C2", BuiltInParts.Capacitor(), "1u", "1=S 2=OUT")),
            "A guitar input: 1 MΩ, no gain"),
        (Draw("Op-amp, non-inverting",
            ("U1", BuiltInParts.OpAmp(), "TL071", "+=P -=N OUT=O V+=+9V V-=GND"),
            ("R1", BuiltInParts.Resistor(), "1M", "1=P 2=VREF"), ("R2", BuiltInParts.Resistor(), "100k", "1=N 2=O"),
            ("R3", BuiltInParts.Resistor(), "10k", "1=N 2=X"), ("C2", BuiltInParts.Capacitor(), "1u", "1=X 2=GND"),
            ("R4", BuiltInParts.Resistor(), "10k", "1=+9V 2=VREF"), ("R5", BuiltInParts.Resistor(), "10k", "1=VREF 2=GND"),
            ("C4", BuiltInParts.ElectrolyticCapacitor(), "47u", "+=VREF -=GND"),
            ("C1", BuiltInParts.Capacitor(), "100n", "1=IN 2=P"), ("C3", BuiltInParts.Capacitor(), "1u", "1=O 2=OUT")),
            "11 times the signal, from a single 9 V supply"),
        (Draw("Triode stage",
            ("V1", BuiltInParts.Triode(), "12AX7", "G=G P=A K=K"),
            ("R1", BuiltInParts.Resistor(), "1M", "1=IN 2=GND"), ("R4", BuiltInParts.Resistor(), "68k", "1=IN 2=G"),
            ("R2", BuiltInParts.Resistor(), "100k", "1=B+ 2=A"), ("R3", BuiltInParts.Resistor(), "1k5", "1=K 2=GND"),
            ("C1", BuiltInParts.ElectrolyticCapacitor(), "22u", "+=K -=GND"), ("C2", BuiltInParts.Capacitor(), "22n", "1=A 2=OUT")),
            "Half a 12AX7 as in most guitar amps; B+ is 250 V or so"),
        (Draw("Supply input",
            ("D1", BuiltInParts.Diode(BuiltInParts.DiodeKind.Rectifier), "1N5817", "A=DCIN K=+9V"),
            ("C1", BuiltInParts.ElectrolyticCapacitor(), "100u", "+=+9V -=GND"), ("C2", BuiltInParts.Capacitor(), "100n", "1=+9V 2=GND"),
            ("R1", BuiltInParts.Resistor(), "4k7", "1=+9V 2=LED"), ("D2", BuiltInParts.Diode(BuiltInParts.DiodeKind.Led), "", "A=LED K=GND")),
            "Protection against reversed polarity, smoothing and a lamp"),
    ];

    // Nets of upper-case names of more than one letter keep them as labels; the others are told apart only.
    private static Project Draw(string name, params (string Designator, Part Part, string Value, string Pins)[] parts)
    {
        var components = parts.Select(p => new DraftComponent(ComponentId.New(), p.Part, p.Designator, p.Value.Length > 0 ? p.Value : p.Part.DefaultValue)).ToList();
        var nets = new Dictionary<string, List<PinRef>>(StringComparer.Ordinal);
        for (var i = 0; i < parts.Length; ++i)
        {
            foreach (var pin in parts[i].Pins.Split(' '))
            {
                // The pin's own name may be "+" or "V+": the sign in between is the last "=".
                var cut = pin.LastIndexOf('=');
                var symbol = parts[i].Part.Symbol.Pins.Single(p => p.Name == pin[..cut] || p.Number == pin[..cut]);
                var net = pin[(cut + 1)..];
                if (!nets.TryGetValue(net, out var pins)) nets[net] = pins = [];
                pins.Add(new(components[i].Id, symbol.Number));
            }
        }
        var schematic = SchematicDrafter.Draft(components, [.. nets.Select(n => new DraftNet(n.Key.Length > 1 && n.Key != "LED" ? n.Key : null, [.. n.Value]))]);
        return components.Aggregate(Project.Empty with { Name = name }, (p, c) => p.WithPart(c.Part)) with { Schematic = schematic };
    }
}
