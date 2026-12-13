using CheeseBoard.Core.Documents;
using CheeseBoard.Core.Editing;
using CheeseBoard.Core.Geometry;
using CheeseBoard.Core.Library;
using CheeseBoard.Core.Persistence;
using CheeseBoard.Core.Values;

namespace CheeseBoard.Core.Tests.Library;

public sealed class BuiltInPartsTests
{
    public static TheoryData<string> Ids => [.. BuiltInParts.All.Select(p => p.Id)];

    [Fact]
    public void Ids_are_unique_and_prefixed()
    {
        Assert.Equal(BuiltInParts.All.Length, BuiltInParts.All.Select(p => p.Id).Distinct().Count());
        Assert.All(BuiltInParts.All, p => Assert.StartsWith(BuiltInParts.Prefix, p.Id, StringComparison.Ordinal));
    }

    [Theory]
    [MemberData(nameof(Ids))]
    public void Pins_are_unique_on_the_grid_and_outside_the_body(string id)
    {
        var part = BuiltInParts.Find(id)!;
        var pins = part.Symbol.Pins;
        Assert.NotEmpty(pins);
        Assert.Equal(pins.Length, pins.Select(p => p.Number).Distinct().Count());
        Assert.Equal(pins.Length, pins.Select(p => p.Position).Distinct().Count());
        foreach (var pin in pins)
        {
            Assert.Equal(pin.Position, pin.Position.Snap(Units.SchematicGrid));
            Assert.NotEqual(pin.Position, pin.Inner);
            // The connection point sticks out of the body, so wires never have to end inside a symbol.
            Assert.False(part.Symbol.Body.Inflate(-1).Contains(pin.Position), $"{id} pin {pin.Number} is inside the body");
        }
    }

    [Theory]
    [MemberData(nameof(Ids))]
    public void The_default_value_parses_in_the_parts_unit(string id)
    {
        var part = BuiltInParts.Find(id)!;
        if (part.ValueUnit != Unit.None) Assert.True(ValueText.TryParse(part.DefaultValue, part.ValueUnit, out _), part.DefaultValue);
    }

    [Theory]
    [InlineData("EBC", "1", "2", "3")]
    [InlineData("CBE", "3", "2", "1")]
    [InlineData("nonsense", "1", "2", "3")]
    public void Transistor_pinouts_number_the_pins(string pinout, string e, string b, string c)
    {
        var symbol = BuiltInParts.Bjt(pnp: false, pinout).Symbol;
        Assert.Equal(e, symbol.Pins.Single(p => p.Name == "E").Number);
        Assert.Equal(b, symbol.Pins.Single(p => p.Name == "B").Number);
        Assert.Equal(c, symbol.Pins.Single(p => p.Name == "C").Number);
    }

    [Fact]
    public void Every_part_survives_the_file_format()
    {
        var h = new History(Project.Empty);
        var x = 0L;
        foreach (var part in BuiltInParts.All)
        {
            h.Do(SchematicEdits.AddComponent(part, new Transform(new Point(x, 0)), ComponentId.New()));
            x += 10 * Units.SchematicGrid;
        }
        using var stream = new MemoryStream();
        ProjectFile.Save(h.Current, stream, "0");
        stream.Position = 0;
        var loaded = ProjectFile.Load(stream);
        Assert.Equal(BuiltInParts.All.Length, loaded.Library.Length);
        foreach (var (a, b) in BuiltInParts.All.Zip(loaded.Library))
        {
            Assert.Equal(a.Symbol.Pins, b.Symbol.Pins);
            Assert.Equal(a.Symbol.Shapes.Length, b.Symbol.Shapes.Length);
        }
    }

    [Fact]
    public void An_ic_box_fits_its_pins()
    {
        var part = BuiltInParts.DualOpAmp();
        Assert.Equal(8, part.Symbol.Pins.Length);
        Assert.All(part.Symbol.Pins, p => Assert.True(p.NameVisible));
    }

    [Fact]
    public void Every_part_but_the_jack_says_how_it_is_simulated_and_names_real_pins()
    {
        foreach (var part in BuiltInParts.All)
        {
            if (part.Id == BuiltInParts.Jack().Id)
            {
                Assert.Null(part.Spice);
                continue;
            }
            Assert.NotNull(part.Spice);
            var names = part.Symbol.Pins.Select(p => p.Name).ToHashSet();
            Assert.All(part.Spice.Pins.Concat(part.Spice.MoreUnits.SelectMany(u => u)), pin => Assert.Contains(pin, names));
        }
    }
}
