using CheeseBoard.Core.Checks;
using CheeseBoard.Core.Geometry;

namespace CheeseBoard.Core.Layouts;

/// <summary>The checks of a PCB's copper beyond its connections: clearance (DRC015) and the board's edge (DRC016).</summary>
internal static class PcbChecks
{
    public static IEnumerable<Diagnostic> Run(PcbCopper copper)
    {
        var clearance = Units.ToMm(copper.Rules.Clearance);
        // One report for two wires or pads, however many of their segments are close.
        var seen = new HashSet<(object, object)>();
        foreach (var (i, j, gap) in copper.Near(clearance - 0.001))
        {
            var (a, b) = (copper.Group(i), copper.Group(j));
            if (a == b) continue;
            var (p, q) = (copper.Items[i], copper.Items[j]);
            var (netsA, netsB) = (copper.NetsOf(a), copper.NetsOf(b));
            if (netsA.Count > 0 && netsA.SetEquals(netsB)) continue;
            object ka = p.Wire is { } wa ? wa : (a, p.Pad!.Hole), kb = q.Wire is { } wb ? wb : (b, q.Pad!.Hole);
            if (!seen.Add((ka, kb))) continue;
            yield return Problem(Severity.Error, "DRC015", FormattableString.Invariant($"{Name(p, netsA)} and {Name(q, netsB)} are {gap:0.##} mm apart; the rules want {clearance:0.##} mm"), p, q);
        }

        var pitch = Units.ToMm(Units.StandardPitch);
        var edge = Units.ToMm(PcbRules.EdgeClearance);
        var (right, bottom) = ((copper.Layout.Board.Columns - 0.5) * pitch, (copper.Layout.Board.Rows - 0.5) * pitch);
        var near = new HashSet<object>();
        foreach (var item in copper.Items)
        {
            var room = Math.Min(
                Math.Min(Math.Min(item.A.X, item.B.X) + (pitch / 2), right - Math.Max(item.A.X, item.B.X)),
                Math.Min(Math.Min(item.A.Y, item.B.Y) + (pitch / 2), bottom - Math.Max(item.A.Y, item.B.Y))) - item.Radius;
            if (room >= edge - 0.001) continue;
            // A lead off the board is DRC001 already, and one in the outer row a matter of its pad's size.
            if (item.Pad is not null && room < 0) continue;
            if (!near.Add(item.Wire is { } w ? w : item.Pad!.Hole)) continue;
            yield return Problem(room < 0 ? Severity.Error : Severity.Warning, "DRC016",
                room < 0 ? "Copper runs over the edge of the board" : FormattableString.Invariant($"{Name(item, null)} is {room:0.##} mm from the board's edge"), item);
        }
    }

    private static string Name(CopperItem item, IReadOnlySet<string>? nets) =>
        (item.Pad is { } pad ? $"{pad.Designator} pin {pad.Pad.Name}" : item.Drill > 0 ? "A via or link" : "A track")
        + (nets is { Count: > 0 } ? $" ({string.Join(", ", nets.Order(StringComparer.Ordinal))})" : "");

    private static Diagnostic Problem(Severity severity, string code, string message, params CopperItem[] items) => new(severity, code, message, null)
    {
        Holes = [.. items.Select(i => new Vec2((i.A.X + i.B.X) / 2, (i.A.Y + i.B.Y) / 2) / Units.ToMm(Units.StandardPitch)).Select(v => v.Round()).Distinct()],
        Components = [.. items.Select(i => i.Pad?.Component).OfType<Documents.ComponentId>().Distinct()],
        Elements = [.. items.Select(i => i.Wire).OfType<Documents.ElementId>().Distinct()],
    };
}
