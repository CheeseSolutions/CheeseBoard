using System.Globalization;

namespace CheeseBoard.Core.Values;

/// <summary>
/// Reading and writing component values as people and SPICE write them: <c>4k7</c>, <c>10 kΩ</c>, <c>100nF</c>,
/// <c>2u2</c>, <c>1meg</c>, <c>4.7µF/25V</c>.
/// </summary>
/// <remarks>
/// Prefixes: f p n u/µ m k M G T, plus SPICE's <c>meg</c>. <c>M</c> is mega and <c>m</c> milli, except that SPICE writes
/// mega as <c>meg</c> and milli as <c>m</c> in either case; <see cref="FormatSpice"/> therefore writes <c>meg</c> and
/// never <c>M</c>. RKM notation puts the prefix where the decimal point goes (<c>4k7</c> = 4.7k, <c>1R5</c> = 1.5 Ω).
/// </remarks>
public static class ValueText
{
    private static readonly (string Prefix, double Factor)[] ParsePrefixes =
    [
        ("meg", 1e6), ("f", 1e-15), ("p", 1e-12), ("n", 1e-9), ("u", 1e-6), ("µ", 1e-6), ("μ", 1e-6), ("m", 1e-3),
        ("k", 1e3), ("K", 1e3), ("M", 1e6), ("G", 1e9), ("T", 1e12),
    ];

    private static readonly (double Factor, string Prefix)[] FormatPrefixes =
    [
        (1e12, "T"), (1e9, "G"), (1e6, "M"), (1e3, "k"), (1, ""), (1e-3, "m"), (1e-6, "µ"), (1e-9, "n"), (1e-12, "p"),
        (1e-15, "f"),
    ];

    /// <summary>
    /// Parses a value. A trailing unit symbol must match <paramref name="unit"/> (or be absent); anything after a
    /// <c>/</c> or after a space following the unit, like a voltage rating, is ignored.
    /// </summary>
    public static bool TryParse(string? text, Unit unit, out double value)
    {
        value = 0;
        if (string.IsNullOrWhiteSpace(text)) return false;
        var s = text.Split('/')[0].Trim();
        if (TryParseCompact(s.Replace(" ", "", StringComparison.Ordinal), unit, out value)) return true;
        var first = s.Split(' ', StringSplitOptions.RemoveEmptyEntries)[0];
        return TryParseCompact(first, unit, out value);
    }

    /// <summary>Like <see cref="TryParse"/>, or null.</summary>
    public static double? Parse(string? text, Unit unit) => TryParse(text, unit, out var v) ? v : null;

    /// <summary>A value for people: three significant digits, an SI prefix and the unit (<c>4.7 kΩ</c>, <c>100 nF</c>).</summary>
    public static string Format(double value, Unit unit)
    {
        var (mantissa, prefix) = Scale(RoundSignificant(value, 3), FormatPrefixes);
        var symbol = prefix + unit.Symbol();
        var number = mantissa.ToString("0.##", CultureInfo.InvariantCulture);
        return symbol.Length == 0 ? number : $"{number} {symbol}";
    }

    /// <summary>A value for a SPICE netlist: no unit, ASCII prefixes, <c>meg</c> for mega (<c>4.7k</c>, <c>1meg</c>).</summary>
    public static string FormatSpice(double value)
    {
        if (value == 0) return "0";
        var (mantissa, prefix) = Scale(value, FormatPrefixes);
        prefix = prefix switch
        {
            "M" => "meg",
            "µ" => "u",
            _ => prefix,
        };
        return mantissa.ToString("0.#########", CultureInfo.InvariantCulture) + prefix;
    }

    private static double RoundSignificant(double value, int digits)
    {
        if (value == 0 || double.IsNaN(value) || double.IsInfinity(value)) return value;
        var scale = Math.Pow(10, digits - 1 - (int)Math.Floor(Math.Log10(Math.Abs(value))));
        return Math.Round(value * scale) / scale;
    }

