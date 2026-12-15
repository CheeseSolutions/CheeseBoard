using System.Collections.Immutable;
using System.Text.RegularExpressions;
using CheeseBoard.Core.Library;
using CheeseBoard.Core.Values;

namespace CheeseBoard.Formats;

/// <summary>
/// Reads SPICE model files (<c>.lib</c>, <c>.mod</c>, <c>.cir</c>): each <c>.model</c> of a transistor or diode and each
/// <c>.subckt</c> becomes a part that carries its model.
/// </summary>
public static partial class SpiceLibrary
{
    /// <summary>The ids of parts imported from SPICE models start with this.</summary>
    public const string Prefix = "spice:";

    private sealed record Definition(string Name, string Type, string Text, ImmutableArray<string> Nodes);

    /// <summary>The parts for the models of a file.</summary>
    /// <param name="text">The file's text.</param>
    /// <param name="notes">Gets what could not be taken over.</param>
    /// <exception cref="FormatException">There are no models in it.</exception>
    public static ImmutableArray<Part> ReadParts(string text, IList<string> notes)
    {
        var definitions = Definitions(text);
        if (definitions.Count == 0) throw new FormatException("there are no .model or .subckt lines in it");
        var parts = ImmutableArray.CreateBuilder<Part>();
        foreach (var d in definitions)
        {
            var model = new EmbeddedModel(d.Name, WithNeeded(d, definitions));
            var part = d.Type switch
            {
                "NPN" or "PNP" => BuiltInParts.Bjt(d.Type == "PNP", Pinouts.Find(SpiceKind.Bjt, d.Name) ?? "EBC"),
                "NJF" or "PJF" => BuiltInParts.Jfet(d.Type == "PJF", Pinouts.Find(SpiceKind.Jfet, d.Name) ?? "DSG"),
                "NMOS" => BuiltInParts.Mosfet(Pinouts.Find(SpiceKind.Mosfet, d.Name) ?? "SGD"),
                "PMOS" => BuiltInParts.Mosfet(Pinouts.Find(SpiceKind.Mosfet, d.Name) ?? "DGS", pChannel: true),
                "D" => BuiltInParts.Diode(BuiltInParts.DiodeKind.Rectifier),
                "SUBCKT" => ForSubcircuit(d.Nodes),
                _ => null,
            };
            if (part is null)
            {
                // A model only subcircuits use needs no part of its own.
                if (!definitions.Any(o => o.Type == "SUBCKT" && Uses(o, d.Name))) notes.Add($"{d.Name}: CheeseBoard cannot simulate a {d.Type} model");
                continue;
            }
            parts.Add(part with
            {
                Id = Prefix + d.Name,
                Name = d.Name,
                Category = "SPICE: " + (d.Type == "SUBCKT" ? "subcircuits" : part.Name),
                DefaultValue = d.Name,
                ValueUnit = Unit.None,
                Description = d.Type == "SUBCKT" ? $"Nodes: {string.Join(", ", d.Nodes)}" : $"{part.Name}. {part.Description}",
                Keywords = [.. part.Keywords, "spice", "model"],
                Spice = part.Spice! with { Model = model },
            });
        }
        return parts.ToImmutable();
    }

    /// <summary>The models of a file, with continuation lines joined and comments dropped.</summary>
    private static List<Definition> Definitions(string text)
    {
        var lines = new List<string>();
        foreach (var raw in text.Split('\n'))
        {
            var line = raw.TrimEnd('\r');
            if (line.IndexOf(';', StringComparison.Ordinal) is >= 0 and var comment) line = line[..comment];
            if (InlineComment().Match(line) is { Success: true } dollar) line = line[..dollar.Index];
            line = line.Trim();
            if (line.Length == 0 || line[0] == '*') continue;
            if (line[0] == '+' && lines.Count > 0) lines[^1] += " " + line[1..].Trim();
            else if (line[0] != '+') lines.Add(line);
        }
        var definitions = new List<Definition>();
        for (var i = 0; i < lines.Count; ++i)
        {
            if (SubcircuitLine().Match(lines[i]) is { Success: true } sub)
            {
                // A subcircuit may hold others.
                var (start, depth) = (i, 1);
                while (++i < lines.Count)
                {
                    if (SubcircuitLine().IsMatch(lines[i])) ++depth;
                    else if (lines[i].StartsWith(".ends", StringComparison.OrdinalIgnoreCase) && --depth == 0) break;
                }
                var nodes = sub.Groups[2].Value.Split(' ', '\t').Where(w => w.Length > 0).TakeWhile(w => !w.Contains('=', StringComparison.Ordinal) && !w.StartsWith("params:", StringComparison.OrdinalIgnoreCase)).ToImmutableArray();
                // "name = value" leaves the name behind.
                if (Regex.Match(sub.Groups[2].Value, @"(\S+)\s+=") is { Success: true } spaced && nodes.IndexOf(spaced.Groups[1].Value) is >= 0 and var at) nodes = nodes[..at];
                if (nodes.Length > 0) definitions.Add(new(sub.Groups[1].Value, "SUBCKT", string.Join('\n', lines[start..Math.Min(i, lines.Count)]) + $"\n.ends {sub.Groups[1].Value}", nodes));
            }
            else if (ModelLine().Match(lines[i]) is { Success: true } model)
            {
                var single = new Definition(model.Groups[1].Value, model.Groups[2].Value.ToUpperInvariant(), lines[i], []);
                definitions.Add(single.Type == "VDMOS" ? FromVdmos(single) : single);
            }
        }
        return [.. definitions.DistinctBy(d => d.Name, StringComparer.OrdinalIgnoreCase)];
    }

