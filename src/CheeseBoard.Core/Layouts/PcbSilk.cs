using CheeseBoard.Core.Geometry;

namespace CheeseBoard.Core.Layouts;

/// <summary>
/// What is printed on a PCB's component side, as strokes in millimetres from the first hole: each part's outline, its
/// designator, a bar at a diode's cathode and a + at an electrolytic's. Drawn with one pen (<see cref="Width"/>), so any
/// board house's printer can make it; letters come from a small stroke font.
/// </summary>
public static class PcbSilk
{
    /// <summary>The pen's width.</summary>
    public const double Width = 0.15;

    public static IEnumerable<IReadOnlyList<Vec2>> Of(Layout layout, IReadOnlyList<PlacedPart> parts)
    {
        var pitch = Units.ToMm(Units.StandardPitch);
        // Where letters would be lost: on pads (with a little room) and on other letters.
        var taken = parts.SelectMany(p => p.Pads.Select(pad =>
        {
            var (at, r) = (new Vec2(pad.Hole.X, pad.Hole.Y) * pitch, (Units.ToMm(PcbRules.DrillOf(p.Footprint)) / 2) + Units.ToMm(layout.PcbRules.PadRing) + 0.25);
            return (Min: at - new Vec2(r, r), Max: at + new Vec2(r, r));
        })).ToList();
        var bodies = parts.SelectMany(p => p.Bodies).Select(b => (Min: b.Min * pitch, Max: b.Max * pitch)).ToList();
        var (least, most) = (new Vec2(-0.4, -0.4) * pitch, new Vec2(layout.Board.Columns - 0.6, layout.Board.Rows - 0.6) * pitch);
        foreach (var part in parts)
        {
            if (part.Footprint.IsWires)
            {
                // Each wire's hole with whose it is.
                foreach (var pad in part.Pads)
                {
                    var name = FootprintGenerators.WireName(pad.Pad);
                    var tag = part.Component.Designator + (name is ['+' or '-', ..] ? name : $".{name}");
                    var (where, high, turned) = Spot(tag, new Vec2(pad.Hole.X, pad.Hole.Y) * pitch, 1, 1, vertical: false);
                    foreach (var stroke in Text(tag, where, high, turned)) yield return stroke;
                }
                continue;
            }
            var body = part.Body;
            var (min, max) = (body.Min * pitch, body.Max * pitch);
            var centre = (min + max) / 2;
            var (w, h) = (max.X - min.X, max.Y - min.Y);
            // Round cans are round.
            var round = Math.Abs(w - h) < 0.3 && part.Footprint.Artwork.OfType<CircleArt>().Any(c => 2 * c.Radius * pitch > 0.85 * w);
            yield return round
                ? [.. Enumerable.Range(0, 33).Select(i => centre + (new Vec2(Math.Cos(i * Math.PI / 16), Math.Sin(i * Math.PI / 16)) * (w / 2)))]
                : [min, new(max.X, min.Y), max, new(min.X, max.Y), min];
            var pads = part.Pads.ToList();
            if (pads.Count == 2)
            {
                foreach (var pad in pads)
                {
                    var at = new Vec2(pad.Hole.X, pad.Hole.Y) * pitch;
                    var other = new Vec2(pads[pad == pads[0] ? 1 : 0].Hole.X, pads[pad == pads[0] ? 1 : 0].Hole.Y) * pitch;
                    var along = (other - at) / (other - at).Length;
                    if (pad.Pad.Matches("K"))
                    {
                        // Between the middle and the body's end on the cathode's side.
                        var bar = centre - (along * (0.3 * Math.Max(w, h)));
                        var side = new Vec2(along.Y, -along.X) * (Math.Min(w, h) / 2);
                        yield return [bar - side, bar + side];
                    }
                    else if (pad.Pad.Matches("+"))
                    {
                        // Beside the pad, across from the other one.
                        var plus = at + (new Vec2(along.Y, -along.X) * 1.6);
                        taken.Add((plus - new Vec2(0.7, 0.7), plus + new Vec2(0.7, 0.7)));
                        yield return [plus - new Vec2(0.5, 0), plus + new Vec2(0.5, 0)];
                        yield return [plus - new Vec2(0, 0.5), plus + new Vec2(0, 0.5)];
                    }
                }
            }
            var vertical = h > w * 1.3;
            var text = part.Component.Designator;
            var (spot, height, upright) = Spot(text, centre, w, h, vertical);
            foreach (var stroke in Text(text, spot, height, upright)) yield return stroke;
        }

        // In the body if there is room between its pads, else beside it; smaller if it must be.
        (Vec2 At, double Height, bool Vertical) Spot(string text, Vec2 centre, double w, double h, bool vertical)
        {
            (Vec2 At, double Height, bool Vertical) best = (centre, 1, vertical);
            var least0 = double.PositiveInfinity;
            var full = Math.Clamp(Math.Max(w, h) / Math.Max(1, text.Length) * 0.9, 0.8, 1.3);
            foreach (var size in (double[])[full, 0.8])
            {
                foreach (var turned in (bool[])[vertical, !vertical])
                {
                    var (length, high) = ((((text.Length * 6) - 2) * size / 6) + Width, size + Width);
                    var half = (turned ? new Vec2(high, length) : new Vec2(length, high)) / 2;
                    var (dx, dy) = ((w / 2) + half.X + 0.2, (h / 2) + half.Y + 0.2);
                    var (ix, iy) = (Math.Max(0, (w / 2) - half.X - 0.2), Math.Max(0, (h / 2) - half.Y - 0.2));
                    foreach (var (offset, far) in ((Vec2, double)[])[(new(0, 0), 0), (new(0, -iy), 0.1), (new(0, iy), 0.1), (new(-ix, 0), 0.1), (new(ix, 0), 0.1), (new(0, -dy), 1), (new(0, dy), 1), (new(-dx, 0), 1), (new(dx, 0), 1)])
                    {
                        var at = centre + offset;
                        var (a, b) = (at - half, at + half);
                        var cost = far + (turned == vertical ? 0 : 0.3) + (size < full ? 0.5 : 0) + (20 * taken.Sum(t => Overlap(a, b, t.Min, t.Max)));
                        if (far >= 1) cost += 4 * bodies.Sum(o => Overlap(a, b, o.Min, o.Max));
                        if (a.X < least.X || a.Y < least.Y || b.X > most.X || b.Y > most.Y) cost += 50;
                        if (cost >= least0) continue;
                        (best, least0) = ((at, size, turned), cost);
                    }
                }
            }
            var (l, t0) = ((((text.Length * 6) - 2) * best.Height / 6) + Width, best.Height + Width);
            var room = (best.Vertical ? new Vec2(t0, l) : new Vec2(l, t0)) / 2;
            taken.Add((best.At - room, best.At + room));
            return best;
        }
    }