    private static (double Mantissa, string Prefix) Scale(double value, (double Factor, string Prefix)[] prefixes)
    {
        if (value == 0 || double.IsNaN(value) || double.IsInfinity(value)) return (value, "");
        var magnitude = Math.Abs(value);
        foreach (var (factor, prefix) in prefixes)
        {
            // Round first so that 999.9999k becomes 1M rather than 1000k.
            if (Math.Round(magnitude / factor, 9) >= 1) return (Math.Round(value / factor, 9), prefix);
        }
        var last = prefixes[^1];
        return (value / last.Factor, last.Prefix);
    }

    private static bool TryParseCompact(string s, Unit unit, out double value)
    {
        value = 0;
        var i = 0;
        var negative = false;
        if (i < s.Length && (s[i] == '-' || s[i] == '+'))
        {
            negative = s[i] == '-';
            ++i;
        }
        var start = i;
        while (i < s.Length && (char.IsAsciiDigit(s[i]) || s[i] == '.' || s[i] == ','))
        {
            ++i;
        }
        var numberText = s[start..i].Replace(',', '.');
        if (numberText.Length == 0 || numberText.Count(c => c == '.') > 1) return false;
        if (!double.TryParse(numberText, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var number))
        {
            return false;
        }
        // Scientific notation: 1e-6, 2.2E3.
        if (i + 1 < s.Length && (s[i] == 'e' || s[i] == 'E') && (char.IsAsciiDigit(s[i + 1]) || s[i + 1] is '-' or '+'))
        {
            var expStart = i + 1;
            var j = expStart + 1;
            while (j < s.Length && char.IsAsciiDigit(s[j]))
            {
                ++j;
            }
            if (int.TryParse(s[expStart..j], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var exp))
            {
                number *= Math.Pow(10, exp);
                i = j;
            }
        }
        var factor = 1.0;
        var rest = s[i..];
        var hadPoint = numberText.Contains('.', StringComparison.Ordinal);
        var prefixMatched = false;
        foreach (var (prefix, f) in ParsePrefixes)
        {
            if (rest.StartsWith(prefix, StringComparison.Ordinal) && !IsUnitSymbol(rest, unit))
            {
                factor = f;
                rest = rest[prefix.Length..];
                prefixMatched = true;
                break;
            }
        }
        // RKM: "1R5" is 1.5 Ω, "4R7" 4.7 Ω (R as the decimal point of a resistance).
        if (!prefixMatched && unit == Unit.Ohm && rest.Length > 1 && (rest[0] == 'R' || rest[0] == 'r') && char.IsAsciiDigit(rest[1]))
        {
            prefixMatched = true;
            rest = rest[1..];
        }
        if (prefixMatched && !hadPoint)
        {
            var digits = 0;
            while (digits < rest.Length && char.IsAsciiDigit(rest[digits]))
            {
                ++digits;
            }
            if (digits > 0)
            {
                number += double.Parse(rest[..digits], CultureInfo.InvariantCulture) / Math.Pow(10, digits);
                rest = rest[digits..];
            }
        }
        if (!IsUnitOrNothing(rest, unit)) return false;
        value = (negative ? -number : number) * factor;
        return true;
    }

    private static bool IsUnitSymbol(string rest, Unit unit) =>
        unit != Unit.None && rest.Length > 0 && IsUnitOrNothing(rest, unit);

    private static bool IsUnitOrNothing(string rest, Unit unit)
    {
        if (rest.Length == 0) return true;
        string[] symbols = unit switch
        {
            Unit.Ohm => ["Ω", "Ω", "ohms", "ohm", "R", "r"],
            Unit.Farad => ["F", "f"],
            Unit.Henry => ["H", "h"],
            Unit.Volt => ["V", "v"],
            Unit.Ampere => ["A", "a"],
            Unit.Watt => ["W", "w"],
            Unit.Hertz => ["Hz", "hz", "HZ"],
            Unit.Second => ["s", "sec"],
            _ => [],
        };
        return symbols.Any(sym => string.Equals(rest, sym, StringComparison.OrdinalIgnoreCase));
    }
}
