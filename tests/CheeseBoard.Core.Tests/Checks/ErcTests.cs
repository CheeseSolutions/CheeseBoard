using CheeseBoard.Core.Checks;
using CheeseBoard.Core.Documents;
using CheeseBoard.Core.Geometry;
using CheeseBoard.Core.Library;
using CheeseBoard.Core.Tests.Samples;
using static CheeseBoard.Core.Tests.Samples.SampleProjects;
using Sketch = CheeseBoard.Core.Tests.Samples.SampleProjects.Sketch;

namespace CheeseBoard.Core.Tests.Checks;

public sealed class ErcTests
{
    public static TheoryData<string> SampleFiles => [.. SampleProjects.All().Select(s => s.File)];

    [Theory]
    [MemberData(nameof(SampleFiles))]
    public void The_samples_pass(string file)
    {
        var project = SampleProjects.All().Single(s => s.File == file).Project;
        Assert.Empty(Erc.Check(project));
    }

    /// <summary>A 9 V battery across R1 and R2 in series, to break in each test.</summary>
    private static (Sketch S, ComponentId V1, ComponentId R1, ComponentId R2) Divider()
    {
        var s = new Sketch("test");
        var v1 = s.Vertical(BuiltInParts.Battery(), "V1", 0, 4, "9V", "+");
        var r1 = s.Vertical(BuiltInParts.Resistor(), "R1", 6, 0, "10k", "1");
        var r2 = s.Vertical(BuiltInParts.Resistor(), "R2", 6, 8, "10k", "1");
        L(s, s.Pin(v1, "+"), s.Pin(r1, "1"));
        s.Wire(s.Pin(r1, "2"), s.Pin(r2, "1"));
        L(s, s.Pin(v1, "-"), s.Pin(r2, "2"));
        s.Ground(s.Pin(r2, "2"));
        return (s, v1, r1, r2);
    }

    /// <summary>A wire from a, along its column to b's row, then across to b.</summary>
    private static void L(Sketch s, Point a, Point b)
    {
        var corner = new Point(a.X, b.Y);
        if (corner == a || corner == b) s.Wire(a, b);
        else s.Wire(a, corner, b);
    }

    /// <summary>A grounded 1k resistor off to the side, its top pin left for the test.</summary>
    private static ComponentId Spare(Sketch s)
    {
        var r3 = s.Vertical(BuiltInParts.Resistor(), "R3", 20, 0, "1k", "1");
        s.Ground(s.Pin(r3, "2"));
        return r3;
    }

    private static IEnumerable<string> Codes(Sketch s) => Erc.Check(s.Done()).Select(d => d.Code);

    [Fact]
    public void A_whole_divider_passes() => Assert.Empty(Codes(Divider().S));

    [Fact]
    public void An_unconnected_pin_is_a_warning_with_its_place()
    {
        var (s, _, _, _) = Divider();
        var r3 = Spare(s);
        var d = Assert.Single(Erc.Check(s.Done()));
        Assert.Equal(("ERC001", Severity.Warning, "R3 pin 1 is not connected"), (d.Code, d.Severity, d.Message));
        Assert.Equal(s.Pin(r3, "1"), d.At);
        Assert.Equal([r3], d.Components);
    }

    [Fact]
    public void A_net_on_one_pin_and_a_wire_into_the_air()
    {
        var (s, _, _, _) = Divider();
        var r3 = Spare(s);
        s.Wire(s.Pin(r3, "1"), s.Pin(r3, "1") with { X = s.Pin(r3, "1").X + 4 * Units.SchematicGrid });
        Assert.Equal(["ERC002", "ERC003"], Codes(s).Order());
    }

    [Fact]
    public void A_labelled_tap_on_one_pin_is_only_information()
    {
        var (s, _, _, r2) = Divider();
        var r3 = Spare(s);
        s.Label("OUT", s.Pin(r3, "1"));
        var d = Assert.Single(Erc.Check(s.Done()));
        Assert.Equal((Severity.Info, "OUT reaches only R3 pin 1"), (d.Severity, d.Message));
    }

    [Fact]
    public void Supplies_joined_to_each_other_or_to_ground_are_errors()
    {
        var (s, v1, r1, _) = Divider();
        s.Rail("+9V", s.Pin(v1, "+"));
        s.Rail("+12V", s.Pin(r1, "1"));
        var errors = Erc.Check(s.Done());
        Assert.Contains(errors, d => d is { Code: "ERC005", Severity: Severity.Error, Message: "The supplies +12V and +9V are joined" });

        var (t, v, _, _) = Divider();
        t.Rail("+9V", t.Pin(v, "-"));
        Assert.Contains(Erc.Check(t.Done()), d => d is { Code: "ERC005", Message: "+9V is shorted to ground" });
    }

