using System.Collections.Immutable;
using System.Globalization;
using CheeseBoard.Core.Geometry;

namespace CheeseBoard.Core.Layouts;

/// <summary>
/// Colors used by the built-in footprint artwork.
/// </summary>
public static class ArtColors
{
    public const string Lead = "#b9bcc2";
    public const string IcBody = "#26272b";
    public const string IcMarking = "#d8d8d8";
    public const string ResistorBody = "#ead7ab";
    public const string DiodeBody = "#2a2a2a";
    public const string GlassDiodeBody = "#e8853a";
    public const string CathodeBand = "#d0d0d0";
    public const string ElcoBody = "#2f5bb8";
    public const string ElcoStripe = "#c9d3e6";
    public const string CeramicBody = "#d9902a";
    public const string FilmBody = "#d84a48";
    public const string HeaderBody = "#202124";
    public const string HeaderPin = "#d6b14a";
    public const string TransistorBody = "#2b2b2e";
    public const string MetalTab = "#c3c6cc";
    public const string TerminalBody = "#2e7d5b";
    public const string PotBody = "#4a84d8";
    public const string PotKnob = "#e9e4d4";
    public const string ButtonBody = "#2d2d30";
    public const string ButtonCap = "#5f6268";
    public const string CrystalBody = "#c9ccd2";
    public const string GenericBody = "#5a5d63";

    /// <summary>
    /// Placeholder fill resolved by renderers to the LED color guessed from the component value.
    /// </summary>
    public const string LedPlaceholder = "{led}";
    public const string LightText = "#f0f0f0";
    public const string DarkText = "#1a1a1a";
}

/// <summary>
/// Parametric generators for common through-hole footprints, laid out on the 2.54 mm hole grid.
/// Pad numbering follows KiCad conventions so imported netlists map naturally.
/// </summary>
public static class FootprintGenerators
{
    /// <summary>A tube base.</summary>
    public enum TubeBase
    {
        Noval,
        Octal,
    }

    private static string F(double v) => v.ToString("0.##", CultureInfo.InvariantCulture);

    /// <summary>
    /// A dual in-line package. Pin 1 is the origin, pins go down the left column and back up the right one.
    /// </summary>
    /// <param name="pins">The total pin count (even).</param>
    /// <param name="rowSpacing">The distance between the two rows in holes (3 for 300 mil, 6 for 600 mil).</param>
    public static Footprint Dip(int pins, int rowSpacing = 3)
    {
        if (pins < 2 || pins % 2 != 0) throw new ArgumentOutOfRangeException(nameof(pins), "DIP pin count must be even");
        var half = pins / 2;
        var pads = ImmutableArray.CreateBuilder<Pad>(pins);
        for (var i = 0; i < half; ++i) pads.Add(Pad((i + 1).ToString(CultureInfo.InvariantCulture), 0, i, i == 0));
        for (var i = 0; i < half; ++i) pads.Add(Pad((half + i + 1).ToString(CultureInfo.InvariantCulture), rowSpacing, half - 1 - i));

        var bodyInset = rowSpacing <= 3 ? 0.27 : 0.45;
        // Packages are a little longer than their pins, 14 pins by the most (19.3 mm).
        var over = pins == 14 ? 0.8 : pins >= 24 ? 0.6 : 0.5;
        var body = new Rect2(new(bodyInset, -over + 0.05), new(rowSpacing - bodyInset, half - 1 + over - 0.05));
        var art = ImmutableArray.CreateBuilder<Artwork>();
        for (var i = 0; i < half; ++i)
        {
            art.Add(new LineArt(new(0, i), new(bodyInset + 0.1, i), 0.32, ArtColors.Lead));
            art.Add(new LineArt(new(rowSpacing - bodyInset - 0.1, i), new(rowSpacing, i), 0.32, ArtColors.Lead));
        }
        art.Add(new RectArt(body.Min, body.Max, ArtColors.IcBody, CornerRadius: 0.12));
        // Pin 1 notch: a half disc cut into the top edge (drawn darker than the body, never outside it).
        art.Add(new PolygonArt(Arc(new(rowSpacing / 2.0, body.Min.Y), 0.28, 0, Math.PI), "#141518"));
        art.Add(new CircleArt(new(bodyInset + 0.35, 0.05), 0.13, "#45474d"));
        art.Add(new TextArt(new(rowSpacing / 2.0, (half - 1) / 2.0), 0.55, "{value}", ArtColors.IcMarking, Vertical: true, MaxLength: half - 0.4));

        return new(
            $"dip-{pins}-w{rowSpacing}",
            $"DIP-{pins} ({rowSpacing * 100} mil)",
            "ICs",
            pads.MoveToImmutable(),
            new Rect2(new(-0.4, -over), new(rowSpacing + 0.4, half - 1 + over)),
            art.ToImmutable(),
            $"Dual in-line package, {pins} pins, {rowSpacing * 2.54:0.##} mm row spacing");
    }

    /// <summary>
    /// A pin header or socket: <paramref name="columns"/> × <paramref name="rows"/> pins at 2.54 mm.
    /// For two columns, odd pins are on the left and even pins on the right (KiCad numbering).
    /// </summary>
    public static Footprint PinHeader(int columns, int rows, bool socket = false)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(columns, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(rows, 1);
        var pads = ImmutableArray.CreateBuilder<Pad>(columns * rows);
        var art = ImmutableArray.CreateBuilder<Artwork>();
        var n = 1;
        for (var r = 0; r < rows; ++r)
        {
            for (var c = 0; c < columns; ++c)
            {
                pads.Add(Pad(n.ToString(CultureInfo.InvariantCulture), c, r, n == 1));
                ++n;
            }
        }
        var body = new Rect2(new(-0.5, -0.5), new(columns - 0.5, rows - 0.5));
        art.Add(new RectArt(body.Min, body.Max, ArtColors.HeaderBody, "#3a3b40", 0.04, 0.06));
        for (var r = 0; r < rows; ++r)
        {
            for (var c = 0; c < columns; ++c)
            {
                if (socket) art.Add(new RectArt(new(c - 0.2, r - 0.2), new(c + 0.2, r + 0.2), "#0c0c0d"));
                else art.Add(new RectArt(new(c - 0.13, r - 0.13), new(c + 0.13, r + 0.13), ArtColors.HeaderPin));
            }
        }
        var kind = socket ? "socket" : "header";
        return new(
            $"{kind}-{columns}x{rows}",
            $"Pin {kind} {columns}x{rows}",
            "Connectors",
            pads.MoveToImmutable(),
            body,
            art.ToImmutable(),
            $"2.54 mm pin {kind}, {columns} × {rows}");
    }

