using System.Collections.Immutable;
using System.Globalization;
using System.IO.Compression;
using System.Text;
using CheeseBoard.Core.Checks;
using CheeseBoard.Core.Documents;
using CheeseBoard.Core.Geometry;
using CheeseBoard.Core.Layouts;

namespace CheeseBoard.Formats;

/// <summary>One file of a PCB's production data.</summary>
public sealed record FabricationFile(string Name, string Text);

/// <summary>
/// A PCB's production data for any board house: copper, solder mask, silkscreen and outline as Gerber X2, the holes as
/// Excellon, in one zip. Positions are from the board's lower left corner. A filled layer is drawn as the board house's
/// machine sees it: the whole layer, less the clearances (clear polarity), then pads and tracks.
/// </summary>
public static class GerberExport
{
    private const double MaskMargin = 0.05;

    /// <summary>The files of a layout.</summary>
    /// <exception cref="ArgumentException">The layout is not a PCB.</exception>
    public static ImmutableArray<FabricationFile> Files(Project project, Layout layout)
    {
        var analysis = BoardAnalysis.Analyze(project, layout);
        if (analysis.Copper is not { } copper) throw new ArgumentException($"{layout.Name} is not a PCB", nameof(layout));
        var name = string.Concat(project.Name.Select(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' ? c : '-')).Trim('-');
        if (name.Length == 0) name = "board";
        var two = layout.PcbRules.Layers > 1;
        var files = ImmutableArray.CreateBuilder<FabricationFile>();
        if (two) files.Add(new($"{name}-F_Cu.gtl", Copper(copper, CopperLayer.Top)));
        files.Add(new($"{name}-B_Cu.gbl", Copper(copper, CopperLayer.Bottom)));
        if (two) files.Add(new($"{name}-F_Mask.gts", Mask(copper, "Top")));
        files.Add(new($"{name}-B_Mask.gbs", Mask(copper, "Bot")));
        files.Add(new($"{name}-F_Silkscreen.gto", Silk(copper, analysis, two)));
        files.Add(new($"{name}-Edge_Cuts.gm1", Outline(layout)));
        // Screw holes have no copper in them: on a board with plated holes they are a file of their own.
        if (two) files.Add(new($"{name}-PTH.drl", Drill(copper, copper.Items, plated: true)));
        if (!two) files.Add(new($"{name}-NPTH.drl", Drill(copper, copper.Items.Concat(copper.Screws), plated: false)));
        else if (copper.Screws.Count > 0) files.Add(new($"{name}-NPTH.drl", Drill(copper, copper.Screws, plated: false)));
        return files.ToImmutable();
    }

    /// <summary>What a person should know before ordering: anything unfinished or against the rules.</summary>
    public static ImmutableArray<string> Warnings(Project project, Layout layout)
    {
        var analysis = BoardAnalysis.Analyze(project, layout);
        List<string> warnings = [];
        if (!analysis.Unplaced.IsEmpty) warnings.Add($"{analysis.Unplaced.Length} part(s) are not on the board");
        var open = analysis.Nets.Count(n => !n.IsComplete);
        if (open > 0) warnings.Add($"{open} net(s) are not connected");
        var errors = analysis.Problems.Count(p => p.Severity == Severity.Error && p.Code is not "DRC011");
        if (errors > 0) warnings.Add($"{errors} design rule error(s)");
        return [.. warnings];
    }

    /// <summary>The files in a zip, as board houses take them.</summary>
    public static byte[] Zip(Project project, Layout layout)
    {
        using var stream = new MemoryStream();
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var file in Files(project, layout))
            {
                var entry = zip.CreateEntry(file.Name, CompressionLevel.Optimal);
                // The same board makes the same zip.
                entry.LastWriteTime = new DateTimeOffset(2000, 1, 1, 0, 0, 0, TimeSpan.Zero);
                using var writer = new StreamWriter(entry.Open(), new UTF8Encoding(false));
                writer.Write(file.Text);
            }
        }
        return stream.ToArray();
    }

    // Writes one Gerber file: apertures are defined when first used.
    private sealed class Plot
    {
        private readonly StringBuilder _head = new(), _body = new();
        private readonly Dictionary<string, int> _apertures = new(StringComparer.Ordinal);
        private readonly double _left, _bottom;
        private int _current;
        private bool _dark = true;
        private string _net = "";

        public Plot(Layout layout, string function, string polarity)
        {
            var pitch = Units.ToMm(Units.StandardPitch);
            (_left, _bottom) = (pitch / 2, (layout.Board.Rows - 0.5) * pitch);
            _head.Append("G04 CheeseBoard*\n%TF.GenerationSoftware,CheeseSolutions,CheeseBoard*%\n%TF.SameCoordinates,Original*%\n");
            _head.Append(CultureInfo.InvariantCulture, $"%TF.FileFunction,{function}*%\n%TF.FilePolarity,{polarity}*%\n%FSLAX46Y46*%\n%MOMM*%\n%LPD*%\nG01*\n");
        }

