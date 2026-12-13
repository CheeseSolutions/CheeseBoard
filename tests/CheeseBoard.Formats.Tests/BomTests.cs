namespace CheeseBoard.Formats.Tests;

public sealed class BomTests
{
    [Fact]
    public void Groups_parts_by_value_with_quantities_and_designators()
    {
        var bom = new BomExporter().Export(Samples.Load("vibrato.cheeseboard")).Text.Split('\n', StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal("Quantity,Designators,Value,Part,Category", bom[0]);
        Assert.Contains("3,Q1 Q2 Q3,2N3904,NPN transistor,Semiconductors", bom);
        Assert.Contains("2,J1 J2,J201,N-channel JFET,Semiconductors", bom);
        Assert.Contains("5,R3 R10 R11 R14 R15,4k7,Resistor,Passives", bom);
    }

    [Theory]
    [InlineData("plain", "plain")]
    [InlineData("a,b", "\"a,b\"")]
    [InlineData("say \"hi\"", "\"say \"\"hi\"\"\"")]
    public void Quotes_fields_when_needed(string field, string csv) => Assert.Equal(csv, BomExporter.Csv(field));
}