    /// <summary>
    /// The kind of an axial component, which determines its looks and pin aliases.
    /// </summary>
    public enum AxialKind
    {
        Resistor,
        Diode,
        GlassDiode,
    }

    /// <summary>
    /// An axial component lying flat: pads at (0,0) and (span,0).
    /// </summary>
    /// <param name="span">The lead span in holes (4 = 400 mil, typical for 1/4 W resistors).</param>
    /// <param name="kind">The kind of component.</param>
    /// <param name="bodyLengthMm">The body length.</param>
    /// <param name="bodyDiameterMm">The body diameter.</param>
    public static Footprint Axial(int span, AxialKind kind = AxialKind.Resistor, double bodyLengthMm = 6.3, double bodyDiameterMm = 2.5)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(span, 1);
        var length = Math.Min(MmToGrid(bodyLengthMm), Math.Max(span - 0.6, 0.6));
        var dia = MmToGrid(bodyDiameterMm);
        var c = span / 2.0;
        var body = Rect2.FromCenter(new(c, 0), length, dia);
        var art = ImmutableArray.CreateBuilder<Artwork>();
        art.Add(new LineArt(new(0, 0), new(span, 0), 0.22, ArtColors.Lead));
        ImmutableArray<Pad> pads;
        string id, name, category;
        switch (kind)
        {
            case AxialKind.Resistor:
                art.Add(new RectArt(body.Min, body.Max, ArtColors.ResistorBody, "#8d7443", 0.04, dia * 0.4));
                art.Add(new BandsArt(new(body.Min.X + length * 0.18, 0), new(body.Max.X - length * 0.12, 0), dia));
                pads = [Pad("1", 0, 0), Pad("2", span, 0)];
                var quarter = (bodyLengthMm, bodyDiameterMm) == (6.3, 2.5);
                id = quarter ? $"axial-r-{span}" : $"axial-r-{span}-{F(bodyLengthMm)}x{F(bodyDiameterMm)}";
                name = $"Resistor, axial, {(quarter ? "" : $"{bodyLengthMm:0.#} mm, ")}{span * 100} mil";
                category = "Resistors";
                break;
            default:
                var glass = kind == AxialKind.GlassDiode;
                art.Add(new RectArt(body.Min, body.Max, glass ? ArtColors.GlassDiodeBody : ArtColors.DiodeBody, CornerRadius: dia * 0.3));
                var bandX = body.Min.X + length * 0.12;
                art.Add(new RectArt(new(bandX, body.Min.Y), new(bandX + length * 0.12, body.Max.Y), glass ? ArtColors.DiodeBody : ArtColors.CathodeBand));
                pads = [Pad("1", 0, 0, square: true, "K"), Pad("2", span, 0, false, "A")];
                id = $"axial-{(glass ? "dg" : "d")}-{span}-{F(bodyLengthMm)}x{F(bodyDiameterMm)}";
                name = $"Diode, axial, {span * 100} mil";
                category = "Diodes";
                break;
        }
        return new(id, name, category, pads, body.Union(new Rect2(new(-0.3, -0.3), new(span + 0.3, 0.3))), art.ToImmutable(),
            $"Axial component, {bodyLengthMm:0.#} × {bodyDiameterMm:0.#} mm body, {span * 2.54:0.##} mm lead span");
    }

    /// <summary>
    /// An axial component standing upright: the body sits on pad 1, the other lead bends back down to pad 2.
    /// </summary>
    public static Footprint AxialStanding(int span = 1, AxialKind kind = AxialKind.Resistor, double bodyDiameterMm = 2.5)
    {
        var r = MmToGrid(bodyDiameterMm) / 2 + 0.05;
        var art = ImmutableArray.CreateBuilder<Artwork>();
        art.Add(new LineArt(new(0, 0), new(span, 0), 0.22, ArtColors.Lead));
        var fill = kind switch
        {
            AxialKind.Resistor => ArtColors.ResistorBody,
            AxialKind.GlassDiode => ArtColors.GlassDiodeBody,
            _ => ArtColors.DiodeBody,
        };
        art.Add(new CircleArt(new(0, 0), r, fill, "#55000000", 0.04));
        if (kind == AxialKind.Resistor) art.Add(new BandsArt(new(-r * 0.7, 0), new(r * 0.7, 0), r * 0.5));
        else art.Add(new CircleArt(new(0, 0), r * 0.55, kind == AxialKind.GlassDiode ? ArtColors.DiodeBody : ArtColors.CathodeBand));
        ImmutableArray<Pad> pads = kind == AxialKind.Resistor
            ? [Pad("1", 0, 0), Pad("2", span, 0)]
            : [Pad("1", 0, 0, square: true, "K"), Pad("2", span, 0, false, "A")];
        var k = kind switch { AxialKind.Resistor => "r", AxialKind.GlassDiode => "dg", _ => "d" };
        return new($"axial-{k}-standing-{span}", $"{(kind == AxialKind.Resistor ? "Resistor" : "Diode")}, standing, {span * 100} mil",
            kind == AxialKind.Resistor ? "Resistors" : "Diodes",
            pads, new Rect2(new(-r, -r), new(Math.Max(r, span + 0.3), r)), art.ToImmutable(), "Axial component mounted upright");
    }

