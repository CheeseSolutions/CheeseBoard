using CheeseBoard.Core.Documents;
using CheeseBoard.Core.Editing;
using CheeseBoard.Core.Geometry;
using CheeseBoard.Core.Layouts;
using CheeseBoard.Core.Library;
using CheeseBoard.Core.Values;

namespace CheeseBoard.Core.Tests.Library;

public sealed class InputDeviceTests
{
    private static InputDevice Device(Part part, string value = "", string? position = null)
    {
        var history = new History(Project.Empty);
        var id = ComponentId.New();
        history.Do(SchematicEdits.AddComponent(part, new Transform(Point.Zero, Rotation.R0), id));
        history.Do(SchematicEdits.SetValue(id, value));
        if (position is not null) history.Do(SchematicEdits.SetProperty(id, "position", position));
        return InputDevice.Of(history.Current, history.Current.Schematic.Find(id)!)!;
    }

    // The resistance between two pins that a device connects directly.
    private static double Between(InputDevice device, double position, string a, string b) => device.At(position).Single(r => r.PinA == a && r.PinB == b).Ohms;

    [Theory]
    [InlineData("100k", 100e3, PotTaper.Linear)]
    [InlineData("A100k", 100e3, PotTaper.Log)]
    [InlineData("100kA", 100e3, PotTaper.Log)]
    [InlineData("b 4k7", 4700, PotTaper.Linear)]
    [InlineData("C1M", 1e6, PotTaper.ReverseLog)]
    [InlineData("C250K", 250e3, PotTaper.ReverseLog)]
    [InlineData("A500kΩ", 500e3, PotTaper.Log)]
    public void A_pots_value_carries_its_taper(string text, double ohms, PotTaper taper)
    {
        Assert.True(PotValue.TryParse(text, out var value));
        Assert.Equal(ohms, value.Ohms, 6);
        Assert.Equal(taper, value.Taper);
    }

    [Theory]
    [InlineData("")]
    [InlineData("A")]
    [InlineData("D100k")]
    [InlineData("AB100k")]
    [InlineData("loud")]
    public void What_is_no_pot_value_is_refused(string text) => Assert.False(PotValue.TryParse(text, out _));

    [Theory]
    [InlineData("100k", PotTaper.Log, "A100k")]
    [InlineData("A100k", PotTaper.Linear, "B100k")]
    [InlineData("100kA", PotTaper.ReverseLog, "C100k")]
    [InlineData("loud", PotTaper.Log, "loud")]
    public void Another_taper_changes_only_the_letter(string text, PotTaper taper, string expected) => Assert.Equal(expected, PotValue.WithTaper(text, taper));

    [Theory]
    [InlineData(PotTaper.Linear, 0.5)]
    [InlineData(PotTaper.Log, 0.15)]
    [InlineData(PotTaper.ReverseLog, 0.85)]
    public void A_taper_bends_the_track_between_fixed_ends(PotTaper taper, double middle)
    {
        var pot = new PotValue(1, taper);
        Assert.Equal(0, pot.Fraction(0), 12);
        Assert.Equal(middle, pot.Fraction(0.5), 12);
        Assert.Equal(1, pot.Fraction(1), 12);
        var track = Enumerable.Range(0, 101).Select(i => pot.Fraction(i / 100.0)).ToList();
        Assert.All(track.Zip(track.Skip(1)), p => Assert.True(p.Second > p.First));
    }

    [Fact]
    public void A_pots_halves_add_up_to_its_track_and_a_duals_turn_together()
    {
        var pot = Device(BuiltInParts.DualPotentiometer(), "A100k", "0.5");
        Assert.Equal(InputKind.Knob, pot.Kind);
        Assert.Equal(0.5, pot.Start);
        Assert.Equal(15e3, Between(pot, 0.5, "1", "W"), 3);
        Assert.Equal(85e3, Between(pot, 0.5, "W", "3"), 3);
        Assert.Equal(15e3, Between(pot, 0.5, "4", "W2"), 3);
        Assert.Equal(85e3, Between(pot, 0.5, "W2", "6"), 3);
        // Neither end is a short.
        Assert.Equal(10, Between(pot, 0, "1", "W"), 6);
        Assert.Equal("50 % · 15 kΩ", pot.Readout(0.5));
        Assert.Equal("0.125", pot.PositionText(0.125));
        Assert.Equal(4, pot.At(0.5).Select(r => r.Suffix).Distinct().Count());
    }

    [Fact]
    public void A_toggle_is_on_unless_the_file_says_off()
    {
        Assert.Equal(1, Device(BuiltInParts.Switch()).Start);
        var off = Device(BuiltInParts.Switch(), position: "off");
        Assert.Equal(0, off.Start);
        Assert.True(off.IsOnOff);
        Assert.Equal(("off", "on"), (off.PositionText(0), off.PositionText(1)));
        Assert.Equal(InputDevice.Open, Between(off, 0, "1", "2"));
        Assert.Equal(InputDevice.Closed, Between(off, 1, "1", "2"));
    }

    [Fact]
    public void Every_pole_of_a_foot_switch_moves_together()
    {
        var foot = Device(BuiltInParts.FootSwitch());
        Assert.Equal((2, 0.0), (foot.Positions, foot.Start));
        foreach (var (common, first, second) in new[] { ("C", "1", "3"), ("C2", "4", "6"), ("C3", "7", "9") })
        {
            Assert.Equal((InputDevice.Closed, InputDevice.Open), (Between(foot, 0, common, first), Between(foot, 0, common, second)));
            Assert.Equal((InputDevice.Open, InputDevice.Closed), (Between(foot, 1, common, first), Between(foot, 1, common, second)));
        }
        Assert.Equal(("1", "3"), (foot.PositionText(0), foot.PositionText(1)));
        Assert.Equal(1, Device(BuiltInParts.FootSwitch(), position: "3").Start);
    }

