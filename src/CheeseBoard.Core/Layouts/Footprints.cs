using System.Collections.Concurrent;
using System.Globalization;
using System.Text.RegularExpressions;
using CheeseBoard.Core.Documents;
using CheeseBoard.Core.Library;
using CheeseBoard.Core.Values;
using static CheeseBoard.Core.Layouts.FootprintGenerators;

namespace CheeseBoard.Core.Layouts;

/// <summary>
/// The footprint library for grid boards. Footprints are generated from their id (<c>axial-r-4</c>, <c>dip-8-w3</c>), so a
/// file stores only the id and opens the same everywhere; <see cref="DefaultFor"/> picks one for a schematic component.
/// </summary>
public static partial class Footprints
{
    /// <summary>The ids of footprints that are holes for an off-board part's wires start with this.</summary>
    public const string WiresPrefix = "wires-";

    /// <summary>The ids of parts laid down on the board end with this.</summary>
    public const string LyingSuffix = "-lying";

    private static readonly ConcurrentDictionary<string, Footprint?> Cache = new(StringComparer.Ordinal);

    /// <summary>The footprint with an id, or null if no generator makes it.</summary>
    public static Footprint? Find(string id) => Cache.GetOrAdd(id, Generate);

    /// <summary>The footprints offered for choosing, by category.</summary>
    public static IReadOnlyList<Footprint> Presets { get; } =
    [
        .. new[] { 3, 4, 5, 6 }.Select(n => Axial(n)),
        Axial(5, AxialKind.Resistor, 9, 3.2),
        Axial(6, AxialKind.Resistor, 11.9, 4.5),
        AxialStanding(1),
        Axial(4, AxialKind.GlassDiode, 3.5, 1.8),
        Axial(5, AxialKind.Diode, 5.2, 2.7),
        AxialStanding(1, AxialKind.Diode),
        Radial(1, 4, RadialKind.Ceramic),
        Radial(2, 5, RadialKind.Ceramic),
        Radial(2, 7.2, RadialKind.Film),
        Radial(2, 7.2, RadialKind.Film, 6),
        Radial(3, 10, RadialKind.Film),
        Radial(4, 13, RadialKind.Film, 6),
        Radial(6, 18, RadialKind.Film, 7),
        Radial(1, 5, RadialKind.Electrolytic),
        Radial(1, 6.3, RadialKind.Electrolytic),
        Radial(2, 8, RadialKind.Electrolytic),
        Radial(2, 10, RadialKind.Electrolytic),
        Radial(2, 13, RadialKind.Electrolytic),
        Radial(3, 16, RadialKind.Electrolytic),
        Radial(3, 18, RadialKind.Electrolytic),
        .. new[] { (1, 5), (1, 6.3), (2, 8), (2, 10), (2, 13), (3, 16) }.Select(x => ElectrolyticLying(x.Item1, x.Item2)),
        Led(3),
        Led(5),
        To92(),
        To220(),
        To220Lying(),
        To126(),
        Bridge(),
        .. new[] { 8, 14, 16 }.Select(n => Dip(n)),
        Potentiometer(),
        PanelPot(1),
        PanelPot(2),
        PanelPotStanding(1),
        PanelPotStanding(2),
        Ldr(),
        TubeSocket(TubeBase.Noval),
        TubeSocket(TubeBase.Octal),
        Transformer(),
        .. new[] { 1, 2, 3, 4 }.Select(n => PinHeader(1, n)),
        TerminalBlock(2),
        TerminalBlock(3),
        WirePads(2),
        WirePads(3),
        TactileSwitch(),
        ToggleSwitch(1),
        ToggleSwitch(2),
        ToggleSwitch(3),
        RotarySwitch(),
    ];

    /// <summary>The footprint a component gets on a grid board unless the layout says otherwise.</summary>
    public static string DefaultFor(Part part, SchematicComponent component, LayoutKind board)
    {
        var id = DefaultFor(part, component);
        if (board != LayoutKind.Breadboard || Find(id) is not { } footprint || Breadboard.Fits(footprint)) return id;
        // It stands beside the breadboard, on wires.
        return OffBoardFor(part, component);
    }

