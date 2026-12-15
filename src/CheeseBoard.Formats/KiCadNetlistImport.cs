using System.Collections.Immutable;
using CheeseBoard.Core.Connectivity;
using CheeseBoard.Core.Documents;
using CheeseBoard.Core.Editing;
using CheeseBoard.Core.Library;
using CheeseBoard.Core.Values;

namespace CheeseBoard.Formats;

/// <summary>Makes a project from a KiCad netlist: a part for each component, and the schematic drawn for its nets.</summary>
internal static class KiCadNetlistImport
{
    public static SchematicImport Read(string text, string name, IReadOnlyList<Part> own)
    {
        var netlist = KiCadNetlist.Parse(text);
        if (netlist.Components.IsEmpty) throw new FormatException("the netlist has no components");
        var warnings = ImmutableArray.CreateBuilder<string>();
        var used = netlist.Nets.SelectMany(n => n.Nodes).ToLookup(n => n.Reference, n => n.Pin);
        var drafts = new Dictionary<string, DraftComponent>(StringComparer.Ordinal);
        foreach (var c in netlist.Components.DistinctBy(c => c.Reference))
        {
            var pins = used[c.Reference].Concat(netlist.PinNames.Keys.Where(k => k.Reference == c.Reference).Select(k => k.Pin)).Distinct().Order(DesignatorComparer.Instance).ToList();
            if (pins.Count == 0) pins = ["1"];
            string PinName(string pin) => netlist.PinNames.GetValueOrDefault((c.Reference, pin)) is { Length: > 0 } n && n != "~" ? n : pin;
            var part = PartFor(c, pins, PinName, own);
            if (part.Id.StartsWith(Prefix, StringComparison.Ordinal)) warnings.Add($"{c.Reference} ({(c.Symbol.Length > 0 ? c.Symbol : c.Value)}) is a box with its pins: import its KiCad symbol first to have it drawn");
            drafts[c.Reference] = new(ComponentId.New(), part, c.Reference, c.Value == "~" ? "" : c.Value);
        }
        var nets = new List<DraftNet>();
        foreach (var net in netlist.Nets)
        {
            var pins = net.Nodes.Where(n => drafts.ContainsKey(n.Reference)).Select(n => new PinRef(drafts[n.Reference].Id, n.Pin)).ToImmutableArray();
            // KiCad's own names for nets nobody named: Net-(R1-Pad1), unconnected-(…).
            var generated = net.Name.StartsWith("Net-(", StringComparison.Ordinal) || net.Name.StartsWith("unconnected-(", StringComparison.Ordinal) || net.Name.StartsWith("Net-", StringComparison.Ordinal);
            // The root sheet's labels are "/OUT".
            if (!pins.IsEmpty) nets.Add(new(generated ? null : net.Name.LastIndexOf('/') == 0 ? net.Name[1..] : net.Name, pins));
        }
        var project = drafts.Values.Aggregate(Project.Empty with { Name = name }, (p, d) => p.WithPart(d.Part));
        return new(project with { Schematic = SchematicDrafter.Draft([.. drafts.Values], nets) }, warnings.ToImmutable());
    }

    private const string Prefix = "netlist:";

