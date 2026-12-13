namespace CheeseBoard.Core.Values;

/// <summary>The physical unit of a component value.</summary>
public enum Unit
{
    None,
    Ohm,
    Farad,
    Henry,
    Volt,
    Ampere,
    Watt,
    Hertz,
    Second,
}

/// <summary>Unit symbols.</summary>
public static class UnitExtensions
{
    /// <summary>The symbol of the unit (Ω, F, ...), empty for <see cref="Unit.None"/>.</summary>
    public static string Symbol(this Unit unit) => unit switch
    {
        Unit.Ohm => "Ω",
        Unit.Farad => "F",
        Unit.Henry => "H",
        Unit.Volt => "V",
        Unit.Ampere => "A",
        Unit.Watt => "W",
        Unit.Hertz => "Hz",
        Unit.Second => "s",
        _ => "",
    };
}
