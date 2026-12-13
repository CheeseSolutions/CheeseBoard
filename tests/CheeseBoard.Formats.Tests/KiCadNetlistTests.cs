using CheeseBoard.Core.Connectivity;

namespace CheeseBoard.Formats.Tests;

public sealed class KiCadNetlistTests
{
    [Fact]
    public void A_written_netlist_reads_back_with_the_same_nets()
    {
        var project = Samples.Load("class-a-transistor.cheeseboard");
        var text = new KiCadNetlistExporter().Export(project).Text;
        Assert.True(KiCadNetlist.CanRead(text));
        var read = KiCadNetlist.Parse(text);

        Assert.Equal(project.Schematic.Components.Length, read.Components.Length);
        Assert.Contains(read.Components, c => c is { Reference: "Q1", Value: "2N3904" });
        var nets = SchematicNetlist.Compute(project).Nets.Where(n => n.Pins.Length > 1).ToList();
        Assert.Equal(nets.Count, read.Nets.Length);
        var gnd = read.Nets.Single(n => n.Name == "GND");
        Assert.Contains(("Q1", "1"), read.Nets.Single(n => n.Nodes.Contains(("R2", "1"))).Nodes);
        Assert.Equal(nets.Single(n => n.Name == "GND").Pins.Length, gnd.Nodes.Length);
    }

    [Fact]
    public void Reads_what_KiCad_writes()
    {
        const string text = """
            (export (version "E")
              (design (source "amp.kicad_sch") (tool "Eeschema 8.0.4"))
              (components
                (comp (ref "R1") (value "10k") (footprint "Resistor_THT:R_Axial"))
                (comp (ref "C1") (value "100n") (footprint "")))
              (nets
                (net (code "1") (name "IN") (node (ref "R1") (pin "1")) (node (ref "C1") (pin "2") (pinfunction "~")))
                (net (code "2") (name "unconnected-(R1-Pad2)") (node (ref "R1") (pin "2")))))
            """;
        var read = KiCadNetlist.Parse(text);
        Assert.Equal("Resistor_THT:R_Axial", read.Components[0].Footprint);
        Assert.Equal([("R1", "1"), ("C1", "2")], read.Nets.Single().Nodes);
    }

    [Theory]
    [InlineData("(export (nets")]
    [InlineData("(kicad_sch)")]
    public void Rejects_what_is_not_a_netlist(string text) => Assert.Throws<FormatException>(() => KiCadNetlist.Parse(text));
}
