using System.Collections.Immutable;
using System.Globalization;
using CheeseBoard.Core.Geometry;

namespace CheeseBoard.Core.Layouts;

/// <summary>
/// A footprint someone brought along (imported), whose id holds all of it:
/// <c>custom:TO-92 wide|1@0,0 2@2,0 3@4,0|-0.5,-1,4.5,0.5|5.2</c>: name, pads with their holes, the body's rectangle, its
/// height in millimetres. So it opens anywhere, like the ones generated from an id.
/// </summary>
public static class CustomFootprint
{
    public const string Prefix = "custom:";

    /// <summary>The id of a footprint.</summary>
    /// <param name="name">Its name.</param>
    /// <param name="pads">The pads; the first is at the origin by convention.</param>
    /// <param name="body">The body from above, in hole pitches.</param>
    /// <param name="heightMm">The body's height.</param>
    public static string Id(string name, IEnumerable<(string Name, GridPoint Hole)> pads, Rect2 body, double heightMm)
    {
        static string Clean(string s) => string.Concat(s.Select(c => c is '|' or '@' || char.IsControl(c) ? '_' : c)).Trim();
        static string Pad(string s) => string.Concat(Clean(s).Select(c => c == ' ' ? '_' : c));
        return FormattableString.Invariant(
            $"{Prefix}{Clean(name)}|{string.Join(' ', pads.Select(p => FormattableString.Invariant($"{Pad(p.Name)}@{p.Hole.X},{p.Hole.Y}")))}|{body.Min.X:0.##},{body.Min.Y:0.##},{body.Max.X:0.##},{body.Max.Y:0.##}|{heightMm:0.##}");
    }

    /// <summary>The footprint of an id, or null if it is not a whole one.</summary>
    public static Footprint? Parse(string id)
    {
        if (!id.StartsWith(Prefix, StringComparison.Ordinal) || id[Prefix.Length..].Split('|') is not [var name, var padTexts, var bodyText, var heightText]) return null;
        var pads = ImmutableArray.CreateBuilder<Pad>();
        foreach (var text in padTexts.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            if (text.Split('@') is not [var pad, var at] || at.Split(',') is not [var x, var y]
                || !int.TryParse(x, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var column) || !int.TryParse(y, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var row)
                || Math.Abs((long)column) > 200 || Math.Abs((long)row) > 200)
            {
                return null;
            }
            pads.Add(new(pad, new(column, row), [], pads.Count == 0 ? PadShape.Square : PadShape.Round));
        }
        var edges = bodyText.Split(',').Select(t => double.TryParse(t, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) && Math.Abs(v) < 200 ? v : double.NaN).ToList();
        if (pads.Count is 0 or > 400 || edges.Count != 4 || edges.Any(double.IsNaN)
            || !double.TryParse(heightText, NumberStyles.Float, CultureInfo.InvariantCulture, out var height) || height is not (>= 0 and < 500))
        {
            return null;
        }
        var body = Rect2.FromPoints(new(edges[0], edges[1]), new(edges[2], edges[3]));
        var size = Math.Clamp(Math.Min(body.Width, body.Height) * 0.5, 0.3, 0.7);
        ImmutableArray<Artwork> art =
        [
            new RectArt(body.Min, body.Max, "#2b2d31", "#16171a", 0.06, Math.Min(0.2, Math.Min(body.Width, body.Height) / 4)),
            .. pads.Count > 1 ? [new CircleArt(pads[0].Offset + new Vec2(0, 0), 0.18, "#e8e8e8")] : ImmutableArray<Artwork>.Empty,
            new TextArt(body.Center, size, "{value}", "#e8e8e8", body.Height > body.Width * 1.5, Math.Max(body.Width, body.Height) * 0.9),
        ];
        return new(id, name, "My footprints", pads.ToImmutable(), body, art, "Imported") { Height = height };
    }
}
