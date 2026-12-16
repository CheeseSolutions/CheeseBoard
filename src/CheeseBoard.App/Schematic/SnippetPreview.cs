using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using CheeseBoard.Core.Documents;
using CheeseBoard.Core.Geometry;

namespace CheeseBoard.App.Schematic;

/// <summary>A small picture of a schematic: its symbols and wires, without texts.</summary>
public sealed class SnippetPreview : Control
{
    public static readonly StyledProperty<Project?> ProjectProperty = AvaloniaProperty.Register<SnippetPreview, Project?>(nameof(Project));

    static SnippetPreview() => AffectsRender<SnippetPreview>(ProjectProperty);

    public Project? Project
    {
        get => GetValue(ProjectProperty);
        set => SetValue(ProjectProperty, value);
    }

    public override void Render(DrawingContext context)
    {
        if (Project is not { } project || Bounds.Width <= 0) return;
        var palette = Palette.Resolve(this);
        var s = project.Schematic;
        var extent = s.Components.Select(c => SchematicGeometry.Bounds(project, c)).Concat(s.Wires.Select(w => Core.Geometry.Rect.FromCorners(w.A, w.B)))
            .Aggregate((Core.Geometry.Rect?)null, (all, r) => all is { } a ? a.Union(r) : r);
        if (extent is not { } bounds) return;
        bounds = bounds.Inflate(Units.FromMm(1));
        var scale = Math.Min(Bounds.Width / SymbolPainter.Mm(bounds.Width), Bounds.Height / SymbolPainter.Mm(bounds.Height));
        var matrix = new Matrix(scale, 0, 0, scale,
            (Bounds.Width / 2) - (SymbolPainter.Mm(bounds.Center.X) * scale), (Bounds.Height / 2) - (SymbolPainter.Mm(bounds.Center.Y) * scale));
        using (context.PushTransform(matrix))
        {
            var pen = new Pen(palette.Wire, 1.2 / scale);
            foreach (var w in s.Wires) context.DrawLine(pen, new(SymbolPainter.Mm(w.A.X), SymbolPainter.Mm(w.A.Y)), new(SymbolPainter.Mm(w.B.X), SymbolPainter.Mm(w.B.Y)));
            foreach (var c in s.Components)
            {
                if (project.FindPart(c.PartId) is not { } part) continue;
                SymbolPainter.DrawSymbol(context, part.Symbol, c.Placement, palette.Line, palette.Body, palette.Muted, showPinNumbers: false, lineWidth: 1.2 / scale);
            }
        }
    }
}