    /// <summary>The footprint of a component that is not on the board: a hole for each of its wires, named like its pins.</summary>
    public static string OffBoardFor(Part part, SchematicComponent component)
    {
        if (DefaultFor(part, component) is var usual && usual.StartsWith(WiresPrefix, StringComparison.Ordinal)) return usual;
        var pins = part.Symbol.Pins.OrderBy(p => int.TryParse(p.Number, NumberStyles.None, CultureInfo.InvariantCulture, out var n) ? n : int.MaxValue).ToList();
        // Names go with pins numbered from 1 on; else the numbers have to tell them apart.
        var numbered = pins.Select((p, i) => p.Number == (i + 1).ToString(CultureInfo.InvariantCulture)).All(ok => ok);
        var named = numbered && pins.Select(p => p.Name).Distinct().Count() == pins.Count && pins.All(p => p.Name.Length > 0 && !p.Name.AsSpan().ContainsAny(',', ':'));
        return $"{WiresPrefix}{pins.Count}:{string.Join(',', pins.Select(p => named ? p.Name : p.Number))}";
    }

    /// <summary>The footprint a component gets by itself, whatever the board.</summary>
    public static string DefaultFor(Part part, SchematicComponent component)
    {
        if (part.Footprint is { } own && Find(own) is not null) return own;
        var value = component.Value.Trim().ToUpperInvariant();
        var spice = part.Spice ?? BuiltInParts.Find(part.Id)?.Spice;
        var kind = spice?.Kind;
        var pins = part.Symbol.Pins.Length;
        var id = part.Id.StartsWith(BuiltInParts.Prefix, StringComparison.Ordinal) ? part.Id[BuiltInParts.Prefix.Length..] : "";
        if (id.StartsWith("diode", StringComparison.Ordinal) || id.StartsWith("zener", StringComparison.Ordinal) || id.StartsWith("led", StringComparison.Ordinal))
        {
            return id switch
            {
                _ when id.Contains("led", StringComparison.Ordinal) => "led-5",
                _ when id.Contains("zener", StringComparison.Ordinal) => "axial-dg-4-3.5x1.8",
                _ when value.Contains("4148", StringComparison.Ordinal) => "axial-dg-4-3.5x1.8",
                _ => "axial-d-5-5.2x2.7",
            };
        }
        if (id == "speaker") return "wires-2";
        if (id.StartsWith("regulator", StringComparison.Ordinal)) return PackageFor(value);
        if (id == "bridge") return "bridge-kbp";
        return kind switch
        {
            SpiceKind.Resistor => "axial-r-4",
            SpiceKind.Potentiometer when spice!.MoreUnits.Length > 0 => "pot-16mm-dual",
            SpiceKind.Potentiometer => "trimpot-inline",
            SpiceKind.LightResistor => "ldr-5",
            SpiceKind.Thermistor => "radial-c-2-d5",
            SpiceKind.Capacitor when id.Contains("polarized", StringComparison.Ordinal) => ElectrolyticFor(component.Value),
            SpiceKind.Capacitor => ValueText.Parse(component.Value, Unit.Farad) is { } f && f < 1e-9 ? "radial-c-1-d4" : FilmFor(component.Value),
            SpiceKind.Inductor => "axial-r-4",
            SpiceKind.Transformer => "transformer-ei-8x6",
            SpiceKind.Diode => "axial-d-5-5.2x2.7",
            SpiceKind.Bjt or SpiceKind.Jfet or SpiceKind.Mosfet =>
                PackageFor(value),
            SpiceKind.VoltageSource or SpiceKind.SignalSource => "wires-2:+,-",
            SpiceKind.Switch when spice!.Momentary => "tactile-6mm",
            SpiceKind.Switch when pins == 2 => "wires-2",
            SpiceKind.Switch when spice!.Pins.Length > 3 => "rotary-12",
            SpiceKind.Switch when spice!.MoreUnits.Length is 1 or 2 => spice.MoreUnits.Length == 1 ? "switch-2pdt" : "switch-3pdt",
            SpiceKind.Switch => "wires-3:1,C,3",
            SpiceKind.Subcircuit when part.ReferencePrefix == "V" =>
                value is "6V6" or "6L6" or "EL34" or "KT88" or "6550" or "5881" or "6SN7" or "5AR4" ? "tube-octal" : "tube-noval",
            SpiceKind.Subcircuit when pins <= 8 => "dip-8-w3",
            _ when id.StartsWith("jack", StringComparison.Ordinal) => "wires-2:T,S",
            _ when DipFor(part) is { } dip => dip,
            _ => pins <= 3 && part.ReferencePrefix is "Q" ? "to92" : $"wires-{Math.Max(1, pins)}",
        };
    }

