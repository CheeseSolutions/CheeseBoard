using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using CheeseBoard.Core.Geometry;
using CheeseBoard.Core.Library;
using Transform = CheeseBoard.Core.Geometry.Transform;

namespace CheeseBoard.App.Schematic;

/// <summary>A part's symbol, scaled to fit the control (the parts list, the ribbon), its lines at least 1.4 px.</summary>
public sealed class SymbolPreview : Control
{
    public static readonly StyledProperty<Part?> PartProperty = AvaloniaProperty.Register<SymbolPreview, Part?>(nameof(Part));

    static SymbolPreview() => AffectsRender<SymbolPreview>(PartProperty);

    public Part? Part
    {
        get => GetValue(PartProperty);
        set => SetValue(PartProperty, value);
    }

    public override void Render(DrawingContext context)
    {
        if (Part is not { } part || Bounds.Width <= 0) return;
        var palette = Palette.Resolve(this);
        var bounds = part.Symbol.Pins.Aggregate(part.Symbol.Body, (r, p) => r.Include(p.Position)).Inflate(Units.FromMm(0.5));
        var scale = Math.Min(Bounds.Width / SymbolPainter.Mm(bounds.Width), Bounds.Height / SymbolPainter.Mm(bounds.Height));
        var center = new Avalonia.Point(SymbolPainter.Mm(bounds.Center.X), SymbolPainter.Mm(bounds.Center.Y));
        var matrix = new Matrix(scale, 0, 0, scale, Bounds.Width / 2 - center.X * scale, Bounds.Height / 2 - center.Y * scale);
        using (context.PushTransform(matrix))
        {
            SymbolPainter.DrawSymbol(context, part.Symbol, Transform.Identity, palette.Line, palette.Body, palette.Muted, showPinNumbers: false,
                lineWidth: Math.Max(SymbolPainter.LineWidth, 1.4 / scale));
        }
    }
}
