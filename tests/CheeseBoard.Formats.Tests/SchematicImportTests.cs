using CheeseBoard.Core.Connectivity;
using CheeseBoard.Core.Documents;
using CheeseBoard.Core.Geometry;
using CheeseBoard.Core.Library;

namespace CheeseBoard.Formats.Tests;

public sealed class SchematicImportTests
{
    internal static string Library(string name) => Path.Combine(Samples.Folder(), "..", "tests", "CheeseBoard.Formats.Tests", "Libraries", name);

    private static SchematicImport Stage { get; } = SchematicImports.Read(Library("stage.asc"));

    private static string Net(Project p, string designator, string pin)
    {
        var c = p.Schematic.FindByDesignator(designator)!;
        var number = p.PartOf(c).Symbol.Pins.Single(x => x.Name == pin || x.Number == pin).Number;
        return SchematicNetlist.Compute(p).NetOf(new(c.Id, number))?.Name ?? "-";
    }

    [Fact]
    public void An_LTspice_drawing_keeps_its_places_and_every_pin_meets_its_wire()
    {
        var p = Stage.Project;
        Assert.Equal("stage", p.Name);
        Assert.Empty(SchematicNetlist.Compute(p).Unconnected);
        Assert.Equal(21, p.Schematic.Wires.Length);
        Assert.Equal("OUT", Net(p, "D1", "K"));
        Assert.Equal(Net(p, "Q1", "C"), Net(p, "D1", "A"));
        Assert.Equal("OUT", Net(p, "U1", "+"));
        Assert.Equal("BUF", Net(p, "U1", "OUT"));
        Assert.Equal("GND", Net(p, "Re", "2"));
        // 16 of its units are a step of our grid.
        Assert.Equal(new Point(12, 1) * Units.SchematicGrid, p.Schematic.FindByDesignator("Q1")!.Placement.Offset);
    }

    [Fact]
    public void LTspice_values_are_read_as_LTspice_does()
    {
        var p = Stage.Project;
        string Value(string d) => p.Schematic.FindByDesignator(d)!.Value;
        Assert.Equal("4.7k", Value("Rc"));
        Assert.Equal("47k", Value("R3"));
        Assert.Equal("47k", Value("R1"));
        Assert.Equal("10µ", Value("C1"));
        Assert.Equal("sine 10mV 1kHz", Value("V1"));
        // "+V" is no designator of ours.
        Assert.Equal("9", Value("PV"));
        Assert.Contains("gadget", Assert.Single(Stage.Warnings), StringComparison.Ordinal);
    }

    [Fact]
    public void An_imported_LTspice_stage_has_its_operating_point()
    {
        var result = new SpiceNetlistExporter().Export(Stage.Project);
        Assert.Contains(".model MYN NPN", result.Text, StringComparison.Ordinal);
        var v = SpiceRunner.OperatingPoint(result.Text.Replace("Vceo=40 mfg=Test", "", StringComparison.Ordinal), "VCC", "OUT", "BUF");
        Assert.Equal(9, v["VCC"], 3);
        // The base at 1.5 V and 0.85 mA through 4.7 kΩ: the collector near 5 V, a diode drop more to OUT.
        Assert.InRange(v["OUT"], 3.8, 5);
        Assert.Equal(v["OUT"], v["BUF"], 2);
    }

    // Where LTspice puts the pins of a diode (16,0 and 16,64) at 160,160 in each orientation.
    [Theory]
    [InlineData("R0", 176, 160, 176, 224)]
    [InlineData("R90", 160, 176, 96, 176)]
    [InlineData("R180", 144, 160, 144, 96)]
    [InlineData("R270", 160, 144, 224, 144)]
    [InlineData("M0", 144, 160, 144, 224)]
    [InlineData("M90", 160, 176, 224, 176)]
    [InlineData("M180", 176, 160, 176, 96)]
    [InlineData("M270", 160, 144, 96, 144)]
    public void Every_orientation_lands_where_LTspice_has_it(string orientation, int ax, int ay, int kx, int ky)
    {
        var p = LtspiceSchematic.Read($"Version 4\nSHEET 1 1 1\nSYMBOL diode 160 160 {orientation}\nSYMATTR InstName D1\n", "x", new LtspiceFiles(null)).Project;
        var c = p.Schematic.Components.Single();
        var pins = p.PartOf(c).Symbol.Pins.ToDictionary(x => x.Name, x => c.Placement.Apply(x.Position));
        Assert.Equal(new Point(ax, ay) * (Units.SchematicGrid / 16), pins["A"]);
        Assert.Equal(new Point(kx, ky) * (Units.SchematicGrid / 16), pins["K"]);
    }

    [Fact]
    public void A_drawing_on_half_the_grid_is_enlarged()
    {
        var p = LtspiceSchematic.Read("Version 4\nSHEET 1 1 1\nWIRE 24 8 24 40\nSYMBOL res 8 24 R0\nSYMATTR InstName R1\nSYMATTR Value 1k\n", "x", new LtspiceFiles(null)).Project;
        var c = p.Schematic.Components.Single();
        Assert.Contains(p.Schematic.Wires.Single().B, p.PartOf(c).Symbol.Pins.Select(x => c.Placement.Apply(x.Position)));
        Assert.All(p.PartOf(c).Symbol.Pins, x => Assert.Equal(x.Position, x.Position.Snap(Units.SchematicGrid)));
    }