    /// <summary>
    /// The kind of a radial (two leads from the bottom of a round body) component.
    /// </summary>
    public enum RadialKind
    {
        Electrolytic,
        Ceramic,
        Film,
    }

    /// <summary>
    /// A radial component: pads at (0,0) and (pitch,0), body centered between them.
    /// Electrolytic capacitors have pad 1 as the positive lead (KiCad convention).
    /// </summary>
    public static Footprint Radial(int pitch, double diameterMm, RadialKind kind, double thicknessMm = 0)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(pitch, 1);
        var c = new Vec2(pitch / 2.0, 0);
        var art = ImmutableArray.CreateBuilder<Artwork>();
        Rect2 body;
        ImmutableArray<Pad> pads;
        string id, name;
        switch (kind)
        {
            case RadialKind.Electrolytic:
                {
                    var r = MmToGrid(diameterMm) / 2;
                    body = Rect2.FromCenter(c, 2 * r, 2 * r);
                    art.Add(new CircleArt(c, r, ArtColors.ElcoBody));
                    // The light stripe is a circular segment on the negative side, cut by a chord.
                    var stripe = Math.Acos(0.4);
                    art.Add(new PolygonArt(Arc(c, r, -stripe, stripe), ArtColors.ElcoStripe));
                    art.Add(new CircleArt(c, r, null, "#0d1f4a", 0.05));
                    art.Add(new TextArt(new(c.X + r * 0.7, 0), Math.Min(0.55, r * 0.5), "−", "#1a2b5a"));
                    pads = [Pad("1", 0, 0, square: true, "+"), Pad("2", pitch, 0, false, "-")];
                    id = $"radial-cp-{pitch}-d{F(diameterMm)}";
                    name = $"Electrolytic capacitor, Ø{diameterMm:0.#} mm, {pitch * 100} mil";
                    break;
                }
            case RadialKind.Ceramic:
                {
                    var w = Math.Max(MmToGrid(diameterMm), pitch * 0.9);
                    var h = Math.Max(MmToGrid(thicknessMm > 0 ? thicknessMm : 2.0), 0.55);
                    body = Rect2.FromCenter(c, w, h);
                    art.Add(new LineArt(new(0, 0), new(pitch, 0), 0.2, ArtColors.Lead));
                    art.Add(new RectArt(body.Min, body.Max, ArtColors.CeramicBody, "#a8681a", 0.04, h / 2));
                    pads = [Pad("1", 0, 0), Pad("2", pitch, 0)];
                    id = $"radial-c-{pitch}-d{F(diameterMm)}";
                    name = $"Ceramic capacitor, {diameterMm:0.#} mm, {pitch * 100} mil";
                    break;
                }
            default:
                {
                    var w = Math.Max(MmToGrid(diameterMm), pitch + 0.6);
                    var h = Math.Max(MmToGrid(thicknessMm > 0 ? thicknessMm : 3.5), 0.7);
                    var thick = thicknessMm > 0 ? $"x{F(thicknessMm)}" : "";
                    body = Rect2.FromCenter(c, w, h);
                    art.Add(new RectArt(body.Min, body.Max, ArtColors.FilmBody, "#7d1f20", 0.04, 0.12));
                    art.Add(new TextArt(c, Math.Min(0.45, h * 0.55), "{value}", ArtColors.LightText, MaxLength: w - 0.2));
                    pads = [Pad("1", 0, 0), Pad("2", pitch, 0)];
                    id = $"radial-film-{pitch}-w{F(diameterMm)}{thick}";
                    name = $"Film capacitor, {diameterMm:0.#}{(thicknessMm > 0 ? $" × {thicknessMm:0.#}" : "")} mm, {pitch * 100} mil";
                    break;
                }
        }
        return new(id, name, "Capacitors", pads, body.Union(new Rect2(new(-0.3, -0.3), new(pitch + 0.3, 0.3))), art.ToImmutable());
    }

    /// <summary>
    /// A round LED with two leads 2.54 mm apart. Pad 1 is the cathode (KiCad convention).
    /// </summary>
    public static Footprint Led(double diameterMm = 5)
    {
        var r = MmToGrid(diameterMm) / 2;
        var c = new Vec2(0.5, 0);
        var art = ImmutableArray.CreateBuilder<Artwork>();
        // The flange has a flat on the cathode (left) side; the dome sits inside it.
        var flat = Math.PI - Math.Acos(0.82);
        art.Add(new PolygonArt(Arc(c, r + 0.06, -flat, flat), "#40000000"));
        art.Add(new PolygonArt(Arc(c, r, -flat, flat), ArtColors.LedPlaceholder, "#66000000", 0.04));
        art.Add(new CircleArt(c, r * 0.8, null, "#33000000", 0.03));
        art.Add(new CircleArt(new(c.X + r * 0.25, -r * 0.3), r * 0.25, "#55ffffff"));
        return new($"led-{F(diameterMm)}", $"LED Ø{diameterMm:0.#} mm", "LEDs",
            [Pad("1", 0, 0, square: true, "K"), Pad("2", 1, 0, false, "A")],
            // The flange stands out half a millimetre.
            Rect2.FromCenter(c, 2 * r + MmToGrid(1), 2 * r + MmToGrid(1)), art.ToImmutable());
    }

