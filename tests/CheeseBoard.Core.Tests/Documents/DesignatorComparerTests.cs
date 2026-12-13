using CheeseBoard.Core.Documents;

namespace CheeseBoard.Core.Tests.Documents;

public sealed class DesignatorComparerTests
{
    [Fact]
    public void Sorts_numbers_naturally() =>
        Assert.Equal(["C1", "R1", "R2", "R10", "R10a", "U1"], ((string[])["R10", "U1", "R2", "R10a", "C1", "R1"]).Order(DesignatorComparer.Instance));

    [Fact]
    public void Leading_zeros_only_break_ties_ordinally() =>
        Assert.Equal(["R01", "R1", "R2"], ((string[])["R2", "R01", "R1"]).Order(DesignatorComparer.Instance));
}
