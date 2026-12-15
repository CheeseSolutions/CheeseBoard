using CheeseBoard.Core.Connectivity;
using CheeseBoard.Core.Documents;
using CheeseBoard.Core.Editing;
using CheeseBoard.Core.Geometry;
using CheeseBoard.Core.Layouts;
using CheeseBoard.Core.Library;
using CheeseBoard.Core.Persistence;

namespace CheeseBoard.Formats.Tests;

public sealed class PartImportTests
{
    private const long G = Units.SchematicGrid;

    private static string File(string name) => Path.Combine(Samples.Folder(), "..", "tests", "CheeseBoard.Formats.Tests", "Libraries", name);

    private static PartImport All { get; } = PartImport.Read([File("Test.kicad_sym"), File("TO-TEST.kicad_mod"), File("models.lib")]);

    private static Part Part(string name) => All.Parts.Single(p => p.Name == name);

    [Fact]
    public void KiCad_symbols_become_parts_but_power_symbols_do_not()
    {
        Assert.Equal(["AMP2", "QBASE", "QDERIVED"], All.Parts.Where(p => p.Id.StartsWith(KiCadLibrary.Prefix, StringComparison.Ordinal)).Select(p => p.Name).Order());
        var amp = Part("AMP2");
        Assert.Equal("U", amp.ReferencePrefix);
        Assert.Equal("Dual amplifier", amp.Description);
        Assert.Contains("opamp", amp.Keywords);
    }

    [Fact]
    public void The_units_of_a_symbol_stand_side_by_side_on_the_grid()
    {
        var pins = Part("AMP2").Symbol.Pins;
        Assert.Equal(8, pins.Length);
        Assert.Equal(8, pins.Select(p => p.Position).Distinct().Count());
        Assert.All(pins, p => Assert.True(p.Position.X % G == 0 && p.Position.Y % G == 0));
        Assert.True(pins.Single(p => p.Number == "5").Position.X > pins.Single(p => p.Number == "1").Position.X);
        // KiCad's Y points up, ours down: + is above −.
        Assert.True(pins.Single(p => p.Number == "3").Position.Y < pins.Single(p => p.Number == "2").Position.Y);
        Assert.Equal(PinType.PowerIn, pins.Single(p => p.Number == "8").Type);
    }

    [Fact]
    public void A_derived_symbol_has_its_parents_drawing_and_its_own_type()
    {
        var (npn, pnp) = (Part("QBASE"), Part("QDERIVED"));
        Assert.Equal(npn.Symbol.Pins, pnp.Symbol.Pins);
        Assert.Equal("NPN", npn.Spice!.Polarity);
        Assert.Equal("PNP", pnp.Spice!.Polarity);
        Assert.Equal("QDERIVED", pnp.DefaultValue);
    }

    [Fact]
    public void An_arc_goes_through_its_middle_point()
    {
        var arc = Part("QBASE").Symbol.Shapes.OfType<ArcShape>().Single();
        var middle = (arc.StartDegrees + arc.SweepDegrees / 2) * Math.PI / 180;
        Assert.Equal(3, Units.ToMm(arc.Center.X) + Units.ToMm(arc.Radius) * Math.Cos(middle), 3);
        Assert.Equal(0, Units.ToMm(arc.Center.Y) + Units.ToMm(arc.Radius) * Math.Sin(middle), 3);
        Assert.Equal(180, Math.Abs(arc.SweepDegrees), 3);
    }

    [Fact]
    public void A_footprint_goes_onto_the_holes_and_to_the_symbol_that_asks_for_it()
    {
        var id = Assert.Single(All.Footprints);
        var footprint = Footprints.Find(id)!;
        Assert.Equal("TO-TEST", footprint.Name);
        // 1.27 mm apart in a row: spread to a hole each, in the row.
        Assert.Equal([new(0, 0), new(1, 0), new(2, 0)], footprint.Pads.Select(p => p.Offset));
        Assert.Contains(All.Notes, n => n.StartsWith("TO-TEST", StringComparison.Ordinal));
        Assert.Equal(id, Part("QBASE").Footprint);
        var component = new SchematicComponent(ComponentId.New(), "x", "Q1", "QBASE", default);
        Assert.Equal(id, Footprints.DefaultFor(Part("QBASE"), component));
        Assert.Equal("dip-8-w3", Footprints.DefaultFor(Part("AMP2"), component));
    }

    [Theory]
    [InlineData("custom:x|1@0,0|0,0,1,1")]
    [InlineData("custom:x||0,0,1,1|5")]
    [InlineData("custom:x|1@0,0|0,0,1|5")]
    [InlineData("custom:x|1@0,0|0,0,1,NaN|5")]
    [InlineData("custom:x|1@0,99999999999|0,0,1,1|5")]
    [InlineData("custom:")]
    public void A_broken_footprint_id_is_no_footprint(string id) => Assert.Null(Footprints.Find(id));