    /// <summary>
    /// A TO-92 transistor/regulator with its three leads spread to 2.54 mm. Pads 1-2-3 left to right.
    /// </summary>
    public static Footprint To92()
    {
        var art = ImmutableArray.CreateBuilder<Artwork>();
        // From above: a circle cut off by the flat face, well past its middle (4.6 mm wide, 3.75 mm deep).
        var (c, r, flat) = (new Vec2(1, MmToGrid(-0.2)), MmToGrid(2.3), MmToGrid(1.45));
        var open = Math.Asin(flat / r);
        // The outer leads spread to their holes from under the body.
        art.Add(new LineArt(new(0, 0), new(2, 0), 0.2, ArtColors.Lead));
        art.Add(new PolygonArt(Arc(c, r, Math.PI - open, (2 * Math.PI) + open), ArtColors.TransistorBody, "#000000", 0.04));
        art.Add(new LineArt(new(c.X - (r * Math.Cos(open)) + 0.06, c.Y + flat - 0.05), new(c.X + (r * Math.Cos(open)) - 0.06, c.Y + flat - 0.05), 0.06, "#6a6b70"));
        art.Add(new TextArt(new(1, -0.1), 0.34, "{value}", ArtColors.IcMarking, MaxLength: 1.5));
        return new("to92", "TO-92", "Transistors",
            [Pad("1", 0, 0, square: true), Pad("2", 1, 0), Pad("3", 2, 0)],
            new Rect2(new(-0.3, -1), new(2.3, 0.5)), art.ToImmutable(), "TO-92, inline leads bent to 2.54 mm");
    }

    /// <summary>
    /// A TO-220 package standing upright, tab at the back (towards -Y).
    /// </summary>
    public static Footprint To220()
    {
        var art = ImmutableArray.CreateBuilder<Artwork>();
        art.Add(new RectArt(new(-1, -0.9), new(3, -0.4), ArtColors.MetalTab, "#8a8d93", 0.04));
        art.Add(new RectArt(new(-1, -0.4), new(3, 0.67), ArtColors.TransistorBody, "#000000", 0.04, 0.05));
        art.Add(new TextArt(new(1, 0.1), 0.4, "{value}", ArtColors.IcMarking, MaxLength: 3.6));
        return new("to220", "TO-220 vertical", "Transistors",
            [Pad("1", 0, 0, square: true), Pad("2", 1, 0), Pad("3", 2, 0)],
            new Rect2(new(-1, -0.92), new(3, 0.67)), art.ToImmutable(), "TO-220, upright");
    }

    /// <summary>A TO-220 package laid down, its leads bent: the metal back on the board, pointing to -Y.</summary>
    public static Footprint To220Lying()
    {
        var art = ImmutableArray.CreateBuilder<Artwork>();
        for (var i = 0; i < 3; ++i) art.Add(new LineArt(new(i, 0), new(i, -1.6), 0.26, ArtColors.Lead));
        art.Add(new RectArt(new(-1, -7.6), new(3, -4.8), ArtColors.MetalTab, "#8a8d93", 0.04));
        art.Add(new CircleArt(new(1, -6.5), MmToGrid(1.8), "#6d7076", "#55585e", 0.04));
        art.Add(new RectArt(new(-1, -5.1), new(3, -1.5), ArtColors.TransistorBody, "#000000", 0.04, 0.05));
        art.Add(new TextArt(new(1, -3.3), 0.5, "{value}", ArtColors.IcMarking, MaxLength: 3.6));
        return new("to220-lying", "TO-220 lying down", "Transistors",
            [Pad("1", 0, 0, square: true), Pad("2", 1, 0), Pad("3", 2, 0)],
            new Rect2(new(-1, -7.6), new(3, 0.3)), art.ToImmutable(), "TO-220, its leads bent and the metal back on the board");
    }

    /// <summary>A TO-126 package (BD139) standing upright, its metal back towards -Y; pads 1-2-3 from the front.</summary>
    public static Footprint To126()
    {
        var art = ImmutableArray.CreateBuilder<Artwork>();
        art.Add(new RectArt(new(-0.55, -0.55), new(2.55, 0.55), ArtColors.TransistorBody, "#000000", 0.04, 0.05));
        art.Add(new RectArt(new(-0.1, -0.55), new(2.1, -0.42), ArtColors.MetalTab));
        art.Add(new TextArt(new(1, 0.1), 0.36, "{value}", ArtColors.IcMarking, MaxLength: 2.8));
        return new("to126", "TO-126 vertical", "Transistors",
            [Pad("1", 0, 0, square: true), Pad("2", 1, 0), Pad("3", 2, 0)],
            new Rect2(new(-0.55, -0.55), new(2.55, 0.55)), art.ToImmutable(), "TO-126, upright");
    }

    /// <summary>
    /// A bridge rectifier in line (KBP, 2KBP, GBU style): +, two alternating leads and −, two holes apart.
    /// </summary>
    public static Footprint Bridge()
    {
        var art = ImmutableArray.CreateBuilder<Artwork>();
        var body = new Rect2(new(-0.1, -0.7), new(6.1, 0.7));
        art.Add(new RectArt(body.Min, body.Max, ArtColors.IcBody, "#000000", 0.04, 0.08));
        foreach (var (x, text) in new[] { (0.3, "+"), (2, "~"), (4, "~"), (5.7, "−") }) art.Add(new TextArt(new(x, 0.35), 0.5, text, ArtColors.IcMarking));
        art.Add(new TextArt(new(3, -0.25), 0.42, "{value}", ArtColors.IcMarking, MaxLength: 5));
        return new("bridge-kbp", "Bridge rectifier, in line", "Diodes",
            [Pad("1", 0, 0, square: true, "+"), Pad("2", 2, 0), Pad("3", 4, 0), Pad("4", 6, 0, false, "-")],
            body, art.ToImmutable(), "KBP style, 15.7 × 3.5 mm, + at the square pad; bend the leads to the 5.08 mm holes")
        { Height = 14 };
    }