    [Theory]
    [InlineData("10M", 10e-3)]
    [InlineData("10Meg", 10e6)]
    [InlineData("4K7", 4700)]
    [InlineData("100n", 100e-9)]
    [InlineData("1e-6", 1e-6)]
    [InlineData("{2*(a+1)}", 8)]
    [InlineData("{b**2/4}", 9)]
    [InlineData("{sqrt(16)-max(1,3)}", 1)]
    public void Numbers_and_expressions_are_worked_out(string text, double expected)
    {
        Assert.True(new LtspiceExpressions(".param a=3 b={2*a}").TryEvaluate(text, out var v));
        Assert.Equal(expected, v, Math.Abs(expected) * 1e-9);
    }

    [Theory]
    [InlineData("{nothing}")]
    [InlineData("{1+}")]
    [InlineData("{loop}")]
    [InlineData("")]
    public void What_cannot_be_worked_out_is_said_so(string text) => Assert.False(new LtspiceExpressions(".param loop={loop2+1} loop2={loop}").TryEvaluate(text, out _));

    [Fact]
    public void A_deeply_nested_expression_does_not_bring_it_down() =>
        Assert.False(new LtspiceExpressions("").TryEvaluate("{" + new string('(', 100_000) + "1", out _));

    [Fact]
    public void A_KiCad_netlist_becomes_a_drawn_schematic()
    {
        var import = SchematicImports.Read(Library("stage.net"));
        var p = import.Project;
        Assert.Equal(9, p.Schematic.Components.Length);
        string Part(string d) => p.PartOf(p.Schematic.FindByDesignator(d)!).Id;
        Assert.Equal(BuiltInParts.ElectrolyticCapacitor().Id, Part("C1"));
        // BC547 in KiCad: 1 C, 2 B, 3 E.
        Assert.Equal(BuiltInParts.Bjt(pnp: false, "CBE").Id, Part("Q1"));
        Assert.Equal(BuiltInParts.DualOpAmp().Id, Part("U1"));
        Assert.Equal("OUT", Net(p, "U1", "1"));
        Assert.Equal("+9V", Net(p, "R1", "1"));
        Assert.Equal(Net(p, "Q1", "C"), Net(p, "U1", "3"));
        Assert.Equal("GND", Net(p, "U2", "GND"));
        Assert.Contains("U2", Assert.Single(import.Warnings, w => w.Contains("MAX1044", StringComparison.Ordinal)), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("class-a-transistor.cheeseboard")]
    [InlineData("vibrato.cheeseboard")]
    [InlineData("tremolo.cheeseboard")]
    public void Our_own_KiCad_netlist_comes_back_as_the_same_circuit(string sample)
    {
        var project = Samples.Load(sample);
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".net");
        try
        {
            File.WriteAllText(path, KiCadNetlist.Write(project));
            var back = SchematicImports.Read(path).Project;
            static IEnumerable<string> Joined(Project p) => SchematicNetlist.Compute(p).Nets.Where(n => n.Pins.Length > 1)
                .Select(n => string.Join(' ', n.Pins.Select(x => $"{p.Schematic.Find(x.Component)!.Designator}-{x.Pin}").Order(StringComparer.Ordinal))).Order(StringComparer.Ordinal);
            Assert.Equal(Joined(project), Joined(back));
            Assert.Equal(project.Schematic.Components.Select(c => (c.Designator, c.Value)).Order(), back.Schematic.Components.Select(c => (c.Designator, c.Value)).Order());
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Theory]
    [InlineData("x.asc", "hello")]
    [InlineData("x.asc", "Version 4\nSHEET 1 1 1\n")]
    [InlineData("x.asc", "Version 4\nSHEET 1 1 1\nWIRE a b c d\n")]
    [InlineData("x.net", "* a SPICE netlist\n.end")]
    public void What_is_no_schematic_is_refused(string name, string text)
    {
        var dir = Directory.CreateTempSubdirectory("cheeseboard-tests-").FullName;
        try
        {
            File.WriteAllText(Path.Combine(dir, name), text);
            Assert.Throws<FormatException>(() => SchematicImports.Read(Path.Combine(dir, name)));
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void An_unknown_symbol_is_drawn_from_its_file_beside_the_schematic()
    {
        var dir = Directory.CreateTempSubdirectory("cheeseboard-tests-").FullName;
        try
        {
            File.WriteAllText(Path.Combine(dir, "gadget.asy"), "Version 4\nSymbolType BLOCK\nRECTANGLE Normal 64 64 -64 -64\nSYMATTR Prefix X\nSYMATTR Value GADGET\nPIN -64 0 NONE 8\nPINATTR PinName IN\nPINATTR SpiceOrder 1\nPIN 64 0 NONE 8\nPINATTR PinName OUT\nPINATTR SpiceOrder 2\n");
            File.WriteAllText(Path.Combine(dir, "x.asc"), "Version 4\nSHEET 1 1 1\nSYMBOL gadget 64 0 R0\nSYMATTR InstName U1\nFLAG 0 0 A\nFLAG 128 0 0\nTEXT 0 0 Left 2 !.subckt GADGET a b\\nR1 a b 1k\\n.ends\n");
            var p = SchematicImports.Read(Path.Combine(dir, "x.asc")).Project;
            Assert.Equal("A", Net(p, "U1", "IN"));
            Assert.Equal("GND", Net(p, "U1", "OUT"));
            Assert.Contains("XU1 A 0 GADGET", new SpiceNetlistExporter().Export(p).Text, StringComparison.Ordinal);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }
}
