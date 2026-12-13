using CheeseBoard.Core.Values;
using static CheeseBoard.Core.Values.BandColor;

namespace CheeseBoard.Core.Tests.Values;

public sealed class ColorBandsTests
{
    [Fact]
    public void Four_k_seven_is_yellow_violet_red() => Assert.Equal([Yellow, Violet, Red, Gold], ColorBands.For(4700).Bands);

    [Fact]
    public void One_ohm_uses_a_gold_multiplier() => Assert.Equal([Brown, Black, Gold, Gold], ColorBands.For(1).Bands);

    [Fact]
    public void Ten_meg_is_brown_black_blue() => Assert.Equal([Brown, Black, Blue, Gold], ColorBands.For(10e6).Bands);

    [Fact]
    public void Three_significant_digits_use_five_bands() =>
        Assert.Equal([Yellow, White, White, Brown, Brown], ColorBands.For(4990).Bands);

    [Fact]
    public void Floating_point_noise_does_not_add_a_band() => Assert.Equal([Red, Red, Orange, Gold], ColorBands.For(22_000.000_001).Bands);
}