    /// <summary>
    /// A screw terminal block with <paramref name="positions"/> positions spaced by <paramref name="pitch"/> holes.
    /// </summary>
    public static Footprint TerminalBlock(int positions, int pitch = 2)
    {
        var pads = ImmutableArray.CreateBuilder<Pad>(positions);
        var art = ImmutableArray.CreateBuilder<Artwork>();
        var body = new Rect2(new(-pitch / 2.0, -1.5), new((positions - 0.5) * pitch, 1.5));
        art.Add(new RectArt(body.Min, body.Max, ArtColors.TerminalBody, "#1c4f39", 0.05, 0.1));
        for (var i = 0; i < positions; ++i)
        {
            pads.Add(Pad((i + 1).ToString(CultureInfo.InvariantCulture), i * pitch, 0, i == 0));
            art.Add(new CircleArt(new(i * pitch, -0.2), 0.55, "#b6b9bf", "#6b6e74", 0.05));
            art.Add(new LineArt(new(i * pitch - 0.4, -0.2), new(i * pitch + 0.4, -0.2), 0.1, "#55585e"));
        }
        return new($"terminal-{positions}-p{pitch}", $"Terminal block 1x{positions}, {pitch * 100} mil", "Connectors",
            pads.MoveToImmutable(), body, art.ToImmutable());
    }

    /// <summary>
    /// A trimmer potentiometer with three inline leads at 2.54 mm, adjusted from above (Bourns 3296W, 9.5 × 4.8 mm).
    /// </summary>
    public static Footprint Potentiometer()
    {
        var art = ImmutableArray.CreateBuilder<Artwork>();
        var body = Rect2.FromCenter(new(1, 0), MmToGrid(9.53), MmToGrid(4.83));
        art.Add(new RectArt(body.Min, body.Max, ArtColors.PotBody, "#22457a", 0.05, 0.08));
        // The screw is at pin 1's end.
        art.Add(new CircleArt(new(-0.35, -0.4), 0.42, "#d6b14a", "#8a7a40", 0.04));
        art.Add(new LineArt(new(-0.65, -0.4), new(-0.05, -0.4), 0.1, "#5f5226"));
        art.Add(new TextArt(new(1.35, -0.5), 0.4, "{value}", ArtColors.LightText, MaxLength: 2.4));
        return new("trimpot-inline", "Trimmer potentiometer, inline", "Potentiometers",
            [Pad("1", 0, 0, square: true), Pad("2", 1, 0, false, "W"), Pad("3", 2, 0)],
            body, art.ToImmutable())
        { Height = 10 };
    }

    /// <summary>
    /// A 16 mm panel pot with board pins, seen from its shaft: pins 1 to 3 in a row 5 mm apart, a dual's second track
    /// (4 to 6) in a row behind. The shaft points up, for a board mounted behind the panel.
    /// </summary>
    public static Footprint PanelPot(int gangs)
    {
        var pads = ImmutableArray.CreateBuilder<Pad>(3 * gangs);
        for (var i = 0; i < 3 * gangs; ++i)
        {
            pads.Add(Pad((i + 1).ToString(CultureInfo.InvariantCulture), 2 * (i % 3), 2 * (i / 3), i == 0, (i % 3 == 1) ? [i == 1 ? "W" : "W2"] : []));
        }
        var c = new Vec2(2, -3.6);
        var r = MmToGrid(16) / 2;
        var art = ImmutableArray.CreateBuilder<Artwork>();
        art.Add(new RectArt(new(-0.6, -1.4), new(4.6, 0.4 + 2 * (gangs - 1)), "#6f4a2a", "#4b3019", 0.05, 0.1));
        art.Add(new CircleArt(c, r, ArtColors.MetalTab, "#8a8d93", 0.06));
        art.Add(new CircleArt(c, 1.2, "#a7abb2", "#7d8087", 0.05));
        art.Add(new LineArt(new(c.X, c.Y - 1.1), c, 0.14, "#55585e"));
        art.Add(new TextArt(new(2, -0.75), 0.5, "{value}", ArtColors.LightText, MaxLength: 4.6));
        var body = new Rect2(new(c.X - r, c.Y - r), new(c.X + r, 0.4 + 2 * (gangs - 1)));
        return new(gangs == 1 ? "pot-16mm" : "pot-16mm-dual", gangs == 1 ? "Panel pot 16 mm" : "Panel pot 16 mm, dual", "Potentiometers",
            pads.MoveToImmutable(), body, art.ToImmutable(), "Pins 5 mm apart: two holes")
        { Height = 25 };
    }

    /// <summary>
    /// A 16 mm panel pot standing on its pins, its shaft along the board and out over the edge in front (-Y). Pins as on
    /// <see cref="PanelPot"/>.
    /// </summary>
    public static Footprint PanelPotStanding(int gangs)
    {
        var flat = PanelPot(gangs);
        var r = MmToGrid(16.5) / 2;
        var (front, back) = (-2.6, 0.5 + (2 * (gangs - 1)));
        var art = ImmutableArray.CreateBuilder<Artwork>();
        art.Add(new RectArt(new(2 - 1.18, front - 5.9), new(2 + 1.18, front), "#d9d5c6", "#9c9682", 0.05, 0.15));
        art.Add(new RectArt(new(2 - 1.38, front - 2.6), new(2 + 1.38, front), "#b9bdc4", "#7d8087", 0.05));
        for (var i = 1; i < 5; ++i) art.Add(new LineArt(new(2 - 1.3, front - (0.5 * i)), new(2 + 1.3, front - (0.5 * i)), 0.06, "#7d8087"));
        art.Add(new RectArt(new(2 - r, front), new(2 + r, back), ArtColors.MetalTab, "#8a8d93", 0.06, 0.1));
        for (var i = 0; i < gangs; ++i) art.Add(new RectArt(new(-0.6, (2 * i) - 0.35), new(4.6, (2 * i) + 0.35), "#6f4a2a", "#4b3019", 0.05));
        art.Add(new TextArt(new(2, -1.4), 0.6, "{value}", ArtColors.DarkText, MaxLength: 5));
        return flat with
        {
            Id = flat.Id + "-standing",
            Name = gangs == 1 ? "Panel pot 16 mm, standing" : "Panel pot 16 mm, dual, standing",
            Body = new Rect2(new(2 - r, front), new(2 + r, back)),
            Artwork = art.ToImmutable(),
            Description = "Pins 5 mm apart: two holes. The shaft goes out over the board's edge.",
            Height = 18,
            Front = new(0, -1),
            Overhang = new Rect2(new(2 - 1.38, front - 5.9), new(2 + 1.38, front)),
        };
    }

