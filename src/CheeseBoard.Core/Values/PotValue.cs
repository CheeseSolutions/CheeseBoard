namespace CheeseBoard.Core.Values;

/// <summary>How a pot's resistance follows its knob.</summary>
public enum PotTaper
{
    /// <summary>B: the resistance follows the rotation.</summary>
    Linear,

    /// <summary>A (audio): slow at first, 15 % of the track at half turn. For volume controls.</summary>
    Log,

    /// <summary>C (reverse audio): fast at first, 85 % of the track at half turn. For rate controls.</summary>
    ReverseLog,
}

/// <summary>
/// A pot's value as it is printed on one: the resistance of its track and the letter of its taper, in either order
/// (<c>A100k</c>, <c>100kA</c>, <c>B10k</c>, <c>C250K</c>). Without a letter it is linear.
/// </summary>
public sealed record PotValue(double Ohms, PotTaper Taper)
{
    /// <summary>How much of a log pot's track is behind the wiper at half turn.</summary>
    private const double Middle = 0.15;

    public static bool TryParse(string? text, out PotValue value)
    {
        value = new(0, PotTaper.Linear);
        var s = (text ?? "").Split('/')[0].Trim();
        if (s.Length == 0) return false;
        // No resistance starts or ends with one of these letters, so they can only be the taper.
        if (TaperOf(s[0]) is { } before && ValueText.TryParse(s[1..], Unit.Ohm, out var ohms) && ohms > 0)
        {
            value = new(ohms, before);
            return true;
        }
        if (TaperOf(s[^1]) is { } after && ValueText.TryParse(s[..^1], Unit.Ohm, out ohms) && ohms > 0)
        {
            value = new(ohms, after);
            return true;
        }
        if (!ValueText.TryParse(s, Unit.Ohm, out ohms) || ohms <= 0) return false;
        value = new(ohms, PotTaper.Linear);
        return true;
    }

    private static PotTaper? TaperOf(char letter) => letter switch
    {
        'A' or 'a' => PotTaper.Log,
        'B' or 'b' => PotTaper.Linear,
        'C' or 'c' => PotTaper.ReverseLog,
        _ => null,
    };

    /// <summary>The value text <paramref name="text"/> with another taper: the resistance stays as it was written.</summary>
    public static string WithTaper(string text, PotTaper taper)
    {
        var s = text.Trim();
        if (!TryParse(s, out _)) return text;
        if (TaperOf(s[0]) is not null) s = s[1..].Trim();
        else if (!s.Contains('/', StringComparison.Ordinal) && TaperOf(s[^1]) is not null) s = s[..^1].Trim();
        return taper switch { PotTaper.Log => "A", PotTaper.ReverseLog => "C", _ => "B" } + s;
    }

    /// <summary>
    /// The part of the track between pin 1 and the wiper, 0 to 1, with the knob turned to <paramref name="rotation"/>
    /// (0 to 1).
    /// </summary>
    public double Fraction(double rotation)
    {
        rotation = Math.Clamp(rotation, 0, 1);
        return Taper switch
        {
            PotTaper.Log => Curve(rotation),
            PotTaper.ReverseLog => 1 - Curve(1 - rotation),
            _ => rotation,
        };
    }

    // An exponential through (0, 0), (1/2, Middle) and (1, 1): real tracks approximate one with two or three straight pieces.
    private static double Curve(double x)
    {
        const double root = 1 / Middle - 1;
        return (Math.Pow(root, 2 * x) - 1) / (root * root - 1);
    }
}