    private static Part PartFor(KiCadComponent c, List<string> pins, Func<string, string> pinName, IReadOnlyList<Part> own)
    {
        bool Has(Part p) => pins.All(pin => p.Symbol.FindPin(pin) is not null);
        // The user's copy of the very symbol; our own part of that name (a netlist CheeseBoard wrote).
        if (own.FirstOrDefault(p => p.Id == KiCadLibrary.Prefix + c.Library + ":" + c.Symbol) is { } imported && Has(imported)) return imported;
        var names = pins.Select(pinName).ToList();
        if (c.Library == "cheeseboard" && BuiltInParts.All.FirstOrDefault(p => p.Name == c.Symbol) is { } exact && Has(exact) && pins.All(p => exact.Symbol.FindPin(p)!.Name == pinName(p))) return exact;

        var prefix = new string([.. c.Reference.TakeWhile(char.IsLetter)]).ToUpperInvariant();
        var about = $"{c.Symbol} {c.Description} {c.Value}".ToUpperInvariant();
        bool Says(params string[] words) => words.Any(w => about.Contains(w, StringComparison.Ordinal));
        // The leads in pad order, from the pins' names: 1=E 2=B 3=C is EBC.
        string? Leads(string letters)
        {
            var order = string.Concat(pins.Select(p => pinName(p) is { Length: 1 } n ? n.ToUpperInvariant() : "?"));
            return pins.SequenceEqual(["1", "2", "3"]) && order.Order().SequenceEqual(letters.Order()) ? order : null;
        }
        var two = pins.Count <= 2 && pins.All(p => p is "1" or "2");
        var part = prefix switch
        {
            "R" or "FB" when two => BuiltInParts.Resistor(),
            "C" when two => Says("POLARI", "C_POL", "CP_", "ELECTROLYTIC") || c.Footprint.Contains("CP_", StringComparison.Ordinal) ? BuiltInParts.ElectrolyticCapacitor() : BuiltInParts.Capacitor(),
            "L" when two => BuiltInParts.Inductor(),
            "D" or "LED" when two => BuiltInParts.Diode(Says("LED") || prefix == "LED" ? BuiltInParts.DiodeKind.Led : Says("ZENER") || ValueText.TryParse(c.Value, Unit.Volt, out _) ? BuiltInParts.DiodeKind.Zener : BuiltInParts.DiodeKind.Rectifier),
            "BT" when two => BuiltInParts.Battery(),
            "V" when two => SignalSpec.TryParse(c.Value, out _) && !ValueText.TryParse(c.Value, Unit.Volt, out _) ? BuiltInParts.SignalSource() : BuiltInParts.VoltageSource(),
            "SW" or "S" when two => Says("PUSH") ? BuiltInParts.PushButton(normallyClosed: false) : BuiltInParts.Switch(),
            "LS" when two => BuiltInParts.Speaker(),
            "RV" or "VR" or "P" when pins.Count == 3 && BuiltInParts.Potentiometer() is var pot && Has(pot) => pot,
            "Q" or "T" or "M" or "J" when Leads("EBC") is { } leads => BuiltInParts.Bjt(Says("PNP"), leads),
            "Q" or "T" or "M" or "J" when Leads("DSG") is { } leads => Says("JFET", "NJF", "PJF", "J201", "2N54", "BF245", "MPF102", "J11") ? BuiltInParts.Jfet(Says("PJF", "P-CHANNEL", "P-JFET"), leads) : BuiltInParts.Mosfet(leads, Says("PMOS", "P-CHANNEL", "P-MOS")),
            "U" or "IC" when Says("DUAL", "TL072", "TL082", "LM358", "NE5532", "RC4558", "JRC4558", "LM1458", "OPA2134") && pins.Count is > 3 and <= 8 && BuiltInParts.DualOpAmp() is var dual && Has(dual) && Says("OP", "AMP", "TL0", "LM", "NE5532", "4558") => dual,
            "U" or "IC" when Says("TL071", "TL081", "LM741", "NE5534", "OPA134", "LF356") && BuiltInParts.OpAmp() is var amp && Has(amp) => amp,
            _ => null,
        };
        if (part is not null && Has(part)) return part;

        // A box: the first half of the pins at the left, the others at the right, supplies at the top and grounds at the bottom.
        var left = (pins.Count + 1) / 2;
        var box = pins.Select((pin, i) => new BuiltInParts.BoxPin(pin, names[i] == pin ? "" : names[i], SchematicDrafter.PowerStyleOf(names[i]) switch
        {
            PowerStyle.Ground when pins.Count > 3 => BuiltInParts.Side.Bottom,
            PowerStyle.Rail when pins.Count > 3 => names[i].EndsWith('-') || names[i].ToUpperInvariant() is "VEE" or "VSS" ? BuiltInParts.Side.Bottom : BuiltInParts.Side.Top,
            _ => i < left ? BuiltInParts.Side.Left : BuiltInParts.Side.Right,
        })).ToList();
        var id = Prefix + (c.Symbol.Length > 0 ? $"{c.Library}:{c.Symbol}" : c.Reference) + ":" + string.Join(',', pins);
        var boxed = BuiltInParts.IcBox(id, c.Symbol.Length > 0 ? c.Symbol : c.Reference, prefix.Length > 0 ? prefix : "U", c.Value, box);
        return boxed with { Symbol = boxed.Symbol with { Pins = [.. boxed.Symbol.Pins.Select(p => p.Name.Length == 0 ? p with { Name = p.Number } : p)] }, Description = c.Description };
    }
}
