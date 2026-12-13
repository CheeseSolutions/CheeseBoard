using CheeseBoard.Core.Values;

namespace CheeseBoard.Core.Tests.Values;

public sealed class ValueTextTests
{
    [Theory]
    [InlineData("4k7", Unit.Ohm, 4700)]
    [InlineData("4.7k", Unit.Ohm, 4700)]
    [InlineData("10 kΩ", Unit.Ohm, 10_000)]
    [InlineData("1R5", Unit.Ohm, 1.5)]
    [InlineData("100R", Unit.Ohm, 100)]
    [InlineData("470", Unit.Ohm, 470)]
    [InlineData("1M", Unit.Ohm, 1e6)]
    [InlineData("1meg", Unit.Ohm, 1e6)]
    [InlineData("2M2", Unit.Ohm, 2.2e6)]
    [InlineData("100 ohm", Unit.Ohm, 100)]
    [InlineData("100n", Unit.Farad, 100e-9)]
    [InlineData("100nF", Unit.Farad, 100e-9)]
    [InlineData("2u2", Unit.Farad, 2.2e-6)]
    [InlineData("4.7µF/25V", Unit.Farad, 4.7e-6)]
    [InlineData("100n 63V", Unit.Farad, 100e-9)]
    [InlineData("1F", Unit.Farad, 1)]
    [InlineData("22pF", Unit.Farad, 22e-12)]
    [InlineData("0,1uF", Unit.Farad, 0.1e-6)]
    [InlineData("10mH", Unit.Henry, 10e-3)]
    [InlineData("9V", Unit.Volt, 9)]
    [InlineData("-12V", Unit.Volt, -12)]
    [InlineData("1kHz", Unit.Hertz, 1000)]
    [InlineData("1MHz", Unit.Hertz, 1e6)]
    [InlineData("1ms", Unit.Second, 1e-3)]
    [InlineData("1e-6", Unit.None, 1e-6)]
    [InlineData("2.2E3", Unit.None, 2200)]
    public void Parses(string text, Unit unit, double expected)
    {
        Assert.True(ValueText.TryParse(text, unit, out var value), text);
        Assert.Equal(expected, value, Math.Abs(expected) * 1e-12);
    }

    [Theory]
    [InlineData("", Unit.Ohm)]
    [InlineData("k", Unit.Ohm)]
    [InlineData("10x", Unit.Ohm)]
    [InlineData("10V", Unit.Ohm)]
    [InlineData("1.2.3", Unit.None)]
    [InlineData("TL072", Unit.None)]
    public void Rejects(string text, Unit unit) => Assert.False(ValueText.TryParse(text, unit, out _));

    [Theory]
    [InlineData(4700, Unit.Ohm, "4.7 kΩ")]
    [InlineData(100e-9, Unit.Farad, "100 nF")]
    [InlineData(1e6, Unit.Ohm, "1 MΩ")]
    [InlineData(0.47e-6, Unit.Farad, "470 nF")]
    [InlineData(999.9999e3, Unit.Ohm, "1 MΩ")]
    [InlineData(9, Unit.Volt, "9 V")]
    [InlineData(0.5, Unit.None, "500 m")]
    public void Formats_for_people(double value, Unit unit, string expected) => Assert.Equal(expected, ValueText.Format(value, unit));

    [Theory]
    [InlineData(4700, "4.7k")]
    [InlineData(1e6, "1meg")]
    [InlineData(2.2e-6, "2.2u")]
    [InlineData(1e-3, "1m")]
    [InlineData(0, "0")]
    public void Formats_for_spice(double value, string expected) => Assert.Equal(expected, ValueText.FormatSpice(value));

    [Theory]
    [InlineData(4700)]
    [InlineData(2.2e-6)]
    [InlineData(1.5e6)]
    [InlineData(33e-12)]
    public void Spice_text_reads_back(double value) =>
        Assert.Equal(value, ValueText.Parse(ValueText.FormatSpice(value), Unit.None)!.Value, value * 1e-12);
}