    /// <summary>The single models of a text, by name.</summary>
    internal static IEnumerable<(string Name, string Text)> Split(string text) => Definitions(text).Select(d => (d.Name, d.Text));

    /// <summary>
    /// A text whose models that start with a digit have their device's letter in front (2N3904 → Q2N3904, 741 → X741):
    /// not every reader takes a digit. Only the lines that can name a model change.
    /// </summary>
    /// <param name="names">The new names by the old ones.</param>
    internal static string WithLetters(string text, out IReadOnlyDictionary<string, string> names)
    {
        var renamed = Definitions(text).Where(d => char.IsAsciiDigit(d.Name[0])).ToDictionary(
            d => d.Name, d => d.Type switch { "SUBCKT" => "X", "D" => "D", "NJF" or "PJF" => "J", "NMOS" or "PMOS" => "M", _ => "Q" } + d.Name, StringComparer.OrdinalIgnoreCase);
        names = renamed;
        if (renamed.Count == 0) return text;
        return string.Join('\n', text.Split('\n').Select(line => line.Length > 0 && (line[0] == '.' || "XDQJM".Contains(char.ToUpperInvariant(line[0])))
            ? Regex.Replace(line, @"(?<=\s)[^\s(=]+(?![^\s(])", m => renamed.GetValueOrDefault(m.Value, m.Value)) : line));
    }

    private static bool Uses(Definition d, string name) => Regex.IsMatch(d.Text, $@"(?<![\w.-]){Regex.Escape(name)}(?![\w.-])", RegexOptions.IgnoreCase);

    // The definition and every other of the file it uses, directly or not.
    private static string WithNeeded(Definition d, List<Definition> all)
    {
        if (d.Type != "SUBCKT") return d.Text;
        var needed = new List<Definition> { d };
        for (var i = 0; i < needed.Count; ++i) needed.AddRange(all.Where(o => !needed.Contains(o) && Uses(needed[i], o.Name)));
        return string.Join('\n', needed.Select(n => n.Text));
    }

    // Op-amps and tubes have their symbols; anything else is a box with a pin per node.
    private static Part ForSubcircuit(ImmutableArray<string> nodes)
    {
        bool Named(params string[][] names) => nodes.Length == names.Length && names.Zip(nodes).All(p => p.First.Contains(p.Second, StringComparer.OrdinalIgnoreCase));
        // Vendors' op-amps list +, −, V+, V−, output; with nodes numbered 1 to 5, or under these names.
        if (nodes is ["1", "2", "3", "4", "5"] || Named(["inp", "in+", "+", "non", "vin+", "+in", "inp+"], ["inn", "in-", "-", "inv", "vin-", "-in"], ["vcc", "v+", "vdd", "vp", "vs+", "+v", "vpos"], ["vee", "v-", "vss", "vn", "vs-", "-v", "vneg"], ["out", "vout", "o"]))
        {
            var amp = BuiltInParts.OpAmp();
            return amp with { Spice = amp.Spice! with { Pins = ["+", "-", "V+", "V-", "OUT"] } };
        }
        if (Named(["p", "a", "plate", "anode"], ["g", "grid", "g1"], ["k", "c", "cathode"])) return BuiltInParts.Triode();

        var b = new SymbolBuilder();
        var rows = (nodes.Length + 1) / 2;
        // Wide enough for the longest names on both sides.
        var half = Math.Max(2, (int)Math.Ceiling(nodes.Max(n => n.Length) * 0.45 + 0.5));
        for (var i = 0; i < nodes.Length; ++i)
        {
            var left = i < rows;
            b.Pin((i + 1).ToString(System.Globalization.CultureInfo.InvariantCulture), nodes[i], left ? -half - 1 : half + 1, left ? i : i - rows, left ? 1 : -1, 0, 1, nameVisible: true);
        }
        b.Rect(-half, -1, half, rows, Fill.Background);
        return new("", "Subcircuit", "ICs", "U", b.Build(-half, -1, half, rows, showPinNumbers: true)) { Spice = new(SpiceKind.Subcircuit, nodes) };
    }

