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
    [InlineData("axial-r-5-9x3.2", 2)]
    [InlineData("radial-film-2-w7.2x6", 2)]
    [InlineData("radial-cp-3-d16", 2)]
    [InlineData("to126", 3)]
    [InlineData("bridge-kbp", 4)]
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

    /// <summary>Tube pins count clockwise seen from the solder side, so the other way round from above, starting right of the gap or key at the bottom.</summary>
    [Theory]
    [InlineData(FootprintGenerators.TubeBase.Noval)]
    [InlineData(FootprintGenerators.TubeBase.Octal)]
    public void Tube_pins_run_counter_clockwise_from_above(FootprintGenerators.TubeBase kind)
    {
        var pads = FootprintGenerators.TubeSocket(kind).Pads;
        Assert.True(pads[0].Offset is { X: > 0, Y: > 0 });
        Assert.True(pads[^1].Offset is { X: < 0, Y: > 0 });
        for (var i = 1; i < pads.Length; ++i)
        {
            // Rows grow downwards, so counter-clockwise is a negative cross product.
            var (a, b) = (pads[i - 1].Offset, pads[i].Offset);
            Assert.True((a.X * b.Y) - (a.Y * b.X) < 0, $"pin {i} to {i + 1}");
        }
    }

    /// <summary>Body sizes from data sheets, in millimetres: what is reserved has to hold the real part.</summary>
    [Theory]
    [InlineData("dip-8-w3", 7.6, 9.8)]
    [InlineData("dip-14-w3", 7.6, 19.3)]
    [InlineData("dip-16-w3", 7.6, 19.3)]
    [InlineData("crystal-hc49", 11, 4.6)]
    [InlineData("trimpot-inline", 9.5, 4.8)]
    [InlineData("to92", 4.8, 3.7)]
    [InlineData("to220", 10.1, 4)]
    [InlineData("to126", 7.8, 2.7)]
    [InlineData("led-5", 5.8, 5.8)]
    [InlineData("terminal-2-p2", 10.1, 7.6)]
    [InlineData("tube-noval", 22, 22)]
    [InlineData("tube-octal", 33, 33)]
    [InlineData("bridge-kbp", 15, 3.5)]
    public void A_footprint_holds_the_real_part(string id, double width, double depth)
    {
        var body = Footprints.Find(id)!.Body;
        Assert.InRange(body.Width * 2.54, width - 0.05, width * 1.45);
        Assert.InRange(body.Height * 2.54, depth - 0.05, depth * 1.4);
    }

    [Theory]
    [InlineData("BC547B", "to92")]
    [InlineData("BD139", "to126")]
    [InlineData("BD249C", "to220")]
    [InlineData("TIP120", "to220")]
    public void A_transistors_package_follows_its_number(string value, string expected)
    {
        var part = BuiltInParts.Bjt(pnp: false);
        Assert.Equal(expected, Footprints.DefaultFor(part, new(ComponentId.New(), part.Id, "Q1", value, Transform.Identity)));
    }
}
