using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using CheeseSolutions.Avalonia;
using Suite = CheeseSolutions.Avalonia.Icons;

namespace CheeseBoard.App.Ui;

/// <summary>
/// CheeseBoard's icons, drawn in the theme's colours at any size. The schematic tools are CheeseBoard's own: vector
/// paths on a 24×24 grid in a few roles (outline, accent for what the tool makes, body fill, ...), as in CheeseCAD.
/// Generic glyphs (file, undo, delete, ...) come from the suite's set (CheeseSolutions.Avalonia <c>Icons</c>, Lucide).
/// </summary>
public sealed class ToolIcon : Control
{
    public static readonly StyledProperty<string?> GlyphProperty = AvaloniaProperty.Register<ToolIcon, string?>(nameof(Glyph));

    static ToolIcon() => AffectsRender<ToolIcon>(GlyphProperty, IsEffectivelyEnabledProperty);

    public ToolIcon() => ActualThemeVariantChanged += (_, _) => InvalidateVisual();

    /// <summary>The icon's name (<see cref="Has"/>).</summary>
    public string? Glyph
    {
        get => GetValue(GlyphProperty);
        set => SetValue(GlyphProperty, value);
    }

    /// <summary>The suite glyphs under CheeseBoard's names.</summary>
    private static readonly Dictionary<string, Func<Geometry>> Generic = new(StringComparer.Ordinal)
    {
        ["new"] = () => Suite.FilePlus,
        ["open"] = () => Suite.FolderOpen,
        ["save"] = () => Suite.Save,
        ["undo"] = () => Suite.Undo2,
        ["redo"] = () => Suite.Redo2,
        ["delete"] = () => Suite.Trash2,
        ["rotate"] = () => Suite.RotateCcw,
        ["fit"] = () => Suite.Maximize2,
        ["properties"] = () => Suite.SlidersVertical,
    };