    /// <summary>
    /// A model text as SpiceSharp takes it: it refuses a model for any parameter it does not know (vendors' models are
    /// full of them: temperature coefficients, ratings, makers' names), and its JFET conducts nothing with an RD or RS.
    /// </summary>
    internal static string ForSimulator(string text) => string.Join('\n', text.Split('\n').Select(line =>
    {
        if (ModelLine().Match(line) is not { Success: true } m || Known(m.Groups[2].Value.ToUpperInvariant()) is not { } known) return line;
        var kept = Assignment().Matches(line[m.Length..]).Where(a => known.Contains(a.Groups[1].Value, StringComparer.OrdinalIgnoreCase) && !a.Groups[2].Value.Contains("if(", StringComparison.OrdinalIgnoreCase))
            .Select(a => a.Groups[1].Value.Equals("LEVEL", StringComparison.OrdinalIgnoreCase) && a.Groups[2].Value is not ("1" or "2" or "3") ? "LEVEL=1" : $"{a.Groups[1].Value}={a.Groups[2].Value}");
        return $".model {m.Groups[1].Value} {m.Groups[2].Value}({string.Join(' ', kept)})";
    }));

    private static string[]? Known(string type) => type switch
    {
        "D" => DiodeParameters,
        "NPN" or "PNP" => BjtParameters,
        "NJF" or "PJF" => JfetParameters,
        "NMOS" or "PMOS" => MosfetParameters,
        "R" or "RES" => ["TC1", "TC2", "RSH", "DEFW", "NARROW", "TNOM"],
        _ => null,
    };

    private static readonly string[] DiodeParameters = "IS RS N TT CJO CJ0 VJ M EG XTI FC BV IBV KF AF TNOM".Split(' ');

    private static readonly string[] BjtParameters =
        "IS BF NF VAF VA IKF IK ISE NE BR NR VAR VB IKR ISC NC RB IRB RBM RE RC CJE VJE PE MJE ME TF XTF VTF ITF PTF CJC VJC PC MJC MC XCJC TR CJS CCS VJS PS MJS MS XTB EG XTI KF AF FC TNOM".Split(' ');

    private static readonly string[] JfetParameters = "VTO VT0 BETA LAMBDA CGS CGD PB IS B FC KF AF TNOM".Split(' ');

    private static readonly string[] MosfetParameters =
        "LEVEL VTO VT0 KP GAMMA PHI LAMBDA RD RS CBD CBS IS PB CGSO CGDO CGBO RSH CJ MJ CJSW MJSW JS TOX NSUB NSS TPG LD UO U0 KF AF FC TNOM".Split(' ');

    // LTspice's power MOSFET as a plain one of the same threshold, gain and resistances; its capacitances have no place there.
    private static Definition FromVdmos(Definition d)
    {
        var type = Regex.IsMatch(d.Text, @"\bpchan\b", RegexOptions.IgnoreCase) ? "PMOS" : "NMOS";
        var kept = Assignment().Matches(d.Text).Where(a => a.Groups[1].Value.ToUpperInvariant() is "VTO" or "KP" or "LAMBDA" or "RD" or "RS").Select(a => $"{a.Groups[1].Value}={a.Groups[2].Value}");
        return d with { Type = type, Text = $".model {d.Name} {type}(LEVEL=1 {string.Join(' ', kept)})" };
    }

    [GeneratedRegex(@"^\.subckt\s+(\S+)\s+(.*)$", RegexOptions.IgnoreCase)]
    private static partial Regex SubcircuitLine();

    [GeneratedRegex(@"^\.model\s+(\S+)\s+(?:ako:\s*\S+\s+)?([A-Za-z]+)", RegexOptions.IgnoreCase)]
    private static partial Regex ModelLine();

    [GeneratedRegex(@"(\w+)\s*=\s*(\{[^}]*\}|[^\s),]+)")]
    private static partial Regex Assignment();

    [GeneratedRegex(@"\s\$(\s|$)")]
    private static partial Regex InlineComment();
}