        // Millimetres with six decimals: whole nanometres.
        private string At(Vec2 p) => string.Create(CultureInfo.InvariantCulture, $"X{(long)Math.Round((p.X + _left) * 1e6)}Y{(long)Math.Round((_bottom - p.Y) * 1e6)}");

        public void Polarity(bool dark)
        {
            if (dark == _dark) return;
            _dark = dark;
            _body.Append(dark ? "%LPD*%\n" : "%LPC*%\n");
        }

        public void Net(string? net, PlacedPad? pad = null)
        {
            var attributes = (net is null ? "" : $"%TO.N,{Escape(net)}*%\n") + (pad is null ? "" : $"%TO.P,{Escape(pad.Designator)},{Escape(pad.Pad.Name)}*%\n");
            if (attributes == _net) return;
            if (_net.Length > 0) _body.Append("%TD*%\n");
            _body.Append(attributes);
            _net = attributes;
        }

        private void Use(string shape, string function)
        {
            var key = $"{function}|{shape}";
            if (!_apertures.TryGetValue(key, out var d))
            {
                _apertures[key] = d = 10 + _apertures.Count;
                _head.Append(CultureInfo.InvariantCulture, $"%TA.AperFunction,{function}*%\n%ADD{d}{shape}*%\n%TD*%\n");
            }
            if (d != _current) _body.Append(CultureInfo.InvariantCulture, $"D{d}*\n");
            _current = d;
        }

        private static string Round(double diameter) => string.Create(CultureInfo.InvariantCulture, $"C,{diameter:0.000000}");

        public void Item(CopperItem item, double wider, string function)
        {
            var size = 2 * (item.Radius + wider);
            if (item.IsSquare || item.A == item.B)
            {
                Use(item.IsSquare ? string.Create(CultureInfo.InvariantCulture, $"R,{size:0.000000}X{size:0.000000}") : Round(size), function);
                _body.Append(At(item.A)).Append("D03*\n");
                return;
            }
            Line([item.A, item.B], size, function);
        }

        public void Line(IReadOnlyList<Vec2> path, double width, string function)
        {
            Use(Round(width), function);
            for (var i = 0; i < path.Count; ++i) _body.Append(At(path[i])).Append(i == 0 ? "D02*\n" : "D01*\n");
        }

        public void Arc(Vec2 to, Vec2 fromToCentre) =>
            _body.Append(CultureInfo.InvariantCulture, $"G75*\nG03*\n{At(to)}I{(long)Math.Round(fromToCentre.X * 1e6)}J{(long)Math.Round(-fromToCentre.Y * 1e6)}D01*\nG01*\n");

        public void Region(Vec2 min, Vec2 max)
        {
            _body.Append("G36*\n");
            foreach (var (p, i) in ((Vec2[])[min, new(max.X, min.Y), max, new(min.X, max.Y), min]).Select((p, i) => (p, i))) _body.Append(At(p)).Append(i == 0 ? "D02*\n" : "D01*\n");
            _body.Append("G37*\n");
        }

        public override string ToString()
        {
            Net(null);
            return $"{_head}{_body}M02*\n";
        }
    }

    // Commas, stars, percent signs and anything past ASCII have to be written by their code.
    private static string Escape(string text) =>
        string.Concat(text.Select(c => c is ',' or '*' or '%' or '\\' or < ' ' or > '~' ? string.Create(CultureInfo.InvariantCulture, $"\\u{(int)c:X4}") : c.ToString()));

    private static string Copper(PcbCopper copper, CopperLayer layer)
    {
        var rules = copper.Rules;
        var top = layer == CopperLayer.Top;
        var plot = new Plot(copper.Layout, top ? "Copper,L1,Top" : $"Copper,L{rules.Layers},Bot", "Positive");
        string? NetOf(int i) => copper.NetsOf(copper.Group(i)) is { Count: 1 } nets ? nets.First() : null;
        var items = Enumerable.Range(0, copper.Items.Count).Where(i => copper.Items[i].IsOn(layer)).ToList();
        if (rules.Pour(layer) is { } pour)
        {
            var (pitch, edge) = (Units.ToMm(Units.StandardPitch), Units.ToMm(PcbRules.EdgeClearance));
            var board = copper.Layout.Board;
            plot.Net(pour);
            plot.Region(new((-pitch / 2) + edge, (-pitch / 2) + edge), new(((board.Columns - 0.5) * pitch) - edge, ((board.Rows - 0.5) * pitch) - edge));
            plot.Net(null);
            plot.Polarity(dark: false);
            var mine = items.ToLookup(i => copper.NetsOf(copper.Group(i)).Contains(pour));
            foreach (var screw in copper.Screws) plot.Item(screw, 0, "NonConductor");
            foreach (var i in mine[false]) plot.Item(copper.Items[i], Units.ToMm(rules.Clearance), "NonConductor");
            var drilled = mine[true].Where(i => copper.Items[i].Drill > 0).ToList();
            foreach (var i in drilled) plot.Item(copper.Items[i], Units.ToMm(PcbRules.ThermalGap), "NonConductor");
            plot.Polarity(dark: true);
            plot.Net(pour);
            foreach (var i in drilled)
            {
                var item = copper.Items[i];
                var reach = item.Radius + Units.ToMm(PcbRules.ThermalGap) - 0.05;
                foreach (var arm in (Vec2[])[new(reach, 0), new(0, reach)]) plot.Line([item.A - arm, item.A + arm], Units.ToMm(PcbRules.SpokeWidth), "Conductor");
            }
        }
        foreach (var i in items)
        {
            var item = copper.Items[i];
            plot.Net(NetOf(i), item.Pad);
            plot.Item(item, 0, item.Pad is not null ? "ComponentPad" : item.Drill > 0.5 ? "ComponentPad" : item.Drill > 0 ? "ViaPad" : "Conductor");
        }
        return plot.ToString();
    }

