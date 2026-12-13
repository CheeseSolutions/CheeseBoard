using CheeseBoard.Core.Documents;
using CheeseBoard.Core.Geometry;
using CheeseBoard.Core.Layouts;
using CheeseBoard.Core.Library;

namespace CheeseBoard.Core.Tests.Layouts;

public sealed class FootprintTests
{
    [Fact]
    public void Every_preset_is_found_again_by_its_id()
    {
        Assert.All(Footprints.Presets, preset =>
        {
            var found = Footprints.Find(preset.Id);
            Assert.NotNull(found);
            Assert.Equal(preset.Pads.Select(p => (p.Name, p.Offset)), found.Pads.Select(p => (p.Name, p.Offset)));
        });
        Assert.Equal(Footprints.Presets.Count, Footprints.Presets.Select(p => p.Id).Distinct().Count());
    }

    [Theory]
    [InlineData("axial-r-7", 2)]
    [InlineData("axial-dg-4-3.5x1.8", 2)]
    [InlineData("radial-cp-2-d10", 2)]
    [InlineData("dip-14-w3", 14)]
    [InlineData("wires-3:1,C,3", 3)]
    [InlineData("transformer-ei-10x8", 4)]
    [InlineData("tube-octal", 8)]
    public void Parametric_ids_generate_their_footprint(string id, int pads)
    {
        var footprint = Footprints.Find(id);
        Assert.NotNull(footprint);
        Assert.Equal(id, footprint.Id);
        Assert.Equal(pads, footprint.Pads.Length);
    }

    [Fact]
    public void Unknown_ids_find_nothing() => Assert.Null(Footprints.Find("dip-7-w3") ?? Footprints.Find("nonsense"));

    [Fact]
    public void Every_built_in_part_has_a_default_footprint_with_a_pad_for_every_pin()
    {
        foreach (var part in BuiltInParts.All)
        {
            var component = new SchematicComponent(ComponentId.New(), part.Id, part.ReferencePrefix + "1", part.DefaultValue, Transform.Identity);
            var footprint = Footprints.Find(Footprints.DefaultFor(part, component));
            Assert.True(footprint is not null, $"{part.Name}: no footprint {Footprints.DefaultFor(part, component)}");
            foreach (var pin in part.Symbol.Pins)
            {
                Assert.True(footprint.PadsFor(pin.Number, pin.Name).Count > 0, $"{part.Name} ({footprint.Id}) has no pad for pin {pin.Number} {pin.Name}");
            }
        }
    }

    [Theory]
    [InlineData(FootprintGenerators.TubeBase.Noval, 9)]
    [InlineData(FootprintGenerators.TubeBase.Octal, 8)]
    public void Tube_sockets_round_to_separate_holes(FootprintGenerators.TubeBase kind, int pins)
    {
        var socket = FootprintGenerators.TubeSocket(kind);
        Assert.Equal(pins, socket.Pads.Select(p => p.Offset).Distinct().Count());
        Assert.DoesNotContain(GridPoint.Zero, socket.Pads.Select(p => p.Offset));
    }

    [Theory]
    [InlineData("100u", "radial-cp-1-d6.3")]
    [InlineData("1000u", "radial-cp-2-d10")]
    [InlineData("10u", "radial-cp-1-d5")]
    public void Electrolytics_grow_with_their_value(string value, string expected)
    {
        var part = BuiltInParts.ElectrolyticCapacitor();
        Assert.Equal(expected, Footprints.DefaultFor(part, new(ComponentId.New(), part.Id, "C1", value, Transform.Identity)));
    }
}
