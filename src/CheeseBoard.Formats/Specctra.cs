using System.Collections.Immutable;
using System.Globalization;
using System.Text;
using CheeseBoard.Core.Connectivity;
using CheeseBoard.Core.Documents;
using CheeseBoard.Core.Geometry;
using CheeseBoard.Core.Layouts;

namespace CheeseBoard.Formats;

/// <summary>
/// Specctra files, the way to an outside autorouter such as Freerouting: a PCB goes out as a design (.dsn) and its tracks
/// and vias come back as a session (.ses). The user's own tracks go along as protected wires; the autorouter's do not, they
/// are what is to be made.
/// </summary>
public static class Specctra
{
    private const string Top = "F.Cu", Bottom = "B.Cu";
    private const string ViaName = "Via";

    /// <summary>The design file of a PCB layout.</summary>
    /// <exception cref="ArgumentException">The layout is not a PCB.</exception>
    public static string Design(Project project, Layout layout)
    {
        var netlist = SchematicNetlist.Compute(project);
        var start = Autorouter.RipUp(project, layout);
        var analysis = BoardAnalysis.Analyze(project, start);
        if (analysis.Copper is not { } copper) throw new ArgumentException($"{layout.Name} is not a PCB", nameof(layout));
        var rules = layout.PcbRules;
        var layers = rules.CopperLayers.Reverse().Select(LayerName).ToList();
        var s = new StringBuilder();
        s.Append(CultureInfo.InvariantCulture, $"(pcb {Name(project.Name)}\n  (parser\n    (string_quote \")\n    (space_in_quoted_tokens on)\n    (host_cad \"CheeseBoard\")\n    (host_version \"1\")\n  )\n  (resolution um 10)\n  (unit um)\n");

        // The board, its copper layers and rules.
        s.Append("  (structure\n");
        for (var i = 0; i < layers.Count; ++i) s.Append(CultureInfo.InvariantCulture, $"    (layer {layers[i]}\n      (type signal)\n      (property\n        (index {i})\n      )\n    )\n");
        var half = Units.StandardPitch / 2;
        var (right, down) = ((layout.Board.Columns * Units.StandardPitch) - half, (layout.Board.Rows * Units.StandardPitch) - half);
        string Frame(long inset) => string.Join(" ", ((Point[])[new(-half + inset, -half + inset), new(right - inset, -half + inset), new(right - inset, down - inset), new(-half + inset, down - inset), new(-half + inset, -half + inset)]).Select(At));
        s.Append(CultureInfo.InvariantCulture, $"    (boundary\n      (path pcb 0 {Frame(0)})\n    )\n");
        foreach (var layer in rules.CopperLayers)
        {
            if (rules.Pour(layer) is { } pour) s.Append(CultureInfo.InvariantCulture, $"    (plane {Name(pour)} (polygon {LayerName(layer)} 0 {Frame(PcbRules.EdgeClearance)}))\n");
        }
        foreach (var screw in copper.Screws)
        {
            foreach (var layer in layers) s.Append(CultureInfo.InvariantCulture, $"    (keepout \"\" (circle {layer} {Um(Units.FromMm(2 * screw.Radius))} {At(Nm(screw.A))}))\n");
        }
        if (layers.Count > 1) s.Append(CultureInfo.InvariantCulture, $"    (via {ViaName})\n");
        s.Append(CultureInfo.InvariantCulture, $"    (rule\n      (width {Um(rules.TrackWidth)})\n      (clearance {Um(rules.Clearance)})\n    )\n  )\n");

        // Every part gets an image of its own, already turned: nothing depends on how a router turns them.
        var (placement, library, stacks) = (new StringBuilder(), new StringBuilder(), new SortedDictionary<string, string>(StringComparer.Ordinal));
        var pins = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        void Component(string reference, IEnumerable<(string Pin, CopperItem Item, string? Net)> pads)
        {
            var id = Name(reference);
            placement.Append(CultureInfo.InvariantCulture, $"    (component {id}\n      (place {id} 0 0 front 0)\n    )\n");
            library.Append(CultureInfo.InvariantCulture, $"    (image {id}\n");
            var used = new HashSet<string>(StringComparer.Ordinal);
            foreach (var (name, item, net) in pads)
            {
                var pin = name;
                for (var n = 2; !used.Add(pin); ++n) pin = $"{name}@{n}";
                var size = Units.FromMm(2 * item.Radius);
                var stack = $"{(item.IsSquare ? "Rect" : "Round")}Pad_{Um(size)}_um";
                var h = Um(size / 2);
                stacks[stack] = string.Concat(layers.Select(l => item.IsSquare ? $"      (shape (rect {l} -{h} -{h} {h} {h}))\n" : $"      (shape (circle {l} {Um(size)}))\n"));
                library.Append(CultureInfo.InvariantCulture, $"      (pin {stack} {Name(pin)} {At(Nm(item.A))})\n");
                if (net is null) continue;
                if (!pins.TryGetValue(net, out var list)) pins[net] = list = [];
                list.Add(Name($"{reference}-{pin}"));
            }
            library.Append("    )\n");
        }
        string? NetOf(int i) => copper.NetsOf(copper.Group(i)) is { Count: 1 } nets ? nets.First() : null;
        var netOfPin = netlist.Nets.SelectMany(n => n.Pins.Select(p => (p, n.Name))).ToDictionary(x => x.p, x => x.Name);
        var items = copper.Items.Select((item, i) => (Item: item, Index: i)).ToList();
        foreach (var part in analysis.Placed)
        {
            var nets = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var pin in part.Part.Symbol.Pins)
            {
                if (!netOfPin.TryGetValue(new(part.Component.Id, pin.Number), out var net)) continue;
                foreach (var pad in BoardAnalysis.PadsOf(part, pin.Number)) nets.TryAdd(pad.Name, net);
            }
            Component(part.Component.Designator, items.Where(x => x.Item.Pad?.Component == part.Component.Id).Select(x => (x.Item.Pad!.Pad.Name, x.Item, nets.GetValueOrDefault(x.Item.Pad.Pad.Name))));
        }
        var links = 0;
        foreach (var link in start.Wires.OfType<Jumper>()) Component($"LINK{++links}", items.Where(x => x.Item.Wire == link.Id).Select((x, n) => ($"{n + 1}", x.Item, NetOf(x.Index))));
        s.Append(CultureInfo.InvariantCulture, $"  (placement\n{placement}  )\n  (library\n{library}");
        foreach (var (stack, shapes) in stacks) s.Append(CultureInfo.InvariantCulture, $"    (padstack {stack}\n{shapes}      (attach off)\n    )\n");
        if (layers.Count > 1)
        {
            s.Append(CultureInfo.InvariantCulture, $"    (padstack {ViaName}\n{string.Concat(layers.Select(l => $"      (shape (circle {l} {Um(rules.ViaDiameter)}))\n"))}      (attach off)\n    )\n");
        }
        s.Append("  )\n  (network\n");
        foreach (var (net, list) in pins.OrderBy(p => p.Key, StringComparer.Ordinal)) s.Append(CultureInfo.InvariantCulture, $"    (net {Name(net)}\n      (pins {string.Join(" ", list)})\n    )\n");
        s.Append(CultureInfo.InvariantCulture, $"    (class default {string.Join(" ", pins.Keys.Order(StringComparer.Ordinal).Select(Name))}\n");
        if (layers.Count > 1) s.Append(CultureInfo.InvariantCulture, $"      (circuit\n        (use_via {ViaName})\n      )\n");
        s.Append(CultureInfo.InvariantCulture, $"      (rule\n        (width {Um(rules.TrackWidth)})\n        (clearance {Um(rules.Clearance)})\n      )\n    )\n  )\n  (wiring\n");
        foreach (var wire in start.Wires)
        {
            if (items.FirstOrDefault(x => x.Item.Wire == wire.Id) is not { Item: not null } first || NetOf(first.Index) is not { } net) continue;
            if (wire is PcbTrack track) s.Append(CultureInfo.InvariantCulture, $"    (wire (path {LayerName(track.Layer)} {Um(track.Width)} {string.Join(" ", track.Path.Select(At))}) (net {Name(net)}) (type protect))\n");
            else if (wire is Via via) s.Append(CultureInfo.InvariantCulture, $"    (via {ViaName} {At(via.At)} (net {Name(net)}) (type protect))\n");
        }
        return s.Append("  )\n)\n").ToString();
    }

    /// <summary>
    /// The tracks and vias of a session file, for <see cref="LayoutEdits.ReplaceAutoWires"/>. Those the layout has as its
    /// user's own are left out.
    /// </summary>
    /// <exception cref="FormatException">The text is no Specctra session.</exception>
    public static ImmutableArray<BoardWire> ReadSession(string text, Layout layout)
    {
        if (SExpr.Parse(text) is not SList { Head: "session" } session || session.Child("routes") is not { } routes) throw new FormatException("This is no Specctra session (.ses) file");
        var scale = Scale(routes.Child("resolution"));
        var wires = ImmutableArray.CreateBuilder<BoardWire>();
        var mine = layout.Wires.Where(w => w.Origin == WireOrigin.Manual).ToList();
        foreach (var net in routes.Child("network_out")?.Children("net") ?? [])
        {
            foreach (var wire in net.Children("wire"))
            {
                if (wire.Child("path") is not { Items.Count: >= 7 } path) continue;
                var layer = ((SAtom)path.Items[1]).Value switch { Top => CopperLayer.Top, Bottom => CopperLayer.Bottom, var other => throw new FormatException($"The session has an unknown layer, {other}") };
                var numbers = path.Items.Skip(2).Select(Number).ToList();
                var corners = new List<Point>();
                for (var i = 1; i + 1 < numbers.Count; i += 2)
                {
                    var at = new Point((long)Math.Round(numbers[i] * scale), (long)Math.Round(-numbers[i + 1] * scale));
                    if (corners.Count == 0 || corners[^1] != at) corners.Add(at);
                }
                if (corners.Count < 2) continue;
                var track = new PcbTrack(ElementId.New(), layer, [.. corners], (long)Math.Round(numbers[0] * scale), WireOrigin.Auto);
                if (!track.Segments.All(s => mine.OfType<PcbTrack>().Any(m => m.Layer == layer && m.Segments.Any(o => Covers(o, s))))) wires.Add(track);
            }
            foreach (var via in net.Children("via"))
            {
                if (via.Items.Count < 4) continue;
                var at = new Point((long)Math.Round(Number(via.Items[2]) * scale), (long)Math.Round(-Number(via.Items[3]) * scale));
                if (!mine.OfType<Via>().Any(v => Point.Distance(v.At, at) < 1000)) wires.Add(new Via(ElementId.New(), at, WireOrigin.Auto));
            }
        }
        return wires.ToImmutable();

        static double Number(SExpr e) => e is SAtom a && double.TryParse(a.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : throw new FormatException($"The session has {e} where a number belongs");

        // Both ends on the other segment, within a micrometre.
        static bool Covers((Point A, Point B) whole, (Point A, Point B) part) =>
            ((Point[])[part.A, part.B]).All(p => Math.Abs(Point.Distance(whole.A, p) + Point.Distance(p, whole.B) - Point.Distance(whole.A, whole.B)) < 1000);
    }

    // Nanometres per unit of the file: (resolution um 10) counts tenths of a micrometre.
    private static double Scale(SList? resolution)
    {
        if (resolution is not { Items.Count: >= 3 } || resolution.Items[1] is not SAtom unit || resolution.Items[2] is not SAtom per
            || !double.TryParse(per.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var steps) || steps <= 0)
        {
            throw new FormatException("The session does not say its resolution");
        }

        return unit.Value.ToLowerInvariant() switch { "um" => 1e3, "mm" => 1e6, "cm" => 1e7, "mil" => 25_400, "inch" => 25_400_000, var other => throw new FormatException($"The session has an unknown unit, {other}") } / steps;
    }

    private static string LayerName(CopperLayer layer) => layer == CopperLayer.Top ? Top : Bottom;

    private static Point Nm(Vec2 mm) => new(Units.FromMm(mm.X), Units.FromMm(mm.Y));

    private static string Um(long nm) => (nm / 1000.0).ToString("0.###", CultureInfo.InvariantCulture);

    // Y goes up in Specctra.
    private static string At(Point p) => $"{Um(p.X)} {Um(-p.Y)}";

    // Always quoted, and without the one character that cannot be.
    private static string Name(string text) => $"\"{text.Replace('"', '\'')}\"";
}