    [Fact]
    public void Spice_models_become_parts_that_carry_them()
    {
        Assert.Equal(["2NTEST", "AMPA", "AMPB", "BOX", "DX", "JT", "MYNPN"], All.Parts.Where(p => p.Id.StartsWith(SpiceLibrary.Prefix, StringComparison.Ordinal)).Select(p => p.Name).Order(StringComparer.Ordinal));
        Assert.Contains("VAF=80", Part("MYNPN").Spice!.Model!.Text, StringComparison.Ordinal);
        Assert.DoesNotContain("comment", Part("MYNPN").Spice!.Model!.Text, StringComparison.Ordinal);
        Assert.Equal("PNP", Part("2NTEST").Spice!.Polarity);
        Assert.Contains(All.Notes, n => n.StartsWith("SW1", StringComparison.Ordinal));
        // Op-amps are told by their nodes; anything else is a box.
        Assert.Equal(BuiltInParts.OpAmp().Symbol.Pins, Part("AMPA").Symbol.Pins);
        Assert.Equal(BuiltInParts.OpAmp().Symbol.Pins, Part("AMPB").Symbol.Pins);
        Assert.Equal(["in", "out", "com", "extra"], Part("BOX").Symbol.Pins.Select(p => p.Name));
        Assert.Contains(".model DX", Part("AMPA").Spice!.Model!.Text, StringComparison.Ordinal);
    }

    [Fact]
    public void A_file_without_models_is_noted_not_thrown()
    {
        var path = Path.GetTempFileName();
        try
        {
            System.IO.File.WriteAllText(path, "hello\nthere");
            var import = PartImport.Read([path]);
            Assert.Empty(import.Parts);
            Assert.Contains("no .model", Assert.Single(import.Notes), StringComparison.Ordinal);
        }
        finally
        {
            System.IO.File.Delete(path);
        }
    }

    // Two imported op-amps as followers and an imported transistor and JFET as followers too, all from a 9 V supply.
    private static Project Followers()
    {
        var h = new History(Project.Empty);
        void Net(string net, Point at) => h.Do(net is "GND" or "+9V" ? SchematicEdits.AddPort(net, at, net == "GND" ? PowerStyle.Ground : PowerStyle.Rail, ElementId.New()) : SchematicEdits.AddLabel(net, at, Rotation.R0, ElementId.New()));
        var x = 0;
        void Place(Part part, string? value, params (string Pin, string Net)[] nets)
        {
            var at = new Transform(new((x += 40) * G, 0));
            var id = ComponentId.New();
            h.Do(SchematicEdits.AddComponent(part, at, id));
            if (value is not null) h.Do(SchematicEdits.SetValue(id, value));
            foreach (var (pin, net) in nets) Net(net, at.Apply(part.Symbol.Pins.Single(p => p.Name == pin || p.Number == pin).Position));
        }
        Place(BuiltInParts.Resistor(), "10k", ("1", "+9V"), ("2", "MID"));
        Place(BuiltInParts.Resistor(), "10k", ("1", "MID"), ("2", "GND"));
        Place(Part("AMPA"), null, ("+", "MID"), ("-", "A"), ("OUT", "A"), ("V+", "+9V"), ("V-", "GND"));
        Place(Part("AMPB"), null, ("+", "MID"), ("-", "B"), ("OUT", "B"), ("V+", "+9V"), ("V-", "GND"));
        Place(Part("MYNPN"), null, ("B", "A"), ("C", "+9V"), ("E", "E"));
        Place(BuiltInParts.Resistor(), "1k", ("1", "E"), ("2", "GND"));
        Place(Part("2NTEST"), null, ("B", "A"), ("C", "GND"), ("E", "P"));
        Place(BuiltInParts.Resistor(), "1k", ("1", "+9V"), ("2", "P"));
        Place(Part("JT"), null, ("G", "A"), ("D", "+9V"), ("S", "S"));
        Place(BuiltInParts.Resistor(), "10k", ("1", "S"), ("2", "GND"));
        h.Do(SchematicEdits.Annotate());
        return h.Current;
    }

    [Fact]
    public void Imported_parts_simulate_with_their_own_models()
    {
        var result = new SpiceNetlistExporter().Export(Followers());
        Assert.Empty(result.Warnings);
        // Both op-amps bring the diode they share; it is there once.
        Assert.Equal(2, result.Text.Split(".model DX ").Length);
        var v = SpiceRunner.OperatingPoint(result.Text, "MID", "A", "B", "E", "P");
        Assert.Equal(4.5, v["MID"], 2);
        Assert.Equal(4.5, v["A"], 2);
        Assert.Equal(4.5, v["B"], 2);
        Assert.InRange(v["E"], 3.6, 4);
        Assert.InRange(v["P"], 5, 5.4);
        // Exported files keep the JFET as the vendor wrote it.
        Assert.Contains("RD=10", result.Text, StringComparison.Ordinal);
    }

    [Fact]
    public void Imported_parts_survive_saving()
    {
        var project = Followers();
        using var stream = new MemoryStream();
        ProjectFile.Save(project, stream, "test");
        stream.Position = 0;
        var loaded = ProjectFile.Load(stream);
        Assert.Equal(new SpiceNetlistExporter().Export(project).Text, new SpiceNetlistExporter().Export(loaded).Text);
        Assert.Equal(SchematicNetlist.Compute(project).Nets.Length, SchematicNetlist.Compute(loaded).Nets.Length);
    }
}