    [Fact]
    public void A_rotary_switch_steps_through_its_positions_and_a_click_goes_round()
    {
        var rotary = Device(BuiltInParts.RotarySwitch(3, 4), position: "2");
        Assert.Equal(4, rotary.Positions);
        Assert.Equal(1, rotary.Index(rotary.Start));
        Assert.Equal(InputDevice.Closed, Between(rotary, rotary.Start, "A", "2"));
        Assert.Equal(InputDevice.Closed, Between(rotary, rotary.Start, "B", "6"));
        Assert.Equal(InputDevice.Closed, Between(rotary, rotary.Start, "C", "10"));
        Assert.Equal(3, rotary.At(rotary.Start).Count(r => r.Ohms == InputDevice.Closed));
        var at = rotary.Start;
        var visited = new List<string>();
        for (var i = 0; i < 4; ++i) visited.Add(rotary.PositionText(at = rotary.Next(at)));
        Assert.Equal(["3", "4", "1", "2"], visited);
        Assert.Equal("1", rotary.PositionText(rotary.Step(0, -0.05)));
        Assert.Equal("2", rotary.PositionText(rotary.Step(0, 0.05)));
        Assert.Contains("not one of 1 to 4", Device(BuiltInParts.RotarySwitch(3, 4), position: "9").Problem, StringComparison.Ordinal);
    }

    [Fact]
    public void A_button_is_released_whatever_the_file_says()
    {
        var open = Device(BuiltInParts.PushButton(normallyClosed: false), position: "on");
        Assert.Equal((InputKind.Button, 0.0), (open.Kind, open.Start));
        Assert.Equal((InputDevice.Open, InputDevice.Closed), (Between(open, 0, "1", "2"), Between(open, 1, "1", "2")));
        var closed = Device(BuiltInParts.PushButton(normallyClosed: true));
        Assert.Equal((InputDevice.Closed, InputDevice.Open), (Between(closed, 0, "1", "2"), Between(closed, 1, "1", "2")));
    }

    [Fact]
    public void An_LDR_has_its_value_at_10_lux_and_falls_with_light()
    {
        var ldr = Device(BuiltInParts.LightResistor(), "10k");
        Assert.Equal("10 lx", ldr.Readout(ldr.Start));
        Assert.Equal(10e3, Between(ldr, ldr.Start, "1", "2"), 3);
        // Ten times the light, 10^-0.7 of the resistance; a gamma in the value changes the slope.
        Assert.Equal(10e3 * Math.Pow(10, -0.7), Between(ldr, ldr.Start + 0.2, "1", "2"), 3);
        Assert.Equal(10e3 * Math.Pow(10, -0.5), Between(Device(BuiltInParts.LightResistor(), "10k 0.5"), 0.6, "1", "2"), 3);
        Assert.Equal(("0.1 lx", "10000 lx"), (ldr.Readout(0), ldr.Readout(1)));
    }

    [Fact]
    public void A_thermistor_has_its_value_at_25_degrees_and_falls_with_heat()
    {
        var ntc = Device(BuiltInParts.Thermistor(), "10k");
        Assert.Equal("25 °C", ntc.Readout(ntc.Start));
        Assert.Equal(10e3, Between(ntc, ntc.Start, "1", "2"), 3);
        // A B3950 10k reads about 33.6k at 0 °C and 700 Ω at 100 °C.
        Assert.InRange(Between(ntc, 20 / 120.0, "1", "2"), 32e3, 35e3);
        Assert.InRange(Between(ntc, 1, "1", "2"), 650, 750);
    }

    public static TheoryData<string> Inputs =>
        [.. BuiltInParts.All.Where(p => p.Spice?.Kind is SpiceKind.Potentiometer or SpiceKind.Switch or SpiceKind.LightResistor or SpiceKind.Thermistor).Select(p => p.Id)];

    [Theory]
    [MemberData(nameof(Inputs))]
    public void Every_input_device_has_a_footprint_with_a_hole_for_each_pin(string id)
    {
        var part = BuiltInParts.Find(id)!;
        var footprint = Footprints.Find(Footprints.DefaultFor(part, new SchematicComponent(ComponentId.New(), id, "X1", part.DefaultValue, new Transform(Point.Zero, Rotation.R0))));
        Assert.NotNull(footprint);
        var holes = part.Symbol.Pins.SelectMany(p =>
        {
            var pads = footprint.PadsFor(p.Number, p.Name);
            Assert.NotEmpty(pads);
            return pads.Select(x => x.Offset);
        }).ToList();
        Assert.Equal(holes.Count, holes.Distinct().Count());
    }

    [Theory]
    [MemberData(nameof(Inputs))]
    public void A_symbol_that_shows_its_position_looks_different_at_each_end(string id)
    {
        var part = BuiltInParts.Find(id)!;
        var device = Device(part, part.DefaultValue);
        var (low, high) = (BuiltInParts.ShapesAt(id, device, 0), BuiltInParts.ShapesAt(id, device, 1));
        if (part.Spice!.Kind is SpiceKind.LightResistor or SpiceKind.Thermistor)
        {
            Assert.Null(low);
            return;
        }
        static string Draw(IEnumerable<Shape> shapes) => string.Join(' ', shapes.Select(s => s is PolylineShape p ? string.Join(',', p.Points) : s.ToString()));
        Assert.NotEqual(Draw(low!.Value), Draw(high!.Value));
    }
}