    // An imported IC whose pins are numbered like a DIP's.
    private static string? DipFor(Part part)
    {
        if (part.ReferencePrefix is not ("U" or "IC")) return null;
        var last = 0;
        foreach (var pin in part.Symbol.Pins)
        {
            if (!int.TryParse(pin.Number, NumberStyles.None, CultureInfo.InvariantCulture, out var n) || n < 1) return null;
            last = Math.Max(last, n);
        }
        return last is >= 4 and <= 40 ? $"dip-{Math.Max(8, last + last % 2)}-w{(last >= 24 ? 6 : 3)}" : null;
    }

    // Small BD types (BD135 to BD140, BD233 to BD238) are TO-126, the others and the power families TO-220.
    private static string PackageFor(string value) => value switch
    {
        _ when SmallBd().IsMatch(value) => "to126",
        _ when PowerPart().IsMatch(value) => "to220",
        _ => "to92",
    };

    // Box capacitors on 5 mm leads get thicker up to 1 µF; above it they are longer.
    private static string FilmFor(string value) => ValueText.Parse(value, Unit.Farad) switch
    {
        null or <= 230e-9 => "radial-film-2-w7.2",
        <= 1.05e-6 => "radial-film-2-w7.2x6",
        _ => "radial-film-4-w13x6",
    };

    // Electrolytics grow with capacitance (at 25 V): 5 mm up to 10 µF, 6.3 mm to 100 µF, 8 mm to 470 µF, 10 mm to
    // 1000 µF, 13 mm to 2200 µF, then 16 mm.
    private static string ElectrolyticFor(string value) => ValueText.Parse(value, Unit.Farad) switch
    {
        null or <= 10.5e-6 => "radial-cp-1-d5",
        <= 105e-6 => "radial-cp-1-d6.3",
        <= 500e-6 => "radial-cp-2-d8",
        <= 1100e-6 => "radial-cp-2-d10",
        <= 2300e-6 => "radial-cp-2-d13",
        _ => "radial-cp-3-d16",
    };