    // Openings in the solder mask: pads and links; vias stay covered.
    private static string Mask(PcbCopper copper, string side)
    {
        var plot = new Plot(copper.Layout, $"Soldermask,{side}", "Negative");
        foreach (var item in copper.Items.Where(i => i.Layer is null && i.Drill > 0.5)) plot.Item(item, MaskMargin, "Material");
        foreach (var screw in copper.Screws) plot.Item(screw with { Radius = screw.Drill / 2 }, MaskMargin, "Material");
        return plot.ToString();
    }

    private static string Silk(PcbCopper copper, BoardAnalysis analysis, bool two)
    {
        var plot = new Plot(copper.Layout, "Legend,Top", "Positive");
        foreach (var stroke in PcbSilk.Of(copper.Layout, analysis.Placed)) plot.Line(stroke, PcbSilk.Width, "Material");
        // Wire links are put in like parts.
        foreach (var link in copper.Layout.Wires.OfType<Jumper>()) plot.Line([Mm(link.A), Mm(link.B)], PcbSilk.Width, "Material");
        // No ink on pads (with one layer there is no copper on this side, but a hole).
        plot.Polarity(dark: false);
        foreach (var item in copper.Items.Where(i => i.Layer is null && i.Drill > 0.5)) plot.Item(two ? item : item with { Radius = item.Drill / 2, IsSquare = false }, 0.15, "Material");
        foreach (var screw in copper.Screws) plot.Item(screw with { Radius = screw.Drill / 2 }, 0.15, "Material");
        return plot.ToString();

        static Vec2 Mm(GridPoint h) => new Vec2(h.X, h.Y) * Units.ToMm(Units.StandardPitch);
    }

    private static string Outline(Layout layout)
    {
        var plot = new Plot(layout, "Profile,NP", "Positive");
        var r = Units.ToMm(Units.StandardPitch) / 2;
        var (right, bottom) = (((layout.Board.Columns - 1) * 2 * r) + r, ((layout.Board.Rows - 1) * 2 * r) + r);
        // Counter-clockwise as seen (Y up) from the middle of the lower edge, the corners as in the 3D model.
        var middle = (right - r) / 2;
        plot.Line([new(middle, bottom), new(right - r, bottom)], 0.1, "Profile");
        plot.Arc(new(right, bottom - r), new(0, -r));
        plot.Line([new(right, bottom - r), new(right, 0)], 0.1, "Profile");
        plot.Arc(new(right - r, -r), new(-r, 0));
        plot.Line([new(right - r, -r), new(0, -r)], 0.1, "Profile");
        plot.Arc(new(-r, 0), new(0, r));
        plot.Line([new(-r, 0), new(-r, bottom - r)], 0.1, "Profile");
        plot.Arc(new(0, bottom), new(r, 0));
        plot.Line([new(0, bottom), new(middle, bottom)], 0.1, "Profile");
        return plot.ToString();
    }

    private static string Drill(PcbCopper copper, IEnumerable<CopperItem> items, bool plated)
    {
        var pitch = Units.ToMm(Units.StandardPitch);
        var bottom = (copper.Layout.Board.Rows - 0.5) * pitch;
        var text = new StringBuilder("M48\n; CheeseBoard\n; #@! TF.GenerationSoftware,CheeseSolutions,CheeseBoard\n");
        text.Append(plated ? "; #@! TF.FileFunction,Plated,1,2,PTH\n" : $"; #@! TF.FileFunction,NonPlated,1,{copper.Rules.Layers},NPTH\n").Append("FMAT,2\nMETRIC,TZ\n");
        var tools = items.Where(i => i.Drill > 0).GroupBy(i => Math.Round(i.Drill, 3)).OrderBy(g => g.Key).ToList();
        for (var i = 0; i < tools.Count; ++i) text.Append(CultureInfo.InvariantCulture, $"T{i + 1}C{tools[i].Key:0.000}\n");
        text.Append("%\nG90\nG05\n");
        for (var i = 0; i < tools.Count; ++i)
        {
            text.Append(CultureInfo.InvariantCulture, $"T{i + 1}\n");
            foreach (var at in tools[i].Select(h => h.A).Distinct().OrderBy(p => p.X).ThenBy(p => p.Y)) text.Append(CultureInfo.InvariantCulture, $"X{at.X + (pitch / 2):0.0###}Y{bottom - at.Y:0.0###}\n");
        }
        return text.Append("T0\nM30\n").ToString();
    }
}
