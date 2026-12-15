using System.Collections.Immutable;
using System.Globalization;
using System.Text;
using CheeseBoard.Core.Connectivity;
using CheeseBoard.Core.Documents;

namespace CheeseBoard.Formats;

/// <summary>A KiCad netlist's content: components and the nets between their pins (by designator and pad number).</summary>
public sealed record KiCadNetlistData(ImmutableArray<KiCadComponent> Components, ImmutableArray<KiCadNet> Nets)
{
    /// <summary>The names of the components' pins where the netlist tells them, by designator and number.</summary>
    public ImmutableDictionary<(string Reference, string Pin), string> PinNames { get; init; } = ImmutableDictionary<(string, string), string>.Empty;
}

public sealed record KiCadComponent(string Reference, string Value, string Footprint)
{
    /// <summary>The symbol library and the symbol's name in it.</summary>
    public string Library { get; init; } = "";

    public string Symbol { get; init; } = "";

    public string Description { get; init; } = "";
}

public sealed record KiCadNet(string Name, ImmutableArray<(string Reference, string Pin)> Nodes);

/// <summary>
/// The KiCad netlist (<c>.net</c>, s-expression format "E", as Eeschema 5–9 exports it): reading ported from PerfCad,
/// writing from a CheeseBoard schematic.
/// </summary>
public static class KiCadNetlist
{
    /// <summary>Whether the text looks like a KiCad netlist.</summary>
    public static bool CanRead(string text) => text.TrimStart().StartsWith("(export", StringComparison.Ordinal);

    /// <summary>Parses a KiCad netlist; single-pin nets (KiCad writes one per unconnected pin) are dropped.</summary>
    /// <exception cref="FormatException">The text is not a KiCad netlist.</exception>
    public static KiCadNetlistData Parse(string text)
    {
        if (SExpr.Parse(text) is not SList { Head: "export" } root) throw new FormatException("not a KiCad netlist: expected (export ...)");
        var components = ImmutableArray.CreateBuilder<KiCadComponent>();
        foreach (var comp in root.Child("components")?.Children("comp") ?? [])
        {
            var reference = comp.Value("ref") ?? throw new FormatException("a component without (ref ...)");
            components.Add(new(reference, comp.Value("value") ?? "", comp.Value("footprint") ?? "")
            {
                Library = comp.Child("libsource")?.Value("lib") ?? "",
                Symbol = comp.Child("libsource")?.Value("part") ?? "",
                Description = comp.Child("libsource")?.Value("description") ?? "",
            });
        }
        // The symbols' pins, then what the nets say of them.
        var symbolPins = (root.Child("libparts")?.Children("libpart") ?? []).GroupBy(l => (l.Value("lib"), l.Value("part"))).ToDictionary(g => g.Key, g => g.First().Child("pins")?.Children("pin").ToList() ?? []);
        var pinNames = ImmutableDictionary.CreateBuilder<(string, string), string>();
        foreach (var c in components)
        {
            foreach (var pin in symbolPins.GetValueOrDefault((c.Library, c.Symbol)) ?? [])
            {
                if (pin.Value("num") is { } number) pinNames[(c.Reference, number)] = pin.Value("name") ?? "";
            }
        }
        foreach (var node in (root.Child("nets")?.Children("net") ?? []).SelectMany(n => n.Children("node")))
        {
            if (node.Value("ref") is { } reference && node.Value("pin") is { } pin && node.Value("pinfunction") is { Length: > 0 } function) pinNames[(reference, pin)] = function;
        }
        var nets = ImmutableArray.CreateBuilder<KiCadNet>();
        var names = new HashSet<string>();
        foreach (var net in root.Child("nets")?.Children("net") ?? [])
        {
            var name = net.Value("name") ?? $"Net-{net.Value("code")}";
            var nodes = net.Children("node")
                .Select(n => (Reference: n.Value("ref") ?? "", Pin: n.Value("pin") ?? ""))
                .Where(p => p.Reference.Length > 0 && p.Pin.Length > 0)
                .Distinct()
                .ToImmutableArray();
            if (nodes.Length < 2) continue;
            var unique = name;
            for (var i = 2; !names.Add(unique); ++i) unique = $"{name}_{i}";
            nets.Add(new(unique, nodes));
        }
        return new(components.ToImmutable(), nets.ToImmutable()) { PinNames = pinNames.ToImmutable() };
    }

    /// <summary>Writes a project's schematic as a KiCad netlist (footprints are empty until layouts assign them).</summary>
    public static string Write(Project project)
    {
        var s = project.Schematic;
        var sb = new StringBuilder();
        sb.Append("(export (version \"E\")\n");
        sb.Append($"  (design\n    (source {SExpr.Quote(project.Name)})\n    (tool \"CheeseBoard\"))\n");
        sb.Append("  (components");
        foreach (var c in s.Components.OrderBy(c => c.Designator, DesignatorComparer.Instance))
        {
            var part = project.FindPart(c.PartId);
            sb.Append($"\n    (comp (ref {SExpr.Quote(c.Designator)})\n      (value {SExpr.Quote(c.Value)})\n      (footprint \"\")");
            sb.Append($"\n      (libsource (lib \"cheeseboard\") (part {SExpr.Quote(part?.Name ?? c.PartId)}) (description {SExpr.Quote(part?.Description ?? "")})))");
        }
        sb.Append(")\n  (nets");
        var code = 1;
        foreach (var net in SchematicNetlist.Compute(project).Nets)
        {
            sb.Append($"\n    (net (code {SExpr.Quote(code++.ToString(CultureInfo.InvariantCulture))}) (name {SExpr.Quote(net.Name)})");
            foreach (var pin in net.Pins)
            {
                var component = s.Find(pin.Component)!;
                var name = project.FindPart(component.PartId)?.Symbol.FindPin(pin.Pin)?.Name ?? pin.Pin;
                sb.Append($"\n      (node (ref {SExpr.Quote(component.Designator)}) (pin {SExpr.Quote(pin.Pin)}) (pinfunction {SExpr.Quote(name)}))");
            }
            sb.Append(')');
        }
        sb.Append("))\n");
        return sb.ToString();
    }
}

/// <summary>The KiCad netlist as an exporter.</summary>
public sealed class KiCadNetlistExporter : IExporter
{
    public string Id => "kicad";

    public string Name => "KiCad netlist";

    public string Extension => ".net";

    public ExportResult Export(Project project) => new(KiCadNetlist.Write(project), []);
}
