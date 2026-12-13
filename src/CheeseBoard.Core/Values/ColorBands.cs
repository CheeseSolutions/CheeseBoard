namespace CheeseBoard.Core.Values;

/// <summary>A colour of a resistor band. The artwork maps it to a physical colour, not a theme colour.</summary>
public enum BandColor
{
    None,
    Pink,
    Silver,
    Gold,
    Black,
    Brown,
    Red,
    Orange,
    Yellow,
    Green,
    Blue,
    Violet,
    Gray,
    White,
}

/// <summary>
/// The bands of a resistor: 4 bands (two digits, multiplier, tolerance) or 5 bands (three digits, multiplier,
/// tolerance). <see cref="Digit3"/> is <see cref="BandColor.None"/> for 4 bands.
/// </summary>
public readonly record struct ColorBands(BandColor Digit1, BandColor Digit2, BandColor Digit3, BandColor Multiplier, BandColor Tolerance)
{
    /// <summary>The bands in drawing order, skipping missing ones.</summary>
    public IEnumerable<BandColor> Bands
    {
        get
        {
            yield return Digit1;
            yield return Digit2;
            if (Digit3 != BandColor.None) yield return Digit3;
            yield return Multiplier;
            if (Tolerance != BandColor.None) yield return Tolerance;
        }
    }

    /// <summary>
    /// The colour code of a resistance. Two significant digits use 4 bands with the given tolerance (gold, 5%); a value
    /// that needs three (like 4.99k) uses 5 bands with brown (1%).
    /// </summary>
    public static ColorBands For(double ohms, BandColor tolerance = BandColor.Gold)
    {
        if (ohms <= 0) return new(BandColor.Black, BandColor.None, BandColor.None, BandColor.Black, tolerance);
        var exponent = (int)Math.Floor(Math.Log10(ohms));
        var three = (int)Math.Round(ohms / Math.Pow(10, exponent - 2), MidpointRounding.AwayFromZero);
        if (three >= 1000)
        {
            three /= 10;
            ++exponent;
        }
        if (three % 10 != 0 && exponent - 2 >= -2)
        {
            return new(Digit(three / 100), Digit(three / 10 % 10), Digit(three % 10), MultiplierBand(exponent - 2), BandColor.Brown);
        }
        var two = (int)Math.Round(three / 10.0, MidpointRounding.AwayFromZero);
        if (two >= 100)
        {
            two /= 10;
            ++exponent;
        }
        return new(Digit(two / 10), Digit(two % 10), BandColor.None, MultiplierBand(exponent - 1), tolerance);
    }

    private static BandColor Digit(int digit) => BandColor.Black + digit;

    private static BandColor MultiplierBand(int power) => power switch
    {
        <= -3 => BandColor.Pink,
        -2 => BandColor.Silver,
        -1 => BandColor.Gold,
        >= 9 => BandColor.White,
        _ => BandColor.Black + power,
    };
}