    [Fact]
    public void A_source_that_disagrees_with_its_supply_or_is_shorted()
    {
        var (s, v1, _, _) = Divider();
        s.Rail("+12V", s.Pin(v1, "+"));
        Assert.Contains(Erc.Check(s.Done()), d => d is { Code: "ERC007", Message: "V1 is 9V but drives +12V" });

        var t = new Sketch("short");
        var v = t.Vertical(BuiltInParts.Battery(), "V1", 0, 4, "9V", "+");
        var side = t.Pin(v, "+").X - 4 * Units.SchematicGrid;
        t.Wire(t.Pin(v, "+"), t.Pin(v, "+") with { X = side }, t.Pin(v, "-") with { X = side }, t.Pin(v, "-"));
        t.Ground(t.Pin(v, "-"));
        Assert.Contains(Erc.Check(t.Done()), d => d is { Code: "ERC006", Severity: Severity.Error });
    }

    [Fact]
    public void Values_designators_and_ground()
    {
        var (s, _, r1, r2) = Divider();
        var project = s.Done();
        var broken = project with
        {
            Schematic = project.Schematic with
            {
                Components = [.. project.Schematic.Components.Select(c =>
                    c.Id == r1 ? c with { Value = "lots" } : c.Id == r2 ? c with { Designator = "R1" } : c)],
            },
        };
        var diagnostics = Erc.Check(broken);
        Assert.Equal("ERC010", diagnostics[0].Code);
        Assert.Contains(diagnostics, d => d is { Code: "ERC009", Message: "R1's value \"lots\" is not in Ω (like 10k)" });

        var floating = project with { Schematic = project.Schematic with { Ports = [] } };
        Assert.Contains("ERC011", Erc.Check(floating).Select(d => d.Code));
        var numbered = project with
        {
            Schematic = project.Schematic with { Components = [.. project.Schematic.Components.Select(c => c.Id == r1 ? c with { Designator = "R?" } : c)] },
        };
        Assert.Contains("ERC013", Erc.Check(numbered).Select(d => d.Code));
    }

    [Fact]
    public void A_supply_without_a_voltage_needs_a_source()
    {
        var (s, _, r1, _) = Divider();
        var r3 = Spare(s);
        s.Rail("VCC", s.Pin(r3, "1"));
        var d = Assert.Single(Erc.Check(s.Done()), x => x.Code == "ERC012");
        Assert.StartsWith("The supply VCC is not a voltage", d.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void An_op_amp_without_power_and_two_outputs_on_one_net()
    {
        var (s, _, _, r2) = Divider();
        var u1 = s.Place(BuiltInParts.OpAmp(), "U1", 20, 4, "TL072");
        var u2 = s.Place(BuiltInParts.OpAmp(), "U2", 20, 16, "TL072");
        var codes = Erc.Check(s.Done()).Where(d => d.Code == "ERC001").ToList();
        Assert.Contains(codes, d => d is { Severity: Severity.Error, Message: "U1 pin V+ is a power pin and is not connected" });
        var side = s.Pin(u1, "OUT").X + 4 * Units.SchematicGrid;
        s.Wire(s.Pin(u1, "OUT"), s.Pin(u1, "OUT") with { X = side }, s.Pin(u2, "OUT") with { X = side }, s.Pin(u2, "OUT"));
        Assert.Contains("ERC004", Codes(s));
    }

    [Fact]
    public void A_supply_or_label_that_touches_nothing()
    {
        var (s, _, _, _) = Divider();
        s.Rail("+9V", At(30, 30));
        s.Label("OUT", At(30, 40));
        var lone = Erc.Check(s.Done()).Where(d => d.Code == "ERC014").Select(d => d.Message).Order();
        Assert.Equal(["The label OUT connects to nothing", "The supply +9V connects to nothing"], lone);
    }

    [Fact]
    public void A_part_with_all_its_pins_on_one_net_is_shorted()
    {
        var (s, _, r1, _) = Divider();
        L(s, s.Pin(r1, "1"), s.Pin(r1, "2"));
        var d = Assert.Single(Erc.Check(s.Done()), d => d.Code == "ERC015");
        Assert.Contains("R1", d.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Leads_in_another_order_than_the_part_number_has_are_reported()
    {
        var q = new SchematicComponent(ComponentId.New(), BuiltInParts.Bjt(pnp: false).Id, "Q1", "BC547B", default);
        var project = Project.Empty.WithPart(BuiltInParts.Bjt(pnp: false));
        project = project with { Schematic = project.Schematic with { Components = [q] } };
        Assert.Contains(Erc.Check(project), d => d.Code == "ERC016" && d.Message.Contains("CBE", StringComparison.Ordinal));
        Assert.DoesNotContain(Erc.Check(Core.Editing.SchematicEdits.SetValue(q.Id, "BC547B").Apply(project)), d => d.Code == "ERC016");
    }
}
