using CheeseBoard.Core.Values;

namespace CheeseBoard.Core.Tests.Values;

public sealed class ESeriesTests
{
    [Theory]
    [InlineData(ESeries.E6, 6)]
    [InlineData(ESeries.E12, 12)]
    [InlineData(ESeries.E24, 24)]
    [InlineData(ESeries.E48, 48)]
    [InlineData(ESeries.E96, 96)]
    public void A_decade_has_n_values(ESeries series, int count) => Assert.Equal(count, ESeriesValues.Decade(series).Count);

    [Fact]
    public void E12_is_the_familiar_list() =>
        Assert.Equal([1.0, 1.2, 1.5, 1.8, 2.2, 2.7, 3.3, 3.9, 4.7, 5.6, 6.8, 8.2], ESeriesValues.Decade(ESeries.E12));

    [Theory]
    [InlineData(4600, ESeries.E12, 4700)]
    [InlineData(5000, ESeries.E24, 5100)]
    [InlineData(9.8, ESeries.E12, 10)]
    [InlineData(0.000_000_098, ESeries.E6, 0.000_000_1)]
    [InlineData(4990, ESeries.E96, 4990)]
    public void Nearest(double value, ESeries series, double expected) =>
        Assert.Equal(expected, ESeriesValues.Nearest(value, series), expected * 1e-9);
}
