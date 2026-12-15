using CheeseBoard.Core.Documents;
using CheeseBoard.Core.Editing;
using CheeseBoard.Core.Library;

namespace CheeseBoard.Core.Tests.Library;

public sealed class PinoutsTests
{
    [Theory]
    [InlineData(SpiceKind.Bjt, "BC547B", "CBE")]
    [InlineData(SpiceKind.Bjt, " bc337-40", "CBE")]
    [InlineData(SpiceKind.Bjt, "2N3904", "EBC")]
    [InlineData(SpiceKind.Bjt, "PN2222A", "EBC")]
    [InlineData(SpiceKind.Bjt, "TIP41C", "BCE")]
    [InlineData(SpiceKind.Bjt, "BD139-16", "ECB")]
    [InlineData(SpiceKind.Mosfet, "BS250", "DGS")]
    [InlineData(SpiceKind.Mosfet, "IRF540N", "GDS")]
    [InlineData(SpiceKind.Jfet, "BF245A", "GSD")]
    [InlineData(SpiceKind.Bjt, "BC5470", null)]
    [InlineData(SpiceKind.Bjt, "BC", null)]
    [InlineData(SpiceKind.Bjt, "BS170", null)]
    public void Part_numbers_have_their_lead_order(SpiceKind kind, string value, string? leads) => Assert.Equal(leads, Pinouts.Find(kind, value));

    [Fact]
    public void The_built_in_transistors_have_the_leads_of_their_default_part()
    {
        foreach (var part in BuiltInParts.All.Where(Pinouts.HasPinout)) Assert.Equal(Pinouts.Find(part.Spice!.Kind, part.DefaultValue), Pinouts.PinoutOf(part));
    }

    [Fact]
    public void Every_order_is_a_part_with_the_same_drawing()
    {
        foreach (var part in BuiltInParts.All.Where(Pinouts.HasPinout))
        {
            foreach (var order in Pinouts.Choices(part))
            {
                var other = Pinouts.With(part, order);
                Assert.Equal(order, Pinouts.PinoutOf(other));
                Assert.Equal(other.Id, BuiltInParts.Find(other.Id)?.Id);
                Assert.Equal(part.Symbol.Pins.Select(p => (p.Name, p.Position)), other.Symbol.Pins.Select(p => (p.Name, p.Position)));
            }
        }
    }

    [Fact]
    public void Typing_a_known_part_number_sets_the_leads()
    {
        var npn = BuiltInParts.Bjt(pnp: false);
        var id = ComponentId.New();
        var project = SchematicEdits.AddComponent(npn, default, id).Apply(Project.Empty);
        string Leads() => Pinouts.PinoutOf(project.PartOf(project.Schematic.Find(id)!))!;
        project = SchematicEdits.SetValue(id, "BC549C").Apply(project);
        Assert.Equal("CBE", Leads());
        project = SchematicEdits.SetPinout(id, "BEC").Apply(project);
        Assert.Equal("BEC", Leads());
        project = SchematicEdits.SetValue(id, "unknown").Apply(project);
        Assert.Equal("BEC", Leads());
    }
}
