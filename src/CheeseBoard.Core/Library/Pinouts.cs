using System.Text.RegularExpressions;

namespace CheeseBoard.Core.Library;

/// <summary>
/// The lead order of common transistors and regulators by part number, in pad order (TO-92 flat side towards you and leads down, TO-220
/// and TO-126 from the front). Symbols do not show it, and a wrong one is only found on the finished board.
/// </summary>
public static partial class Pinouts
{
    // The number has to match up to its letters: BC547 covers BC547B and BC547-40, not BC5470.
    private static readonly (SpiceKind Kind, string Pinout, string[] Numbers)[] Known =
    [
        (SpiceKind.Bjt, "EBC",
        [
            "2N3904", "2N3906", "2N4401", "2N4403", "2N5087", "2N5088", "2N5089", "2N5401", "2N5551", "2N2222", "PN2222", "2N2219", "2N2905", "2N2907", "PN2907",
            "MPSA06", "MPSA13", "MPSA14", "MPSA18", "MPSA42", "MPSA56", "MPSA92", "BC107", "BC108", "BC109", "BC177", "BC178", "BC179",
        ]),
        (SpiceKind.Bjt, "CBE",
        [
            "BC182", "BC212", "BC237", "BC238", "BC239", "BC307", "BC308", "BC309", "BC327", "BC328", "BC337", "BC338", "BC516", "BC517",
            "BC546", "BC547", "BC548", "BC549", "BC550", "BC556", "BC557", "BC558", "BC559", "BC560",
        ]),
        (SpiceKind.Bjt, "ECB",
        [
            "BC635", "BC636", "BC637", "BC638", "BC639", "BC640", "2SC945", "2SC1815", "2SA1015",
            "BD135", "BD136", "BD137", "BD138", "BD139", "BD140", "BD233", "BD234", "BD235", "BD236", "BD237", "BD238",
        ]),
        (SpiceKind.Bjt, "BCE",
        [
            "TIP29", "TIP30", "TIP31", "TIP32", "TIP41", "TIP42", "TIP120", "TIP121", "TIP122", "TIP125", "TIP126", "TIP127", "BD249", "BD250",
            "MJE13005", "MJE13007", "MJE13009", "MJE3055", "MJE2955",
        ]),
        (SpiceKind.Jfet, "DSG", ["J111", "J112", "J113", "J201", "J202", "2N5457", "2N5458", "2N5459", "2N5484", "2N5485", "2N5486", "MPF102"]),
        (SpiceKind.Jfet, "DGS", ["J174", "J175", "J176", "J177", "BF244"]),
        (SpiceKind.Jfet, "GSD", ["BF245"]),
        (SpiceKind.Mosfet, "SGD", ["2N7000"]),
        (SpiceKind.Mosfet, "DGS", ["BS107", "BS108", "BS170", "BS250"]),
        (SpiceKind.Mosfet, "GDS", ["IRF510", "IRF520", "IRF530", "IRF540", "IRF630", "IRF640", "IRF740", "IRF840", "IRF3205", "IRF4905", "IRF9520", "IRF9530", "IRF9540", "IRLZ24", "IRLZ34", "IRLZ44", "IRL540"]),
    ];

    private static readonly Dictionary<string, (SpiceKind Kind, string Pinout)> ByNumber =
        Known.SelectMany(k => k.Numbers.Select(n => (n, k.Kind, k.Pinout))).ToDictionary(k => k.n, k => (k.Kind, k.Pinout), StringComparer.Ordinal);

    /// <summary>The lead order of a transistor (BC547B → CBE) or fixed regulator (78L05 → OGI) by its part number, or null if it is not known.</summary>
    public static string? Find(SpiceKind kind, string value)
    {
        var number = Normalize(value);
        if (kind == SpiceKind.Subcircuit) return Regulator().Match(number) is { Success: true } r ? r.Groups[1].Value == "79" ? "GIO" : r.Groups[2].Value == "L" ? "OGI" : "IGO" : null;
        for (var length = number.Length; length >= 4; --length)
        {
            if (length < number.Length && char.IsAsciiDigit(number[length])) continue;
            if (ByNumber.TryGetValue(number[..length], out var known)) return known.Kind == kind ? known.Pinout : null;
        }
        return null;
    }

    /// <summary>Whether a part is a built-in transistor, whose leads can be put in any order.</summary>
    public static bool HasPinout(Part part) => PinoutOf(part) is not null;

    /// <summary>The lead order of a built-in transistor (EBC), or null for any other part.</summary>
    public static string? PinoutOf(Part part) =>
        part.Id.StartsWith(BuiltInParts.Prefix, StringComparison.Ordinal) && (part.Spice?.Kind is SpiceKind.Bjt or SpiceKind.Jfet or SpiceKind.Mosfet || part.Id.StartsWith(BuiltInParts.Prefix + "regulator:", StringComparison.Ordinal))
            && part.Id.LastIndexOf(':') is var at && at >= BuiltInParts.Prefix.Length ? part.Id[(at + 1)..] : null;

    /// <summary>The lead orders a built-in transistor can have.</summary>
    public static IReadOnlyList<string> Choices(Part part) => PinoutOf(part) is null ? [] : part.Spice!.Kind switch
    {
        SpiceKind.Subcircuit => RegulatorOrders,
        SpiceKind.Bjt => BjtOrders,
        _ => FetOrders,
    };

    // The same lists each time: a list box given a new one writes its old choice back.
    private static readonly string[] RegulatorOrders = ["IGO", "OGI", "GIO"];
    private static readonly string[] BjtOrders = ["EBC", "CBE", "ECB", "BCE", "BEC", "CEB"];
    private static readonly string[] FetOrders = ["DSG", "DGS", "SGD", "GSD", "GDS", "SDG"];

    /// <summary>The same built-in transistor with its leads in another order; its symbol looks the same.</summary>
    public static Part With(Part part, string pinout) => PinoutOf(part) is null ? part : part.Spice!.Kind switch
    {
        SpiceKind.Subcircuit => BuiltInParts.Regulator(pinout),
        SpiceKind.Bjt => BuiltInParts.Bjt(part.Spice.Polarity == "PNP", pinout),
        SpiceKind.Jfet => BuiltInParts.Jfet(part.Spice.Polarity == "PJF", pinout),
        _ => BuiltInParts.Mosfet(pinout, part.Spice.Polarity == "PMOS"),
    };

    /// <summary>The output voltage of a fixed regulator by its number (7805 → 5, 79L12 → −12), or null.</summary>
    public static double? RegulatorVolts(string value) => Regulator().Match(Normalize(value)) is { Success: true } r
        ? double.Parse(r.Groups[3].Value, System.Globalization.CultureInfo.InvariantCulture) * (r.Groups[1].Value == "79" ? -1 : 1) : null;

    [GeneratedRegex(@"^(?:[A-Z]{1,3})?(78|79)(L|M|S|T)?(\d\d)[A-Z]*$")]
    private static partial Regex Regulator();

    private static string Normalize(string value) => value.Trim().Replace(" ", "", StringComparison.Ordinal).ToUpperInvariant();
}
