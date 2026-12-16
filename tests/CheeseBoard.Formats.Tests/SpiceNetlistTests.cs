namespace CheeseBoard.Formats.Tests;

public sealed class SpiceNetlistTests(ITestOutputHelper output)
{
    private static readonly SpiceNetlistExporter Exporter = new();

    private ExportResult Export(string file)
    {
        var result = Exporter.Export(Samples.Load(file));
        output.WriteLine(result.Text);
        foreach (var warning in result.Warnings) output.WriteLine("warning: " + warning);
        return result;
    }

    [Fact]
    public void The_starter_divides_9_V_in_half_and_lights_the_LED()
    {
        var result = Export("starter.cheeseboard");
        Assert.Empty(result.Warnings);
        // V1 drives +9V, so no extra supply source.
        Assert.DoesNotContain("V_P9V", result.Text, StringComparison.Ordinal);
        var v = SpiceRunner.OperatingPoint(result.Text, "P9V", "MID");
        Assert.Equal(9, v["P9V"], 3);
        Assert.Equal(4.5, v["MID"], 3);
    }

    // A follower: where its input is, its output is too, up to 1.5 V from the rails.
    [Theory]
    [InlineData(4.5, 4.5, 0.01)]
    [InlineData(2, 2, 0.01)]
    [InlineData(7, 7, 0.01)]
    [InlineData(8.9, 7.5, 0.2)]
    [InlineData(0.1, 1.5, 0.2)]
    public void The_generic_op_amp_follows_and_stops_short_of_its_rails(double input, double output, double tolerance)
    {
        var model = SpiceModels.Subcircuit("TL071", 5);
        var v = SpiceRunner.OperatingPoint(FormattableString.Invariant($"* follower\nVS VCC 0 9\nVI IN 0 {input}\nXU1 IN OUT OUT VCC 0 TL071\nRL OUT 0 10k\n{model}\n.op\n.end\n"), "OUT");
        Assert.Equal(output, v["OUT"], tolerance);
    }

    // With gain: 10 times a tenth of a volt.
    [Fact]
    public void The_generic_op_amp_amplifies()
    {
        var model = SpiceModels.Subcircuit("TL071", 5);
        var v = SpiceRunner.OperatingPoint($"* inverting\nVP VCC 0 12\nVN VEE 0 -12\nVI IN 0 0.1\nR1 IN INV 10k\nR2 INV OUT 100k\nXU1 0 INV OUT VCC VEE TL071\n{model}\n.op\n.end\n", "OUT");
        Assert.Equal(-1, v["OUT"], 0.001);
    }

    [Fact]
    public void The_transistor_stage_is_biased_for_class_A()
    {
        var result = Export("class-a-transistor.cheeseboard");
        Assert.Empty(result.Warnings);
        Assert.Contains("V_P9V P9V 0 DC 9", result.Text, StringComparison.Ordinal);
        Assert.Contains("Q1 Net_C3_1 Net_C1_2 Net_C2_1 Q2N3904\n", result.Text, StringComparison.Ordinal);
        Assert.Contains(".model Q2N3904 NPN(", result.Text, StringComparison.Ordinal);
        var netlist = result.Text;
        var collector = Node(netlist, "Q1", 0);
        var emitter = Node(netlist, "Q1", 2);
        var v = SpiceRunner.OperatingPoint(netlist, collector, emitter);
        // Base at 9 V × 10k/57k ≈ 1.6 V, emitter about 0.65 V lower: 0.9–1.0 V; collector near half the supply.
        Assert.InRange(v[emitter], 0.85, 1.05);
        Assert.InRange(v[collector], 3.8, 5.6);
    }

    [Fact]
    public void The_tube_stage_idles_near_1_mA()
    {
        var result = Export("class-a-tube.cheeseboard");
        Assert.Empty(result.Warnings);
        Assert.Contains(".subckt 12AX7 P G K", result.Text, StringComparison.Ordinal);
        var plate = Node(result.Text, "XV2", 0);
        var cathode = Node(result.Text, "XV2", 2);
        var v = SpiceRunner.OperatingPoint(result.Text, plate, cathode);
        // A 12AX7 at 250 V with 100k and 1k5: about 0.8–1 mA, so the cathode sits at 1.2–1.5 V and the plate 150–175 V.
        Assert.InRange(v[cathode], 1.0, 1.7);
        Assert.InRange(v[plate], 140, 185);
    }

    [Fact]
    public void The_vibrato_exports_and_settles_at_its_bias_points()
    {
        var result = Export("vibrato.cheeseboard");
        Assert.Empty(result.Warnings);
        Assert.Contains("RV1_A ", result.Text, StringComparison.Ordinal);
        var lfoCollector = Node(result.Text, "Q1", 0);
        var splitterBase = Node(result.Text, "Q2", 1);
        var secondBase = Node(result.Text, "Q3", 1);
        var firstDrain = Node(result.Text, "J1", 0);
        var v = SpiceRunner.OperatingPoint(result.Text, lfoCollector, splitterBase, secondBase, firstDrain, "LFO");
        // Both splitters biased at 9 V × 82k/182k ≈ 4 V, their collectors near 5.6 V.
        Assert.InRange(v[splitterBase], 3.6, 4.4);
        Assert.InRange(v[secondBase], 3.6, 4.4);
        Assert.InRange(v[firstDrain], 5, 6.2);
        Assert.InRange(v[lfoCollector], 2.5, 7);
        // BIAS at 0.4 puts the gates about 0.7 V under the sources: near the J201's pinch-off, where the LFO acts.
        Assert.InRange(v["LFO"], 4.4, 5.4);
        Assert.InRange(v[firstDrain] - v["LFO"], 0.3, 1.2);
    }

    [Theory]
    [InlineData("+9V", "P9V")]
    [InlineData("-15V", "N15V")]
    [InlineData("Net-(R1-2)", "Net_R1_2")]
    [InlineData("OUT", "OUT")]
    public void Net_names_become_SPICE_node_names(string net, string node) => Assert.Equal(node, SpiceNetlistExporter.Sanitize(net));

    [Theory]
    [InlineData('R', "R1", "R1")]
    [InlineData('R', "RV1", "RV1")]
    [InlineData('X', "V2", "XV2")]
    [InlineData('V', "BT1", "VBT1")]
    public void Element_names_start_with_their_letter(char letter, string designator, string name) =>
        Assert.Equal(name, SpiceNetlistExporter.Prefixed(letter, designator));

    /// <summary>The node of an element's n-th connection, read from the netlist line.</summary>
    private static string Node(string netlist, string element, int index) =>
        netlist.Split('\n').Single(l => l.StartsWith(element + " ", StringComparison.Ordinal)).Split(' ')[1 + index];
}