    /// <summary>A 5 mm light-dependent resistor, its leads one hole apart.</summary>
    public static Footprint Ldr()
    {
        var art = ImmutableArray.CreateBuilder<Artwork>();
        var r = MmToGrid(5) / 2;
        var c = new Vec2(0.5, 0);
        art.Add(new CircleArt(c, r, "#e9dfc8", "#a89a78", 0.05));
        // The track winds across the face.
        for (var i = 0; i < 4; ++i)
        {
            var y = -0.48 + 0.32 * i;
            art.Add(new LineArt(new(0.05, y), new(0.95, y), 0.09, "#c0392b"));
            if (i < 3) art.Add(new LineArt(new(i % 2 == 0 ? 0.95 : 0.05, y), new(i % 2 == 0 ? 0.95 : 0.05, y + 0.32), 0.09, "#c0392b"));
        }
        return new("ldr-5", "Light-dependent resistor, 5 mm", "Resistors", [Pad("1", 0, 0), Pad("2", 1, 0)], Rect2.FromCenter(c, 2 * r, 2 * r), art.ToImmutable());
    }

    /// <summary>
    /// An SPDT toggle, or a DPDT or 3PDT foot or toggle switch, seen from its lever: a column of three lugs per pole (throw, common, throw),
    /// 5 mm apart each way. Real lugs are flat: open the holes out, or solder short wires to them.
    /// </summary>
    public static Footprint ToggleSwitch(int poles)
    {
        var pads = ImmutableArray.CreateBuilder<Pad>(3 * poles);
        var art = ImmutableArray.CreateBuilder<Artwork>();
        // A DPDT is as wide as 12 mm, so a little more than its lugs.
        var side = poles == 1 ? 1.35 : poles == 2 ? 1.4 : 1.2;
        // A single pole's body is 13 mm long.
        var end = poles == 1 ? 0.6 : 1.2;
        var body = new Rect2(new(-side, -end), new(2 * poles - 2 + side, 4 + end));
        art.Add(new RectArt(body.Min, body.Max, "#2b5fa8", "#1d4378", 0.05, 0.2));
        for (var pole = 0; pole < poles; ++pole)
        {
            for (var lug = 0; lug < 3; ++lug)
            {
                var number = 3 * pole + lug + 1;
                pads.Add(Pad(number.ToString(CultureInfo.InvariantCulture), 2 * pole, 2 * lug, number == 1));
                art.Add(new RectArt(new(2 * pole - 0.36, 2 * lug - 0.2), new(2 * pole + 0.36, 2 * lug + 0.2), "#d8c27a", "#8a7a40", 0.04));
            }
        }
        var c = body.Center;
        var bush = poles == 1 ? 1.18 : 1.45;
        art.Add(new CircleArt(c, bush, ArtColors.MetalTab, "#8a8d93", 0.05));
        art.Add(new CircleArt(c, bush * 0.65, "#dfe1e5", "#a5a8ae", 0.05));
        return new($"switch-{poles}pdt", poles == 1 ? "SPDT toggle switch" : poles == 2 ? "DPDT switch" : "3PDT foot switch", "Switches", pads.MoveToImmutable(), body, art.ToImmutable(),
            "Lugs rounded to the 2.54 mm grid: open the holes out, or solder wires to them")
        { Height = poles == 1 ? 25 : 40 };
    }

    /// <summary>
    /// A 12-way rotary switch, seen from its shaft: throws 1 to 12 clockwise round a circle and commons A to D inside it,
    /// rounded to the nearest holes. The same body serves 1 pole of 12, 2 of 6, 3 of 4 and 4 of 3.
    /// </summary>
    public static Footprint RotarySwitch()
    {
        var pads = ImmutableArray.CreateBuilder<Pad>(16);
        var art = ImmutableArray.CreateBuilder<Artwork>();
        var r = MmToGrid(26) / 2;
        art.Add(new CircleArt(new(0, 0), r, "#1f1f22", "#000000", 0.05));
        for (var i = 0; i < 12; ++i)
        {
            var angle = -Math.PI / 2 + 2 * Math.PI * i / 12;
            var hole = new Vec2(4 * Math.Cos(angle), 4 * Math.Sin(angle)).Round();
            pads.Add(Pad((i + 1).ToString(CultureInfo.InvariantCulture), hole.X, hole.Y, i == 0));
            art.Add(new CircleArt(hole, 0.2, "#c9a845"));
        }
        foreach (var (name, x, y) in new[] { ("A", 1, -1), ("B", 1, 1), ("C", -1, 1), ("D", -1, -1) })
        {
            pads.Add(Pad(name, x, y));
            art.Add(new CircleArt(new(x, y), 0.2, "#c9a845"));
        }
        art.Add(new CircleArt(new(0, 0), 0.75, "#d9d5c6", "#9c9682", 0.05));
        art.Add(new TextArt(new(0, 2.4), 0.5, "{ref}", ArtColors.LightText, MaxLength: 4));
        return new("rotary-12", "Rotary switch, 12-way", "Switches", pads.MoveToImmutable(), Rect2.FromCenter(new(0, 0), 2 * r, 2 * r), art.ToImmutable(),
            "Pins rounded to the 2.54 mm grid: drill out, or wire the switch to these holes")
        { Height = 35 };
    }

    /// <summary>
    /// A 6×6 mm tactile push button. Its four legs fit 3 × 2 holes; legs 1 and 2 are internally connected pairs.
    /// </summary>
    public static Footprint TactileSwitch()
    {
        var art = ImmutableArray.CreateBuilder<Artwork>();
        art.Add(new RectArt(new(0.3, -0.2), new(2.7, 2.2), ArtColors.ButtonBody, "#000000", 0.05, 0.1));
        art.Add(new CircleArt(new(1.5, 1), 0.68, ArtColors.ButtonCap, "#222326", 0.05));
        return new("tactile-6mm", "Tactile switch 6×6 mm", "Switches",
            [Pad("1", 0, 0, square: true), Pad("2", 3, 0), Pad("1", 0, 2), Pad("2", 3, 2)],
            new Rect2(new(0.2, -0.3), new(2.8, 2.3)), art.ToImmutable(), "4 legs, pins 1 and 2 each appear twice and are internally connected");
    }

