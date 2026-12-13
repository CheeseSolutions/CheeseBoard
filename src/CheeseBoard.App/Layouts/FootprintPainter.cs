using System.Globalization;
using Avalonia;
using Avalonia.Media;
using CheeseBoard.Core.Geometry;
using CheeseBoard.Core.Layouts;
using CheeseBoard.Core.Values;
using Point = Avalonia.Point;
using Rect = Avalonia.Rect;

namespace CheeseBoard.App.Layouts;

/// <summary>
/// Draws footprint artwork (real part colours: a blue electrolytic is blue in every theme) through a mapping from board
/// pitches to screen points.
/// </summary>
internal static class FootprintPainter
{
    private static readonly Dictionary<string, IBrush> Brushes = new(StringComparer.Ordinal);

    public static IBrush Brush(string colour)
    {
        if (!Brushes.TryGetValue(colour, out var brush))
        {
            brush = Color.TryParse(colour, out var c) ? new SolidColorBrush(c).ToImmutable() : Avalonia.Media.Brushes.Gray;
            Brushes[colour] = brush;
        }
        return brush;
    }

    /// <summary>Draws a placed footprint's artwork.</summary>
    /// <param name="map">Board pitches to screen.</param>
    /// <param name="scale">Screen pixels per pitch.</param>
    /// <param name="designator">For <c>{ref}</c>.</param>
    /// <param name="value">For <c>{value}</c>, the colour bands and an LED's colour.</param>
    /// <param name="opacity">1, or less for a ghost.</param>
    public static void Draw(DrawingContext dc, Footprint footprint, BoardPlacement placement, Func<Vec2, Point> map, double scale,
        string designator, string value, double opacity = 1)
    {
        using var _ = opacity < 1 ? dc.PushOpacity(opacity) : default;
        Point P(Vec2 local) => map(placement.Apply(local));
        foreach (var art in footprint.Artwork)
        {
            switch (art)
            {
                case LineArt line:
                    dc.DrawLine(new Pen(Fill(line.Color, value), line.Width * scale, lineCap: PenLineCap.Round), P(line.From), P(line.To));
                    break;
                case RectArt rect:
                    var r = new Rect(P(rect.Min), P(rect.Max)).Normalize();
                    var radius = rect.CornerRadius * scale;
                    dc.DrawRectangle(rect.Fill is null ? null : Fill(rect.Fill, value), Stroke(rect.Stroke, rect.StrokeWidth, scale), r, radius, radius);
                    break;
                case CircleArt circle:
                    dc.DrawEllipse(circle.Fill is null ? null : Fill(circle.Fill, value), Stroke(circle.Stroke, circle.StrokeWidth, scale), P(circle.Center),
                        circle.Radius * scale, circle.Radius * scale);
                    break;
                case PolygonArt polygon when polygon.Points.Length >= 3:
                    var geometry = new StreamGeometry();
                    using (var g = geometry.Open())
                    {
                        g.BeginFigure(P(polygon.Points[0]), true);
                        foreach (var p in polygon.Points.Skip(1)) g.LineTo(P(p));
                        g.EndFigure(true);
                    }
                    dc.DrawGeometry(polygon.Fill is null ? null : Fill(polygon.Fill, value), Stroke(polygon.Stroke, polygon.StrokeWidth, scale), geometry);
                    break;
                case TextArt text:
                    DrawText(dc, text, P(text.Position), placement.Rotation, scale, designator, value);
                    break;
                case BandsArt bands:
                    DrawBands(dc, P(bands.From), P(bands.To), bands.Width * scale, value);
                    break;
            }
        }
    }

    private static IBrush Fill(string colour, string value) => colour == ArtColors.LedPlaceholder ? Brush(LedColour(value)) : Brush(colour);

    private static Pen? Stroke(string? colour, double width, double scale) => colour is null ? null : new Pen(Brush(colour), width * scale);

    /// <summary>An LED's body colour from its value (red, green, …).</summary>
    public static string LedColour(string value) => value.Trim().ToLowerInvariant() switch
    {
        var v when v.Contains("green", StringComparison.Ordinal) => "#3fcf4f",
        var v when v.Contains("blue", StringComparison.Ordinal) => "#3d7cf0",
        var v when v.Contains("yellow", StringComparison.Ordinal) => "#f2d43a",
        var v when v.Contains("orange", StringComparison.Ordinal) || v.Contains("amber", StringComparison.Ordinal) => "#f39a2b",
        var v when v.Contains("white", StringComparison.Ordinal) => "#f2f2ea",
        _ => "#e5352b",
    };

    // A resistor's real band colours.
    private static string BandColour(BandColor band) => band switch
    {
        BandColor.Black => "#1b1b1b",
        BandColor.Brown => "#7a4a22",
        BandColor.Red => "#d22f2f",
        BandColor.Orange => "#f08a24",
        BandColor.Yellow => "#f1d32b",
        BandColor.Green => "#2f9e44",
        BandColor.Blue => "#2f62d2",
        BandColor.Violet => "#8b45c8",
        BandColor.Gray => "#8d8d8d",
        BandColor.White => "#f4f4f4",
        BandColor.Gold => "#c9a227",
        BandColor.Silver => "#c0c4c8",
        BandColor.Pink => "#f2a0c0",
        _ => "#00000000",
    };

    private static void DrawBands(DrawingContext dc, Point from, Point to, double width, string value)
    {
        if (ValueText.Parse(value, Unit.Ohm) is not { } ohms) return;
        var bands = ColorBands.For(ohms).Bands.ToList();
        var length = Math.Sqrt((to.X - from.X) * (to.X - from.X) + (to.Y - from.Y) * (to.Y - from.Y));
        if (length <= 0 || bands.Count == 0) return;
        // Evenly spaced, the tolerance band set apart at the end.
        var step = length / (bands.Count + 0.6);
        var dir = (to - from) / length;
        for (var i = 0; i < bands.Count; ++i)
        {
            var at = from + dir * (step * (i + (i == bands.Count - 1 ? 0.9 : 0.3)));
            var half = step * 0.22;
            dc.DrawLine(new Pen(Brush(BandColour(bands[i])), width * 0.92), at - dir * half + new Point(0, 0), at + dir * half);
        }
    }

    private static void DrawText(DrawingContext dc, TextArt text, Point at, Rotation rotation, double scale, string designator, string value)
    {
        var content = text.Text.Replace("{ref}", designator, StringComparison.Ordinal).Replace("{value}", value, StringComparison.Ordinal);
        if (content.Length == 0) return;
        var size = text.Size * scale;
        if (size < 4) return;
        var brush = Brush(text.Color);
        var formatted = new FormattedText(content, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, Typeface.Default, size, brush);
        if (text.MaxLength > 0 && formatted.Width > text.MaxLength * scale)
        {
            formatted = new FormattedText(content, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, Typeface.Default, size * text.MaxLength * scale / formatted.Width, brush);
        }
        // Text runs along the part's long side: vertical in the footprint turned by 90° reads horizontally.
        var vertical = text.Vertical ^ (rotation is Rotation.R90 or Rotation.R270);
        if (!vertical)
        {
            dc.DrawText(formatted, new Point(at.X - formatted.Width / 2, at.Y - formatted.Height / 2));
            return;
        }
        using (dc.PushTransform(Matrix.CreateTranslation(-formatted.Width / 2, -formatted.Height / 2) * Matrix.CreateRotation(-Math.PI / 2) * Matrix.CreateTranslation(at.X, at.Y)))
        {
            dc.DrawText(formatted, default);
        }
    }
}