    private static Footprint? Generate(string id)
    {
        if (Presets.FirstOrDefault(p => p.Id == id) is { } preset) return preset;
        if (id.StartsWith(CustomFootprint.Prefix, StringComparison.Ordinal)) return CustomFootprint.Parse(id);
        Match m;
        if ((m = AxialResistor().Match(id)).Success) return m.Groups[2].Success ? Axial(I(m, 1), AxialKind.Resistor, D(m, 2), D(m, 3)) : Axial(I(m, 1));
        if ((m = AxialStandingId().Match(id)).Success)
        {
            var kind = m.Groups[1].Value switch { "r" => AxialKind.Resistor, "dg" => AxialKind.GlassDiode, _ => AxialKind.Diode };
            return AxialStanding(I(m, 2), kind);
        }
        if ((m = AxialDiode().Match(id)).Success) return Axial(I(m, 2), m.Groups[1].Value == "dg" ? AxialKind.GlassDiode : AxialKind.Diode, D(m, 3), D(m, 4));
        if ((m = LyingId().Match(id)).Success) return ElectrolyticLying(I(m, 1), D(m, 2));
        if ((m = RadialId().Match(id)).Success)
        {
            var kind = m.Groups[1].Value switch { "cp" => RadialKind.Electrolytic, "c" => RadialKind.Ceramic, _ => RadialKind.Film };
            return Radial(I(m, 2), D(m, 3), kind, m.Groups[4].Success ? D(m, 4) : 0);
        }
        if ((m = LedId().Match(id)).Success) return Led(D(m, 1));
        if ((m = DipId().Match(id)).Success && I(m, 1) is >= 2 and <= 64 && I(m, 1) % 2 == 0) return Dip(I(m, 1), I(m, 2));
        if ((m = HeaderId().Match(id)).Success) return PinHeader(I(m, 2), I(m, 3), m.Groups[1].Value == "socket");
        if ((m = TerminalId().Match(id)).Success) return TerminalBlock(I(m, 1), I(m, 2));
        if ((m = SilId().Match(id)).Success) return SingleInline(I(m, 1));
        if ((m = TransformerId().Match(id)).Success) return Transformer(I(m, 1), I(m, 2));
        if ((m = WiresId().Match(id)).Success)
        {
            var names = m.Groups[2].Success ? m.Groups[2].Value.Split(',') : [];
            return WirePads(I(m, 1), names);
        }
        return id switch
        {
            "to92" => To92(),
            "to220" => To220(),
            "to220-lying" => To220Lying(),
            "to126" => To126(),
            "bridge-kbp" => Bridge(),
            "trimpot-inline" => Potentiometer(),
            "tactile-6mm" => TactileSwitch(),
            "pot-16mm" => PanelPot(1),
            "pot-16mm-dual" => PanelPot(2),
            "pot-16mm-standing" => PanelPotStanding(1),
            "pot-16mm-dual-standing" => PanelPotStanding(2),
            "ldr-5" => Ldr(),
            "switch-1pdt" => ToggleSwitch(1),
            "switch-2pdt" => ToggleSwitch(2),
            "switch-3pdt" => ToggleSwitch(3),
            "rotary-12" => RotarySwitch(),
            "crystal-hc49" => CrystalHc49(),
            "tube-noval" => TubeSocket(TubeBase.Noval),
            "tube-octal" => TubeSocket(TubeBase.Octal),
            _ => null,
        };
    }

    private static int I(Match m, int group) => int.Parse(m.Groups[group].Value, CultureInfo.InvariantCulture);

    private static double D(Match m, int group) => double.Parse(m.Groups[group].Value, CultureInfo.InvariantCulture);

    [GeneratedRegex(@"^axial-r-(\d{1,2})(?:-([\d.]+)x([\d.]+))?$")]
    private static partial Regex AxialResistor();

    [GeneratedRegex(@"^axial-(r|d|dg)-standing-(\d{1,2})$")]
    private static partial Regex AxialStandingId();

    [GeneratedRegex(@"^axial-(d|dg)-(\d{1,2})-([\d.]+)x([\d.]+)$")]
    private static partial Regex AxialDiode();

    [GeneratedRegex(@"^radial-(cp|c|film)-(\d{1,2})-[dw]([\d.]+)(?:x([\d.]+))?$")]
    private static partial Regex RadialId();

    [GeneratedRegex(@"^radial-cp-(\d{1,2})-d([\d.]+)-lying$")]
    private static partial Regex LyingId();

    [GeneratedRegex("^BD(13[5-9]|140|23[3-8])")]
    private static partial Regex SmallBd();

    [GeneratedRegex(@"^(TIP|IRF|IRL|MJE|BD\d|BUZ|LM317(?!L)|LM337(?!L)|LM78(?!L)|LM79(?!L)|78\d\d|79\d\d|L78\d|L79\d|LM1117)")]
    private static partial Regex PowerPart();

    [GeneratedRegex(@"^led-([\d.]+)$")]
    private static partial Regex LedId();

    [GeneratedRegex(@"^dip-(\d{1,2})-w(\d{1,2})$")]
    private static partial Regex DipId();

    [GeneratedRegex(@"^(header|socket)-(\d{1,2})x(\d{1,2})$")]
    private static partial Regex HeaderId();

    [GeneratedRegex(@"^terminal-(\d{1,2})-p(\d{1,2})$")]
    private static partial Regex TerminalId();

    [GeneratedRegex(@"^sil-(\d{1,2})$")]
    private static partial Regex SilId();

    [GeneratedRegex(@"^transformer-ei-(\d{1,2})x(\d{1,2})$")]
    private static partial Regex TransformerId();

    [GeneratedRegex(@"^wires-(\d{1,2})(?::([^:]+))?$")]
    private static partial Regex WiresId();
}