    /// <summary>
    /// An HC-49 crystal (leads 4.88 mm apart, fits 2 holes).
    /// </summary>
    public static Footprint CrystalHc49()
    {
        var art = ImmutableArray.CreateBuilder<Artwork>();
        var body = Rect2.FromCenter(new(1, 0), MmToGrid(11.05), MmToGrid(4.65));
        art.Add(new RectArt(body.Min, body.Max, ArtColors.CrystalBody, "#8e9197", 0.05, 0.9));
        art.Add(new TextArt(new(1, 0), 0.42, "{value}", ArtColors.DarkText, MaxLength: 2.6));
        return new("crystal-hc49", "Crystal HC-49", "Crystals",
            [Pad("1", 0, 0), Pad("2", 2, 0)],
            body, art.ToImmutable());
    }

    /// <summary>
    /// A generic single in-line footprint, used as a fallback when nothing better is known.
    /// </summary>
    public static Footprint SingleInline(int pins)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(pins, 1);
        var pads = ImmutableArray.CreateBuilder<Pad>(pins);
        for (var i = 0; i < pins; ++i) pads.Add(Pad((i + 1).ToString(CultureInfo.InvariantCulture), i, 0, i == 0));
        var body = new Rect2(new(-0.45, -0.7), new(pins - 0.55, 0.4));
        return new($"sil-{pins}", $"Generic SIL-{pins}", "Generic", pads.MoveToImmutable(), body,
            [new RectArt(body.Min, body.Max, ArtColors.GenericBody, "#303236", 0.05, 0.08),
             new TextArt(new((pins - 1) / 2.0, -0.15), 0.4, "{value}", ArtColors.LightText, MaxLength: pins - 0.2)],
            "Generic single in-line part");
    }

    /// <summary>
    /// A tube socket: <paramref name="pins"/> pins evenly round a circle (9 of 10 positions for a noval, 8 for an octal),
    /// pin 1 after the gap. Tube pins count clockwise seen from below, so counter-clockwise on the component side. They are rounded to the nearest holes. Real sockets do not fit a 2.54 mm
    /// grid: drill the holes out, or mount the socket on the chassis and run flying leads from these holes. The origin is
    /// the centre.
    /// </summary>
    public static Footprint TubeSocket(TubeBase kind)
    {
        var (pins, positions, radius, diameterMm, id, name) = kind == TubeBase.Octal
            ? (8, 8, 3.5, 33.0, "tube-octal", "Octal tube socket")
            : (9, 10, 2.5, 22.4, "tube-noval", "Noval (B9A) tube socket");
        var pads = ImmutableArray.CreateBuilder<Pad>(pins);
        var art = ImmutableArray.CreateBuilder<Artwork>();
        var r = MmToGrid(diameterMm) / 2;
        art.Add(new CircleArt(new(0, 0), r, "#1f1f22", "#000000", 0.05));
        art.Add(new CircleArt(new(0, 0), r * 0.42, "#2c2c30"));
        for (var i = 0; i < pins; ++i)
        {
            // The gap (noval) or the key (octal) is at the bottom; pin 1 is right of it and the others follow up that side.
            var angle = Math.PI / 2 - 2 * Math.PI * (i + (positions - pins + 1) / 2.0) / positions;
            var hole = new Vec2(radius * Math.Cos(angle), radius * Math.Sin(angle)).Round();
            pads.Add(Pad((i + 1).ToString(CultureInfo.InvariantCulture), hole.X, hole.Y, i == 0));
            art.Add(new CircleArt(hole, 0.22, "#c9a845"));
        }
        if (kind == TubeBase.Octal) art.Add(new RectArt(new(-0.18, r * 0.42 - 0.1), new(0.18, r * 0.42 + 0.35), "#2c2c30"));
        art.Add(new TextArt(new(0, 0), 0.5, "{value}", ArtColors.LightText, MaxLength: r * 0.8));
        return new(id, name, "Tube sockets", pads.MoveToImmutable(), Rect2.FromCenter(new(0, 0), 2 * r, 2 * r), art.ToImmutable(),
            "Pins rounded to the 2.54 mm grid: drill out, or chassis-mount the socket and wire it to these holes")
        { Height = kind == TubeBase.Octal ? 80 : 50 };
    }

    /// <summary>
    /// A small audio or output transformer (EI core): primary 1–2 on the left, secondary 3–4 on the right, the body
    /// between them.
    /// </summary>
    public static Footprint Transformer(int width = 8, int height = 6)
    {
        var art = ImmutableArray.CreateBuilder<Artwork>();
        var body = new Rect2(new(0.6, -0.8), new(width - 0.6, height - 0.2));
        art.Add(new RectArt(body.Min, body.Max, "#3d3f44", "#1d1e21", 0.05, 0.1));
        art.Add(new RectArt(new(body.Min.X + 0.6, body.Min.Y + 0.6), new(body.Max.X - 0.6, body.Max.Y - 0.6), "#b07a3a", "#7c5426", 0.05));
        art.Add(new TextArt(body.Center, 0.55, "{value}", ArtColors.LightText, MaxLength: width - 2));
        return new($"transformer-ei-{width}x{height}", $"Transformer, EI core, {width}×{height} holes", "Transformers",
            [Pad("1", 0, 0, square: true), Pad("2", 0, height - 1), Pad("3", width, 0), Pad("4", width, height - 1)],
            body.Union(new Rect2(new(-0.3, -1.05), new(width + 0.3, height + 0.05))), art.ToImmutable(), "Primary 1–2, secondary 3–4")
        { Height = 25 };
    }

    /// <summary>The can of an electrolytic, by its diameter: about as tall as common 25 V parts.</summary>
    public static double ElectrolyticHeightMm(double diameterMm) => Math.Max(7, (diameterMm * 1.6) + 3);

    /// <summary>An electrolytic laid down, its leads bent: the can lies on the board towards -Y. Pad 1 is the positive lead.</summary>
    public static Footprint ElectrolyticLying(int pitch, double diameterMm)
    {
        var (r, c, near) = (MmToGrid(diameterMm) / 2, pitch / 2.0, -MmToGrid(1.6));
        var far = near - MmToGrid(ElectrolyticHeightMm(diameterMm));
        var art = ImmutableArray.CreateBuilder<Artwork>();
        // The leads run straight into the foot of the can, closer together than the holes if it is thin.
        foreach (var x in (double[])[0, pitch]) art.Add(new LineArt(new(x, 0), new(c + Math.Clamp(x - c, -r * 0.6, r * 0.6), near), 0.2, ArtColors.Lead));
        art.Add(new RectArt(new(c - r, far), new(c + r, near), ArtColors.ElcoBody, "#0d1f4a", 0.05, 0.18));
        art.Add(new RectArt(new(c + (r * 0.4), far + 0.12), new(c + (r * 0.85), near - 0.12), ArtColors.ElcoStripe));
        art.Add(new TextArt(new(c - (r * 0.25), (near + far) / 2), Math.Min(0.5, r * 0.8), "{value}", ArtColors.LightText, Vertical: true, MaxLength: near - far - 0.3));
        return new($"radial-cp-{pitch}-d{F(diameterMm)}{Footprints.LyingSuffix}", $"Electrolytic capacitor, lying, Ø{diameterMm:0.#} mm, {pitch * 100} mil", "Capacitors",
            [Pad("1", 0, 0, square: true, "+"), Pad("2", pitch, 0, false, "-")],
            new Rect2(new(Math.Min(c - r, -0.3), far), new(Math.Max(c + r, pitch + 0.3), 0.3)), art.ToImmutable())
        { Height = diameterMm + 0.5 };
    }

    /// <summary>
    /// Solder pads for wires to a part off the board (a panel pot, a jack, a switch, a speaker, the supply): one hole per
    /// lead, with its name beside it. In a row two apart until each gets its own hole (<see cref="BoardPlacement.Leads"/>).
    /// </summary>
    public static Footprint WirePads(int pins, params string[] names)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(pins, 1);
        // Numbers that are not simply 1, 2, 3 have to be the pads' own names, or they would be taken for others'.
        var own = names.Where((n, i) => int.TryParse(n, NumberStyles.None, CultureInfo.InvariantCulture, out var number) && number != i + 1).Any();
        var pads = Enumerable.Range(0, pins).Select(i => Pad(own && i < names.Length ? names[i] : (i + 1).ToString(CultureInfo.InvariantCulture), 2 * i, 0, i == 0, i < names.Length ? [names[i]] : []));
        var id = names.Length == 0 ? $"{Footprints.WiresPrefix}{pins}" : $"{Footprints.WiresPrefix}{pins}:{string.Join(',', names)}";
        var row = new Footprint(id, $"Wires ×{pins}, off the board", "Off-board", [.. pads], default, [], "Holes for wires to a part mounted off the board") { Height = 1 };
        return Spread(row, [.. row.Pads.Select(p => p.Offset)]);
    }

    /// <summary>What an off-board part's wire is called: its name, or the pad's.</summary>
    public static string WireName(Pad pad) => pad.Aliases is [var name, ..] ? name : pad.Name;

    /// <summary>The wire pads with their holes elsewhere.</summary>
    internal static Footprint Spread(Footprint wires, IReadOnlyList<GridPoint> holes)
    {
        var art = ImmutableArray.CreateBuilder<Artwork>();
        for (var i = 0; i < holes.Count; ++i)
        {
            var label = WireName(wires.Pads[i]);
            Vec2 at = holes[i];
            // The wire's end, in its insulation's colour.
            art.Add(new CircleArt(at, 0.38, WireColours.OfLead(label, i), "#66000000", 0.05));
            art.Add(new CircleArt(at, 0.17, "#d4d7dc"));
            art.Add(new TextArt(at + new Vec2(0, -0.68), 0.4, $"{{ref}} {label}", ArtColors.LightText, MaxLength: 1.9));
        }
        return wires with
        {
            Pads = [.. wires.Pads.Select((p, i) => p with { Offset = holes[i] })],
            Body = holes.Select(h => Rect2.FromCenter(h, 0.8, 0.8)).Aggregate((a, b) => a.Union(b)),
            Artwork = art.ToImmutable(),
        };
    }

    /// <summary>
    /// Points along a circular arc (Y down, angles in radians clockwise from +X). Used as a closed polygon,
    /// the end points are joined by a chord, giving a circular segment.
    /// </summary>
    private static ImmutableArray<Vec2> Arc(Vec2 center, double radius, double from, double to)
    {
        var steps = Math.Max(4, (int)Math.Ceiling(Math.Abs(to - from) / (2 * Math.PI) * 72));
        var points = ImmutableArray.CreateBuilder<Vec2>(steps + 1);
        for (var i = 0; i <= steps; ++i)
        {
            var a = from + (to - from) * i / steps;
            points.Add(new(center.X + radius * Math.Cos(a), center.Y + radius * Math.Sin(a)));
        }
        return points.MoveToImmutable();
    }

    private static Pad Pad(string name, int x, int y, bool square = false, params string[] aliases) =>
        new(name, new GridPoint(x, y), [.. aliases], square ? PadShape.Square : PadShape.Round);

    /// <summary>Millimetres in hole pitches (2.54 mm).</summary>
    public static double MmToGrid(double mm) => mm / 2.54;
}
