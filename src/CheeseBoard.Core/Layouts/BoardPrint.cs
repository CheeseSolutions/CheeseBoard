using System.Globalization;
using System.Security;
using System.Text;
using CheeseBoard.Core.Documents;
using CheeseBoard.Core.Geometry;

namespace CheeseBoard.Core.Layouts;

/// <summary>
/// A printable build sheet of a layout as SVG at 1:1 (millimetres): the component side and, beside it, the solder side
/// mirrored as you see it when soldering, both with hole labels, in black line art for any printer. On a stripboard the solder side has
/// the strips, and both sides the cuts as crosses; on a PCB it has the bottom layer's copper;
/// a breadboard has one side, with its wires in their colours, and a list of them. A 10 mm bar checks
/// the print's scale (print at 100%, not "fit to page").
/// </summary>
public static class BoardPrint
{
    private const double Margin = 12;
    private const double Gap = 16;
    private const double LabelBand = 5;
    private const double ListColumn = 50;

    public static string Svg(Project project, Layout layout)
    {
        var board = layout.Board;
        var pitch = board.Pitch / 1e6;
        var width = (board.Columns + 1) * pitch + LabelBand;
        var height = (board.Rows + 1) * pitch + LabelBand;
        // A breadboard has no solder side, but a list of wires to put in.
        var bread = layout.Kind == LayoutKind.Breadboard;
        var wires = bread ? layout.Wires.OfType<Jumper>().ToList() : [];
        var listColumns = Math.Max(1, (int)(width / ListColumn));
        var listHeight = wires.Count == 0 ? 0 : 8 + Math.Ceiling(wires.Count / (double)listColumns) * 4;
        var pageWidth = 2 * Margin + (bread ? width : 2 * width + Gap);
        var pageHeight = Margin + 10 + height + 22 + listHeight;
        var parts = BoardAnalysis.PlacedParts(project, layout).ToList();
        var svg = new StringBuilder();
        svg.Append(F($"<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"{pageWidth:0.###}mm\" height=\"{pageHeight:0.###}mm\" viewBox=\"0 0 {pageWidth:0.###} {pageHeight:0.###}\" font-family=\"sans-serif\">\n"));
        svg.Append(F($"<rect width=\"{pageWidth:0.###}\" height=\"{pageHeight:0.###}\" fill=\"white\"/>\n"));
        Text(svg, Margin, Margin - 4, 4, $"{project.Name}: {layout.Name}", "start", bold: true);
        Text(svg, Margin, Margin + 1, 2.6, F($"{(layout.Kind == LayoutKind.Breadboard ? $"{board.Columns} columns" : $"{board.Columns} × {board.Rows} holes")}, {board.Columns * pitch:0.#} × {board.Rows * pitch:0.#} mm, {pitch:0.##} mm pitch") + Wiring(layout) + Drills(layout), "start");
        var top = Margin + 10;
        var analysis = wires.Count > 0 ? BoardAnalysis.Analyze(project, layout) : null;
        var colours = analysis is null ? null : WireColours.Of(layout, analysis);
        Side(svg, project, layout, parts, colours, Margin, top, mirrored: false);
        if (!bread) Side(svg, project, layout, parts, colours, Margin + width + Gap, top, mirrored: true);
        if (analysis is not null && colours is not null)
        {
            Text(svg, Margin + LabelBand, top + height + 6, 3, "Wires", "start", bold: true);
            var perColumn = (int)Math.Ceiling(wires.Count / (double)listColumns);
            for (var i = 0; i < wires.Count; ++i)
            {
                var (x, y0) = (Margin + LabelBand + (i / perColumn * ListColumn), top + height + 11 + (i % perColumn * 4));
                svg.Append(F($"<rect x=\"{x:0.###}\" y=\"{y0 - 1.6:0.###}\" width=\"4\" height=\"1.6\" fill=\"{colours[wires[i].Id]}\" stroke=\"black\" stroke-width=\"0.15\"/>\n"));
                var net = string.Join(" + ", analysis.NetsAt(wires[i].A).Order(StringComparer.Ordinal));
                Text(svg, x + 5.5, y0, 2.2, $"J{i + 1}  {layout.HoleLabel(wires[i].A)} – {layout.HoleLabel(wires[i].B)}  {net}", "start");
            }
        }
        // The scale check.
        var y = top + height + 10 + listHeight;
        svg.Append(F($"<path d=\"M{Margin:0.###},{y:0.###} h10 M{Margin:0.###},{y - 1.5:0.###} v3 M{Margin + 10:0.###},{y - 1.5:0.###} v3\" stroke=\"black\" stroke-width=\"0.3\" fill=\"none\"/>\n"));
        Text(svg, Margin + 12, y + 1, 2.6, "10 mm: print at 100% (actual size) and check this bar", "start");
        svg.Append("</svg>\n");
        return svg.ToString();
    }

    // What to cut to length and to drill, on a stripboard.
    private static string Wiring(Layout layout) => layout.Kind == LayoutKind.Pcb
        ? F($"; {(layout.PcbRules.Layers > 1 ? "two copper layers" : "one copper layer")}, {layout.Wires.Count(w => w is Via)} vias, {layout.Wires.Count(w => w is Jumper)} links")
        : layout.Kind != LayoutKind.Stripboard ? ""
        : F($"; {layout.Wires.Count(w => w is Jumper)} links, {layout.Wires.Count(w => w is TrackCut)} cuts (×)");

    private static string Drills(Layout layout) => string.Concat(layout.Wires.OfType<MountingHole>().GroupBy(h => h.Size).OrderBy(g => g.First().Drill)
        .Select(g => F($"; {g.Count()} × {g.First().Drill:0.#} mm holes for {g.First().Name} screws")));

    // Without colours the jumpers are dashed black lines.
    private static void Side(StringBuilder svg, Project project, Layout layout, List<PlacedPart> parts, IReadOnlyDictionary<ElementId, string>? colours, double left, double top, bool mirrored)
    {
        var board = layout.Board;
        var pitch = board.Pitch / 1e6;
        double X(double column) => left + LabelBand + ((mirrored ? board.Columns - 1 - column : column) + 0.5) * pitch;
        double Y(double row) => top + LabelBand + (row + 0.5) * pitch;
        Text(svg, left + LabelBand, top - 1.5, 3, mirrored ? "Solder side (seen from below)" : layout.Kind == LayoutKind.Breadboard ? "Breadboard" : "Component side", "start", bold: true);

        svg.Append(F($"<rect x=\"{X(mirrored ? board.Columns - 0.5 : -0.5):0.###}\" y=\"{Y(-0.5):0.###}\" width=\"{board.Columns * pitch:0.###}\" height=\"{board.Rows * pitch:0.###}\" rx=\"1\" fill=\"none\" stroke=\"black\" stroke-width=\"0.3\"/>\n"));
        for (var c = 0; c < board.Columns; ++c)
        {
            if (c % 5 == 4 || c == 0) Text(svg, X(c), Y(-0.5) - 1, 1.8, (c + 1).ToString(CultureInfo.InvariantCulture), "middle");
        }
        for (var r = 0; r < board.Rows; ++r)
        {
            Text(svg, left + LabelBand - 2, Y(r) + 0.6, 1.8, layout.RowLabel(r), "middle");
        }
        if (layout.Kind == LayoutKind.Breadboard)
        {
            var (groove, end) = (Y(Breadboard.UpperRow + Breadboard.HalfRows - 0.25), Y(Breadboard.LowerRow - 0.75));
            svg.Append(F($"<rect x=\"{X(-0.5):0.###}\" y=\"{groove:0.###}\" width=\"{board.Columns * pitch:0.###}\" height=\"{end - groove:0.###}\" fill=\"#e4e4e4\"/>\n"));
            foreach (var row in Breadboard.RailRows)
            {
                var y = Y(row + (Breadboard.IsPlus(row) ? -0.4 : 0.4));
                svg.Append(F($"<path d=\"M{X(0):0.###},{y:0.###} H{X(board.Columns - 1):0.###}\" stroke=\"{(Breadboard.IsPlus(row) ? "#d8423a" : "#2f5fb8")}\" stroke-width=\"0.25\"/>\n"));
            }
        }
        if (mirrored)
        {
            foreach (var strip in BoardConductors.Of(layout).Pieces)
            {
                var (x0, x1) = (X(strip[0].X), X(strip[^1].X));
                svg.Append(F($"<rect x=\"{Math.Min(x0, x1) - 0.45 * pitch:0.###}\" y=\"{Y(strip[0].Y) - 0.31 * pitch:0.###}\" width=\"{Math.Abs(x1 - x0) + 0.9 * pitch:0.###}\" height=\"{0.62 * pitch:0.###}\" fill=\"#d6d6d6\"/>\n"));
            }
        }
        if (mirrored && layout.Kind == LayoutKind.Pcb) Copper(svg, BoardAnalysis.Analyze(project, layout).Copper!, X, Y);
        var drilled = layout.Wires.OfType<MountingHole>().SelectMany(h => h.Drilled).ToHashSet();
        var holes = new StringBuilder();
        for (var r = 0; r < board.Rows; ++r)
        {
            for (var c = 0; c < board.Columns; ++c)
            {
                if (layout.Kind != LayoutKind.Pcb && layout.HasHole(new(c, r)) && !drilled.Contains(new(c, r))) holes.Append(F($"M{X(c) - 0.35:0.###},{Y(r):0.###} a0.35,0.35 0 1,0 0.7,0 a0.35,0.35 0 1,0 -0.7,0 "));
            }
        }
        svg.Append(F($"<path d=\"{holes}\" fill=\"#bbbbbb\"/>\n"));
        foreach (var screw in layout.Wires.OfType<MountingHole>())
        {
            // The hole to drill, its middle to centre the drill on, and what the screw's head covers.
            var (x, y) = (X(screw.At.X), Y(screw.At.Y));
            svg.Append(F($"<circle cx=\"{x:0.###}\" cy=\"{y:0.###}\" r=\"{screw.Drill / 2:0.###}\" fill=\"white\" stroke=\"black\" stroke-width=\"0.3\"/>\n"));
            svg.Append(F($"<path d=\"M{x - 0.8:0.###},{y:0.###} h1.6 M{x:0.###},{y - 0.8:0.###} v1.6\" stroke=\"black\" stroke-width=\"0.15\"/>\n"));
            svg.Append(F($"<circle cx=\"{x:0.###}\" cy=\"{y:0.###}\" r=\"{screw.Head / 2:0.###}\" fill=\"none\" stroke=\"#888888\" stroke-width=\"0.15\" stroke-dasharray=\"0.6,0.6\"/>\n"));
        }
        foreach (var cut in layout.Wires.OfType<TrackCut>())
        {
            var (x, y) = (X(cut.Hole.X), Y(cut.Hole.Y));
            svg.Append(F($"<path d=\"M{x - 0.8:0.###},{y - 0.8:0.###} l1.6,1.6 m0,-1.6 l-1.6,1.6\" stroke=\"black\" stroke-width=\"{(mirrored ? 0.5 : 0.3):0.###}\" fill=\"none\"/>\n"));
        }

        if (mirrored)
        {
            foreach (var trace in layout.Wires.OfType<Trace>())
            {
                var d = string.Join(" ", trace.Path.Select((p, i) => F($"{(i == 0 ? 'M' : 'L')}{X(p.X):0.###},{Y(p.Y):0.###}")));
                svg.Append(trace.Path.Length == 1
                    ? F($"<circle cx=\"{X(trace.Path[0].X):0.###}\" cy=\"{Y(trace.Path[0].Y):0.###}\" r=\"0.9\" fill=\"black\"/>\n")
                    : $"<path d=\"{d}\" fill=\"none\" stroke=\"black\" stroke-width=\"0.7\" stroke-linecap=\"round\" stroke-linejoin=\"round\"/>\n");
            }
            foreach (var jumper in layout.Wires.OfType<Jumper>())
            {
                foreach (var end in jumper.Holes) svg.Append(F($"<circle cx=\"{X(end.X):0.###}\" cy=\"{Y(end.Y):0.###}\" r=\"0.7\" fill=\"none\" stroke=\"black\" stroke-width=\"0.3\"/>\n"));
            }
            // Leads seen from below: a ring each, with the part's designator by its first pad.
            foreach (var part in parts)
            {
                foreach (var pad in layout.Kind == LayoutKind.Pcb ? [] : part.Pads) svg.Append(F($"<circle cx=\"{X(pad.Hole.X):0.###}\" cy=\"{Y(pad.Hole.Y):0.###}\" r=\"0.8\" fill=\"white\" stroke=\"black\" stroke-width=\"0.35\"/>\n"));
                if (part.Footprint.IsWires)
                {
                    Wires(part);
                    continue;
                }
                var body = part.Body;
                Text(svg, X(body.Center.X), Y(body.Center.Y) + 0.7, 1.9, part.Component.Designator, "middle", colour: layout.Kind == LayoutKind.Pcb ? "#2060c0" : "#666666");
            }
            return;
        }
        // Under the parts, whose names stay readable.
        foreach (var jumper in layout.Wires.OfType<Jumper>())
        {
            var line = F($"M{X(jumper.A.X):0.###},{Y(jumper.A.Y):0.###} L{X(jumper.B.X):0.###},{Y(jumper.B.Y):0.###}");
            if (colours is null)
            {
                svg.Append($"<path d=\"{line}\" stroke=\"black\" stroke-width=\"0.6\" stroke-dasharray=\"1.2,0.6\" stroke-linecap=\"round\"/>\n");
            }
            else
            {
                // A black edge, so light wires show on white paper.
                svg.Append($"<path d=\"{line}\" stroke=\"black\" stroke-width=\"1\" stroke-linecap=\"round\"/>\n");
                svg.Append($"<path d=\"{line}\" stroke=\"{colours[jumper.Id]}\" stroke-width=\"0.7\" stroke-linecap=\"round\"/>\n");
            }
        }

        // An off-board part's wires: each hole with whose it is.
        void Wires(PlacedPart part)
        {
            foreach (var pad in part.Pads)
            {
                if (!mirrored) svg.Append(F($"<circle cx=\"{X(pad.Hole.X):0.###}\" cy=\"{Y(pad.Hole.Y):0.###}\" r=\"0.9\" fill=\"none\" stroke=\"black\" stroke-width=\"0.4\"/>\n"));
                Text(svg, X(pad.Hole.X), Y(pad.Hole.Y) - 1.15, 1.5, $"{part.Component.Designator} {FootprintGenerators.WireName(pad.Pad)}", "middle", colour: mirrored ? "#666666" : "black");
            }
        }

        foreach (var part in parts)
        {
            if (part.Footprint.IsWires)
            {
                Wires(part);
                continue;
            }
            var body = part.Body;
            var (x0, x1) = (X(body.Min.X), X(body.Max.X));
            svg.Append(F($"<rect x=\"{Math.Min(x0, x1):0.###}\" y=\"{Y(body.Min.Y):0.###}\" width=\"{Math.Abs(x1 - x0):0.###}\" height=\"{(body.Max.Y - body.Min.Y) * pitch:0.###}\" rx=\"0.6\" fill=\"none\" stroke=\"black\" stroke-width=\"0.3\"/>\n"));
            foreach (var pad in part.Pads)
            {
                var square = pad.Pad.Name is "1" or "+" || part.Pads.First().Pad == pad.Pad && part.Footprint.Pads.Length > 2;
                svg.Append(square
                    ? F($"<rect x=\"{X(pad.Hole.X) - 0.75:0.###}\" y=\"{Y(pad.Hole.Y) - 0.75:0.###}\" width=\"1.5\" height=\"1.5\" fill=\"none\" stroke=\"black\" stroke-width=\"0.3\"/>\n")
                    : F($"<circle cx=\"{X(pad.Hole.X):0.###}\" cy=\"{Y(pad.Hole.Y):0.###}\" r=\"0.75\" fill=\"none\" stroke=\"black\" stroke-width=\"0.3\"/>\n"));
            }
            // Along the body's long side, small enough to fit in it; long values (a signal's settings) are left out.
            var value = part.Component.Value;
            var label = value.Length is > 0 and <= 8 ? $"{part.Component.Designator} {value}" : part.Component.Designator;
            var (w, h) = ((body.Max.X - body.Min.X) * pitch, (body.Max.Y - body.Min.Y) * pitch);
            var vertical = h > w * 1.3;
            var length = vertical ? h : w;
            var size = Math.Clamp(length / Math.Max(label.Length, 3) * 1.6, 1.2, 2.2);
            var (cx, cy) = (X(body.Center.X), Y(body.Center.Y));
            if (vertical)
            {
                svg.Append(F($"<g transform=\"rotate(-90 {cx:0.###} {cy:0.###})\">"));
                Text(svg, cx, cy + size * 0.35, size, label, "middle");
                svg.Append("</g>\n");
            }
            else
            {
                Text(svg, cx, cy + size * 0.35, size, label, "middle");
            }
        }
        var index = 0;
        foreach (var jumper in layout.Wires.OfType<Jumper>())
        {
            ++index;
            var mid = new Vec2((jumper.A.X + jumper.B.X) / 2.0, (jumper.A.Y + jumper.B.Y) / 2.0);
            Text(svg, X(mid.X) + 1.2, Y(mid.Y) - 0.8, 1.6, F($"J{index}"), "start");
        }
    }

    // The bottom layer: its fill in grey, tracks and pads in black. What is drilled is left white.
    private static void Copper(StringBuilder svg, PcbCopper copper, Func<double, double> x, Func<double, double> y)
    {
        var (rules, board, pitch) = (copper.Rules, copper.Layout.Board, Units.ToMm(Units.StandardPitch));
        void Item(CopperItem item, double wider, string colour)
        {
            var ((ax, ay), (bx, by)) = ((x(item.A.X / pitch), y(item.A.Y / pitch)), (x(item.B.X / pitch), y(item.B.Y / pitch)));
            var r = item.Radius + wider;
            svg.Append(item.IsSquare ? F($"<rect x=\"{ax - r:0.###}\" y=\"{ay - r:0.###}\" width=\"{2 * r:0.###}\" height=\"{2 * r:0.###}\" fill=\"{colour}\"/>\n")
                : item.A == item.B ? F($"<circle cx=\"{ax:0.###}\" cy=\"{ay:0.###}\" r=\"{r:0.###}\" fill=\"{colour}\"/>\n")
                : F($"<path d=\"M{ax:0.###},{ay:0.###} L{bx:0.###},{by:0.###}\" stroke=\"{colour}\" stroke-width=\"{2 * r:0.###}\" stroke-linecap=\"round\"/>\n"));
        }
        var items = Enumerable.Range(0, copper.Items.Count).Where(i => copper.Items[i].IsOn(CopperLayer.Bottom)).ToList();
        if (rules.Pour(CopperLayer.Bottom) is { } net)
        {
            const string fill = "#c4c4c4";
            var edge = 0.5 - (Units.ToMm(PcbRules.EdgeClearance) / pitch);
            var (x0, x1) = (x(-edge), x(board.Columns - 1 + edge));
            svg.Append(F($"<rect x=\"{Math.Min(x0, x1):0.###}\" y=\"{y(-edge):0.###}\" width=\"{Math.Abs(x1 - x0):0.###}\" height=\"{y(board.Rows - 1 + edge) - y(-edge):0.###}\" fill=\"{fill}\"/>\n"));
            var mine = items.ToLookup(i => copper.NetsOf(copper.Group(i)).Contains(net));
            foreach (var screw in copper.Screws) Item(screw, 0, "white");
            foreach (var i in mine[false]) Item(copper.Items[i], Units.ToMm(rules.Clearance), "white");
            foreach (var i in mine[true].Where(i => copper.Items[i].Drill > 0)) Item(copper.Items[i], Units.ToMm(PcbRules.ThermalGap), "white");
            foreach (var i in mine[true].Where(i => copper.Items[i].Drill > 0))
            {
                var item = copper.Items[i];
                var reach = item.Radius + Units.ToMm(PcbRules.ThermalGap);
                foreach (var arm in (Vec2[])[new(reach, 0), new(0, reach)]) Item(new(CopperLayer.Bottom, item.A - arm, item.A + arm, Units.ToMm(PcbRules.SpokeWidth) / 2, false, 0, null, null), 0, fill);
            }
        }
        foreach (var i in items) Item(copper.Items[i], 0, "black");
        foreach (var i in items.Where(i => copper.Items[i].Drill > 0)) Item(copper.Items[i] with { Radius = copper.Items[i].Drill / 2, IsSquare = false }, 0, "white");
    }

    private static void Text(StringBuilder svg, double x, double y, double size, string text, string anchor, bool bold = false, string colour = "black") =>
        svg.Append(F($"<text x=\"{x:0.###}\" y=\"{y:0.###}\" font-size=\"{size:0.###}\" text-anchor=\"{anchor}\" fill=\"{colour}\"{(bold ? " font-weight=\"bold\"" : "")}>{SecurityElement.Escape(text)}</text>\n"));

    private static string F(FormattableString s) => s.ToString(CultureInfo.InvariantCulture);
}