    private static double Overlap(Vec2 a, Vec2 b, Vec2 c, Vec2 d) =>
        Math.Max(0, Math.Min(b.X, d.X) - Math.Max(a.X, c.X)) * Math.Max(0, Math.Min(b.Y, d.Y) - Math.Max(a.Y, c.Y));

    /// <summary>A text's strokes round a middle; vertical reads upwards.</summary>
    public static IEnumerable<IReadOnlyList<Vec2>> Text(string text, Vec2 centre, double height, bool vertical = false)
    {
        var unit = height / 6;
        var length = ((text.Length * 6) - 2) * unit;
        for (var i = 0; i < text.Length; ++i)
        {
            if (!Glyphs.TryGetValue(char.ToUpperInvariant(text[i]), out var glyph)) continue;
            foreach (var stroke in glyph.Split('|'))
            {
                yield return [.. stroke.Split(' ').Select(p =>
                {
                    var local = new Vec2((((p[0] - '0') + (i * 6)) * unit) - (length / 2), ((p[1] - '0') * unit) - (height / 2));
                    return centre + (vertical ? new Vec2(local.Y, -local.X) : local);
                })];
            }
        }
    }

    // Letters on a grid four wide and six high, Y down: the pen's stops as xy pairs, | lifts it.
    private static readonly Dictionary<char, string> Glyphs = new()
    {
        ['A'] = "06 02 20 42 46|04 44",
        ['B'] = "06 00 30 41 42 33 03|33 44 45 36 06",
        ['C'] = "41 30 10 01 05 16 36 45",
        ['D'] = "06 00 20 42 44 26 06",
        ['E'] = "40 00 06 46|03 33",
        ['F'] = "40 00 06|03 33",
        ['G'] = "41 30 10 01 05 16 36 45 43 23",
        ['H'] = "00 06|40 46|03 43",
        ['I'] = "10 30|20 26|16 36",
        ['J'] = "40 45 36 16 05",
        ['K'] = "00 06|40 03 46",
        ['L'] = "00 06 46",
        ['M'] = "06 00 23 40 46",
        ['N'] = "06 00 46 40",
        ['O'] = "10 30 41 45 36 16 05 01 10",
        ['P'] = "06 00 30 41 42 33 03",
        ['Q'] = "10 30 41 45 36 16 05 01 10|24 46",
        ['R'] = "06 00 30 41 42 33 03|23 46",
        ['S'] = "41 30 10 01 02 13 33 44 45 36 16 05",
        ['T'] = "00 40|20 26",
        ['U'] = "00 05 16 36 45 40",
        ['V'] = "00 26 40",
        ['W'] = "00 16 23 36 40",
        ['X'] = "00 46|40 06",
        ['Y'] = "00 23 40|23 26",
        ['Z'] = "00 40 06 46",
        ['0'] = "10 30 41 45 36 16 05 01 10|05 41",
        ['1'] = "11 20 26|16 36",
        ['2'] = "01 10 30 41 42 06 46",
        ['3'] = "00 40 22 32 43 45 36 16 05",
        ['4'] = "36 30 04 44",
        ['5'] = "40 00 02 32 43 45 36 06",
        ['6'] = "40 20 02 05 16 36 45 44 33 03",
        ['7'] = "00 40 16",
        ['8'] = "10 30 41 42 33 13 04 05 16 36 45 44 33|13 02 01 10",
        ['9'] = "43 13 02 01 10 30 41 44 26 06",
        ['+'] = "03 43|21 25",
        ['-'] = "03 43",
        ['.'] = "25 26",
        ['_'] = "06 46",
        ['/'] = "06 40",
    };
}