    // Roles: s = outline, a = accent stroke (what the tool makes), d = dashed outline, f = body fill with outline,
    // F = accent fill with accent outline, p = accent dot (filled, no outline).
    private static readonly Dictionary<string, (char Role, string Path)[]> Definitions = new(StringComparer.Ordinal)
    {
        ["select"] = [('s', "M6,3 V19 L10,15 L13,21 L15.5,20 L12.5,14 H18 Z")],
        ["wire"] = [('a', "M4,18 H12 V6 H20"), ('p', "M2,18 A2,2 0 1,0 6,18 A2,2 0 1,0 2,18 Z M18,6 A2,2 0 1,0 22,6 A2,2 0 1,0 18,6 Z")],
        ["label"] = [('f', "M2,7 H15 L21,12 L15,17 H2 Z"), ('a', "M5.5,12 H12")],
        ["ground"] = [('a', "M12,2 V11"), ('s', "M4,11 H20 M7.5,15.5 H16.5 M10.5,20 H13.5")],
        ["supply"] = [('a', "M12,22 V10"), ('s', "M5,10 H19"), ('s', "M12,2 V7 M9.5,4.5 H14.5")],
        ["redraw"] = [('f', "M3,4 H10 V10 H3 Z"), ('f', "M14,14 H21 V20 H14 Z"), ('a', "M10,7 H17.5 V14"), ('s', "M3,17 H10")],
        ["mirror"] = [('d', "M12,2 V22"), ('f', "M3,7 L9,12 L3,17 Z"), ('F', "M21,7 L15,12 L21,17 Z")],
        ["zoom-in"] = [('s', "M10.5,3 A7.5,7.5 0 1,0 10.5,18 A7.5,7.5 0 1,0 10.5,3 Z M16,16 L21,21"), ('a', "M7,10.5 H14 M10.5,7 V14")],
        ["zoom-out"] = [('s', "M10.5,3 A7.5,7.5 0 1,0 10.5,18 A7.5,7.5 0 1,0 10.5,3 Z M16,16 L21,21"), ('a', "M7,10.5 H14")],
        ["library"] = [('f', "M7,4 H17 V20 H7 Z"), ('s', "M3,8 H7 M3,12 H7 M3,16 H7 M17,8 H21 M17,12 H21 M17,16 H21"), ('p', "M9,6 A1,1 0 1,0 11,6 A1,1 0 1,0 9,6 Z")],
        ["export-spice"] = [('f', "M5,2 H15 L19,6 V22 H5 Z"), ('a', "M7.5,14 C9,9.5 10.5,9.5 12,14 C13.5,18.5 15,18.5 16.5,14")],
        ["export-kicad"] = [('f', "M5,2 H15 L19,6 V22 H5 Z"), ('a', "M8.5,10 H15.5 M12,10 V17 M8.5,17 H15.5"), ('p', "M7.3,10 A1.2,1.2 0 1,0 9.7,10 A1.2,1.2 0 1,0 7.3,10 Z M14.3,17 A1.2,1.2 0 1,0 16.7,17 A1.2,1.2 0 1,0 14.3,17 Z")],
        ["export-bom"] = [('f', "M5,2 H15 L19,6 V22 H5 Z"), ('s', "M10.5,9 H16 M10.5,13 H16 M10.5,17 H16"), ('p', "M7,8 H9 V10 H7 Z M7,12 H9 V14 H7 Z M7,16 H9 V18 H7 Z")],
        ["check"] = [('f', "M5,4 H19 V22 H5 Z"), ('s', "M9,2.5 H15 V6 H9 Z"), ('a', "M8.5,14 L11,16.5 L15.8,11")],
        ["run"] = [('p', "M7,4.5 L19,12 L7,19.5 Z")],
        ["pause"] = [('p', "M7,5 H10.5 V19 H7 Z M13.5,5 H17 V19 H13.5 Z")],
        ["restart"] = [('s', "M18.5,12 A6.5,6.5 0 1,1 16.6,7.4"), ('a', "M17.5,3.5 V8 H13")],
        ["current"] = [('s', "M3,12 H21"), ('f', "M5,10.5 a1.5,1.5 0 1 0 0.01,0 Z M11,10.5 a1.5,1.5 0 1 0 0.01,0 Z"), ('a', "M16,8 L20,12 L16,16")],
        ["probe"] = [('s', "M4,20 L10,14"), ('f', "M9,15 L15.5,8.5 L17.5,10.5 L11,17 Z"), ('a', "M15.5,8.5 L19,5")],
        ["scope"] = [('f', "M3,5 H21 V19 H3 Z"), ('a', "M5,12 C7,6 9,6 11,12 C13,18 15,18 17,12 C18,9.5 18.5,9 19,9")],
        ["analysis"] = [('s', "M4,3 V20 H21"), ('a', "M6,15 C8,8 9,7 11,7 H15 C17,7 18,9 20,16")],
        ["open-wav"] = [('f', "M2,6 H9 L11,8.5 H20 V20 H2 Z"), ('a', "M7.5,12.5 V16 M11,11 V17.5 M14.5,12.5 V16")],
        ["listen"] = [('f', "M3,9 H7 L12,4.5 V19.5 L7,15 H3 Z"), ('a', "M15,9 A4.2,4.2 0 0,1 15,15 M17.5,6 A8.4,8.4 0 0,1 17.5,18")],
        ["stop"] = [('p', "M6,6 H18 V18 H6 Z")],
        ["save-wav"] = [('f', "M5,2 H15 L19,6 V22 H5 Z"), ('a', "M8.5,12 V16 M12,9 V19 M15.5,12 V16")],
        ["perfboard"] = [('f', "M3,4 H21 V20 H3 Z"), ('p', "M6.2,7 a1.2,1.2 0 1 0 0.01,0 Z M10.2,7 a1.2,1.2 0 1 0 0.01,0 Z M14.2,7 a1.2,1.2 0 1 0 0.01,0 Z M18.2,7 a1.2,1.2 0 1 0 0.01,0 Z M6.2,11 a1.2,1.2 0 1 0 0.01,0 Z M10.2,11 a1.2,1.2 0 1 0 0.01,0 Z M14.2,11 a1.2,1.2 0 1 0 0.01,0 Z M18.2,11 a1.2,1.2 0 1 0 0.01,0 Z M6.2,15 a1.2,1.2 0 1 0 0.01,0 Z M10.2,15 a1.2,1.2 0 1 0 0.01,0 Z M14.2,15 a1.2,1.2 0 1 0 0.01,0 Z M18.2,15 a1.2,1.2 0 1 0 0.01,0 Z")],
        ["cut"] = [('f', "M2,8.5 H8.5 V15.5 H2 Z M15.5,8.5 H22 V15.5 H15.5 Z"), ('a', "M9.5,9.5 L14.5,14.5 M14.5,9.5 L9.5,14.5")],
        ["layers"] = [('f', "M12,4 L21,9 L12,14 L3,9 Z"), ('a', "M3,14 L12,19 L21,14")],
        ["trace"] = [('s', "M5,18 L10,13 H19"), ('p', "M3,18 a2,2 0 1 0 4,0 a2,2 0 1 0 -4,0 Z M17,13 a2,2 0 1 0 4,0 a2,2 0 1 0 -4,0 Z")],
        ["jumper"] = [('a', "M5,17 C5,7 19,7 19,17"), ('p', "M3,17 a2,2 0 1 0 4,0 a2,2 0 1 0 -4,0 Z M17,17 a2,2 0 1 0 4,0 a2,2 0 1 0 -4,0 Z")],
        ["lock"] = [('f', "M5,11 H19 V21 H5 Z"), ('s', "M8,11 V7.5 A4,4 0 0,1 16,7.5 V11")],
        ["flip"] = [('f', "M3,6 H11 V18 H3 Z"), ('d', "M12,3 V21"), ('a', "M14,9 H19 L16.5,6 M19,15 H14 L16.5,18")],
        ["quick-place"] = [('f', "M3,12 H11 V20 H3 Z"), ('F', "M13,4 H21 V12 H13 Z"), ('a', "M7,9 V5 H11 M9,3 L11,5 L9,7")],
        ["autoroute"] = [('a', "M5,19 V12 L10,7 H19"), ('s', "M5,5 V8 M8,19 H11 M14,19 H17 M19,16 V13"), ('p', "M3,19 a2,2 0 1 0 4,0 a2,2 0 1 0 -4,0 Z M17,7 a2,2 0 1 0 4,0 a2,2 0 1 0 -4,0 Z")],
        ["auto-layout"] = [('f', "M3,3 H10 V10 H3 Z M14,14 H21 V21 H14 Z"), ('a', "M10,6.5 H17.5 V14 M6.5,10 V17.5 H14"), ('p', "M17,2 L18,4.5 L20.5,5.5 L18,6.5 L17,9 L16,6.5 L13.5,5.5 L16,4.5 Z")],
        ["print"] = [('s', "M7,8 V3 H17 V8"), ('f', "M3,8 H21 V17 H3 Z"), ('F', "M7,14 H17 V21 H7 Z"), ('a', "M9,17 H15 M9,19 H13")],
        ["crop"] = [('s', "M6,2 V18 H22 M2,6 H18 V22"), ('p', "M9.5,9.5 a1.2,1.2 0 1 0 0.01,0 Z M14.5,9.5 a1.2,1.2 0 1 0 0.01,0 Z M9.5,14.5 a1.2,1.2 0 1 0 0.01,0 Z M14.5,14.5 a1.2,1.2 0 1 0 0.01,0 Z")],
        ["screw-hole"] = [('f', "M3,4 H21 V20 H3 Z"), ('a', "M12,7 A5,5 0 1,0 12,17 A5,5 0 1,0 12,7 Z"), ('p', "M12,10.2 a1.8,1.8 0 1 0 0.01,0 Z")],
        ["cube"] = [('f', "M12,2.5 L20.5,7 V17 L12,21.5 L3.5,17 V7 Z"), ('s', "M3.5,7 L12,11.5 L20.5,7 M12,11.5 V21.5")],
        ["macro"] = [('f', "M5,2 H15 L19,6 V22 H5 Z"), ('a', "M10,9.5 L7.5,13 L10,16.5 M14,9.5 L16.5,13 L14,16.5")],
        ["script-part"] = [('f', "M7,4 H17 V20 H7 Z"), ('s', "M3,8 H7 M3,16 H7 M17,8 H21 M17,16 H21"), ('a', "M11,9.5 L9,12 L11,14.5 M13,9.5 L15,12 L13,14.5")],
        ["examples"] = [('f', "M2,4 H22 V20 H2 Z"), ('a', "M5,13 H8 L10,8 L13,17 L15,11 L16.5,13 H19")],
    };

    /// <summary>Whether <paramref name="name"/> is an icon.</summary>
    public static bool Has(string name) => Generic.ContainsKey(name) || Definitions.ContainsKey(name);

    /// <summary>Every icon name (for tests).</summary>
    public static IEnumerable<string> Names => Generic.Keys.Concat(Definitions.Keys);

    private static readonly Dictionary<string, (char Role, Geometry Geometry)[]> Parsed = [];

    private static (char Role, Geometry Geometry)[] Layers(string name)
    {
        if (!Parsed.TryGetValue(name, out var layers))
        {
            layers = Definitions.TryGetValue(name, out var definition)
                ? [.. definition.Select(d => (d.Role, (Geometry)StreamGeometry.Parse(d.Path)))]
                : Generic.TryGetValue(name, out var generic) ? [('g', generic())] : [];
            Parsed[name] = layers;
        }
        return layers;
    }

    private IBrush Brush(string key) =>
        this.TryFindResource(key, ActualThemeVariant, out var value) && value is IBrush brush ? brush : Brushes.Gray;

    public override void Render(DrawingContext context)
    {
        if (Glyph is not { } name || Bounds.Width <= 0) return;
        var scale = Math.Min(Bounds.Width, Bounds.Height) / 24;
        var outline = Brush(ThemeKeys.Text);
        var accent = Brush(ThemeKeys.Accent);
        var body = Brush(ThemeKeys.Raised);
        var accentFill = Brush(ThemeKeys.AccentSoft);
        const double stroke = 1.6;
        using var opacity = context.PushOpacity(IsEffectivelyEnabled ? 1 : 0.35);
        using var transform = context.PushTransform(Matrix.CreateScale(scale, scale) *
            Matrix.CreateTranslation((Bounds.Width - 24 * scale) / 2, (Bounds.Height - 24 * scale) / 2));
        foreach (var (role, geometry) in Layers(name))
        {
            var (fill, pen) = role switch
            {
                'a' => ((IBrush?)null, new Pen(accent, stroke + 0.4, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round)),
                'd' => (null, new Pen(outline, stroke * 0.8, new DashStyle([2, 2], 0))),
                'f' => (body, new Pen(outline, stroke * 0.9, lineJoin: PenLineJoin.Round)),
                'F' => (accentFill, new Pen(accent, stroke * 0.9, lineJoin: PenLineJoin.Round)),
                'p' => (accent, (Pen?)null),
                // The suite's Lucide glyphs: stroke 2 on the same 24 grid.
                'g' => (null, new Pen(outline, 1.9, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round)),
                _ => (null, new Pen(outline, stroke, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round)),
            };
            context.DrawGeometry(fill, pen, geometry);
        }
    }
}
