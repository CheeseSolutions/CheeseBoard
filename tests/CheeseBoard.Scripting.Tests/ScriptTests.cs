using CheeseBoard.Core.Connectivity;
using CheeseBoard.Core.Documents;
using CheeseBoard.Core.Editing;
using CheeseBoard.Core.Geometry;
using CheeseBoard.Core.Layouts;
using CheeseBoard.Core.Library;
using CheeseBoard.Core.Persistence;
using CheeseBoard.Formats;
using CheeseBoard.Simulation;

namespace CheeseBoard.Scripting.Tests;

// One collection: the simulator's provider of behaviours is one for the process.
[Collection("scripts")]
public sealed class ScriptTests
{
    public ScriptTests() => ScriptHost.Install(_ => true);

    private static Project Sample(string name)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (!File.Exists(Path.Combine(dir.FullName, "samples", "starter.cheeseboard"))) dir = dir.Parent ?? throw new DirectoryNotFoundException("samples/ not found above the test folder");
        return ProjectFile.Load(Path.Combine(dir.FullName, "samples", name + ".cheeseboard"));
    }

    private static string Example(string name) => ScriptExample.All.Single(e => e.Name == name).Code;

    private static (Project Project, List<string> Output) Run(string code, Project? project = null)
    {
        var output = new List<string>();
        return (ScriptHost.RunMacro(code, project ?? Project.Empty, print: output.Add, cancel: TestContext.Current.CancellationToken), output);
    }

    // The part with its pins on nets of their names, and what a test adds.
    private static Project Bench(string code, string more, string? value = null)
    {
        var part = ScriptHost.MakePart(code);
        var start = Project.Empty.WithPart(part);
        var pins = string.Join(' ', part.Symbol.Pins.Select(p => $"Connect(\"{p.Name}\", $\"{{u.Name}}.{p.Number}\");"));
        return Run($"var u = Add(\"{part.Name}\"{(value is null ? "" : $", \"{value}\"")}); {pins}\n{more}", start).Project;
    }

    public static TheoryData<string> Examples => [.. ScriptExample.All.Select(e => e.Name)];

    [Theory]
    [MemberData(nameof(Examples))]
    public void Every_example_works(string name)
    {
        var example = ScriptExample.All.Single(e => e.Name == name);
        Assert.Empty(ScriptHost.Check(example.Code, example.IsMacro));
        if (example.IsMacro)
        {
            Assert.NotEmpty(Run(example.Code, Sample("class-a-transistor")).Output);
            return;
        }
        var part = ScriptHost.MakePart(example.Code);
        Assert.Equal(example.Code, part.Script);
        if (part.Footprint is { } footprint)
        {
            var leads = Footprints.Find(footprint)!;
            Assert.All(part.Symbol.Pins, p => Assert.NotEmpty(leads.PadsFor(p.Number, p.Name)));
        }
    }

    [Fact]
    public void A_macro_changes_the_document_it_is_given()
    {
        var project = Sample("starter");
        var (changed, output) = Run("""
            Find("R1").Value = "2k2";
            Find("R1").Number *= 2;
            var c = Add("Capacitor", "100n", 30, 4);
            Connect("OUT", $"{c.Name}.1");
            Print(c.Net("1")); Print(1.5); Print(Find("R1"));
            """, project);
        Assert.Equal("4.4 kΩ", changed.Schematic.FindByDesignator("R1")!.Value);
        Assert.Equal(["OUT", "1.5", "R1 4.4 kΩ"], output);
        Assert.Equal(new Point(60, 8) * Units.SchematicGrid, changed.Schematic.FindByDesignator("C1")!.Placement.Offset);
        Assert.NotEqual(project.Schematic, changed.Schematic);
    }

    [Fact]
    public void A_circuit_can_be_written_simulated_and_laid_out()
    {
        var (project, output) = Run(Example("Write a circuit") + """

            var v = Add("Signal source", "sine 10mV 1kHz");
            Connect("IN", $"{v.Name}.1"); Connect("GND", $"{v.Name}.2");
            Print(AtRest()["COLLECTOR"]);
            Print(Gain("OUT", 1000));
            Print(Record("OUT", 0.002).PeakToPeak);
            AddBoard("Board");
            Print(Autoroute("Board"));
            """);
        Assert.Equal("7 parts, 7 nets", output[0]);
        double At(int i) => double.Parse(output[i], System.Globalization.CultureInfo.InvariantCulture);
        Assert.InRange(At(1), 3, 6);
        Assert.InRange(At(2), 12, 14);
        Assert.InRange(At(3), 0.075, 0.1);
        Assert.Equal("0", output[4]);
        Assert.True(BoardAnalysis.Analyze(project, project.Layouts[0]).Nets.All(n => n.IsComplete));
    }

    [Fact]
    public void Values_are_rounded()
    {
        var (project, output) = Run("Add(\"Resistor\", \"4k99\"); Add(\"Capacitor\", \"97n\"); Add(\"Resistor\", \"10k\");\n" + Example("Round to E12"));
        Assert.Equal(["R1: 4k99 -> 4.7 kΩ", "C1: 97n -> 100 nF", "2 values changed"], output.OrderByDescending(l => l[0] == 'R').ThenByDescending(l => l[0]));
        Assert.Equal(3, project.Schematic.Components.Select(c => c.Placement.Offset).Distinct().Count());
    }

    [Fact]
    public void The_tolerances_leave_the_document_alone()
    {
        var project = Sample("class-a-transistor");
        var (after, output) = Run(Example("Tolerances"), project);
        Assert.Equal(project.Schematic.Components, after.Schematic.Components);
        Assert.Equal(2, output.Count);
    }

    [Theory]
    [InlineData("var x = 1;\nint y = \"a\";", 2, "int")]
    [InlineData("\n\nthrow new Exception(\"no\");", 3, "no")]
    [InlineData("for (var i = 0; i < 3; ++i)\n{\n    if (i == 2)\n        throw new Exception(\"late\");\n}", 4, "late")]
    [InlineData("Find(\"R99\");", 1, "R99")]
    [InlineData("Connect(\"OUT\", \"R1.9\");", 1, "R1 has no pin 9")]
    [InlineData("Add(\"Flux capacitor\");", 1, "Flux")]
    [InlineData("int F(int n) => F(n + 1);\nF(0);", 1, "without end")]
    [InlineData("void F()\n{\n    F();\n}\nF();", 3, "without end")]
    public void A_failure_names_its_line(string code, int line, string message)
    {
        var e = Assert.Throws<ScriptException>(() => Run(code, Sample("starter")));
        Assert.Equal(line, e.Line);
        Assert.Contains(message, e.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("while (true) { }")]
    [InlineData("while (true);")]
    [InlineData("for (;;) ;")]
    [InlineData("do { } while (true);")]
    [InlineData("again: goto again;")]
    [InlineData("foreach (var i in Enumerable.Repeat(1, int.MaxValue)) foreach (var j in Enumerable.Repeat(1, int.MaxValue)) { }")]
    public async Task An_endless_loop_can_be_stopped(string code)
    {
        using var stop = new CancellationTokenSource();
        var run = Task.Run(() => ScriptHost.RunMacro(code, Project.Empty, cancel: stop.Token), TestContext.Current.CancellationToken);
        await Task.Delay(1500, TestContext.Current.CancellationToken);
        Assert.False(run.IsCompleted);
        await stop.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => run.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken));
    }

    [Fact]
    public void A_programmed_oscillator_runs_at_the_speed_its_value_says()
    {
        var bench = Bench(Example("LFO"), """
            var v = Add("Battery", "9V"); Connect("V+", $"{v.Name}.1"); Connect("GND", $"{v.Name}.2", $"{u.Name}.2");
            """, "50Hz");
        using var sim = CircuitSimulation.Start(bench);
        Assert.Empty(sim.Warnings);
        sim.AdvanceTo(0.05);
        var (rises, last, low, high) = (0, 0.0, 9.0, 0.0);
        while (sim.Time < 0.25)
        {
            sim.Step();
            var square = sim.Voltage("SQR");
            if (last < 4.5 && square >= 4.5) ++rises;
            last = square;
            var triangle = sim.Voltage("TRI");
            (low, high) = (Math.Min(low, triangle), Math.Max(high, triangle));
        }
        Assert.InRange(rises, 10, 10);
        Assert.InRange(low, -0.01, 0.1);
        Assert.InRange(high, 8.9, 9.01);
    }

    [Fact]
    public void Two_of_a_programmed_part_do_not_share_their_variables()
    {
        var part = ScriptHost.MakePart(Example("LFO"));
        var project = Run("""
            var v = Add("Battery", "9V"); Connect("V+", $"{v.Name}.1"); Connect("GND", $"{v.Name}.2");
            foreach (var (speed, net) in new[] { ("50Hz", "A"), ("100Hz", "B") })
            {
                var u = Add("LFO", speed);
                Connect("V+", $"{u.Name}.V+"); Connect("GND", $"{u.Name}.GND", $"{u.Name}.RATE"); Connect(net, $"{u.Name}.SQR");
            }
            """, Project.Empty.WithPart(part)).Project;
        using var sim = CircuitSimulation.Start(project);
        // 7 ms: the slow one is in its first half, the fast one in its second.
        sim.AdvanceTo(0.007);
        Assert.InRange(sim.Voltage("A"), 8.9, 9.1);
        Assert.InRange(sim.Voltage("B"), -0.1, 0.1);
    }

    [Fact]
    public void A_delay_line_gives_the_signal_again_later()
    {
        var bench = Bench(Example("Delay"), """
            var v = Add("Battery", "9V"); Connect("V+", $"{v.Name}.1"); Connect("GND", $"{v.Name}.2");
            var s = Add("Signal source", "square 1V 20Hz"); Connect("IN", $"{s.Name}.1"); Connect("REF", $"{s.Name}.2");
            """, "10ms");
        using var sim = CircuitSimulation.Start(bench);
        // The square falls at 25 ms, so its echo falls at 35 ms.
        sim.AdvanceTo(0.0345);
        Assert.InRange(sim.Voltage("OUT"), 5.3, 5.6);
        sim.AdvanceTo(0.0355);
        Assert.InRange(sim.Voltage("OUT"), 3.4, 3.7);
    }

    [Fact]
    public void A_part_with_a_spice_model_is_exported_with_it()
    {
        var bench = Bench(Example("SPICE model"), "var v = Add(\"Signal source\", \"sine 1V 1591.5Hz\"); Connect(\"IN\", $\"{v.Name}.1\"); Connect(\"GND\", $\"{v.Name}.2\"); Print(Gain(\"OUT\", 1591.5));");
        Assert.Contains(".subckt TONE", new SpiceNetlistExporter().Export(bench).Text, StringComparison.Ordinal);
        var gain = Run("Print(Gain(\"OUT\", 1591.5));", bench).Output.Single();
        Assert.InRange(double.Parse(gain, System.Globalization.CultureInfo.InvariantCulture), -3.1, -2.9);
    }

    [Fact]
    public void Nothing_runs_without_trust()
    {
        var bench = Bench(Example("LFO"), "");
        ScriptHost.Install(code => code == "another");
        using var sim = CircuitSimulation.Start(bench);
        Assert.Contains("not trusted", Assert.Single(sim.Warnings), StringComparison.Ordinal);
        sim.AdvanceTo(0.01);
        Assert.Equal(0, sim.Voltage("SQR"), 6);
        Assert.Equal("LFO", Assert.Single(ScriptHost.Programmed(bench)).Name);
    }

    [Fact]
    public void A_script_that_fails_while_simulating_says_where()
    {
        var bench = Bench("Part(\"Bad\");\nPin(\"1\", \"OUT\", Right, Output);\nPin(\"2\", \"GND\", Left);\nStep(p =>\n{\n    if (p.Time > 0.001) throw new Exception(\"oops\");\n});", "");
        using var sim = CircuitSimulation.Start(bench);
        var e = Assert.Throws<SimulationException>(() => sim.AdvanceTo(0.01));
        Assert.Contains("U1", e.Message, StringComparison.Ordinal);
        Assert.Contains("line 6: oops", e.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void A_script_stuck_in_a_step_is_ended()
    {
        var bench = Bench("Part(\"Stuck\"); Pin(\"1\", \"OUT\", Right, Output); Pin(\"2\", \"GND\", Left); Step(p => { while (p.Time > 0.001) ; });", "");
        using var sim = CircuitSimulation.Start(bench);
        Assert.Contains("too long", Assert.Throws<SimulationException>(() => sim.AdvanceTo(0.01)).Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("var x = 1;", "names no part")]
    [InlineData("Part(\"A\");", "no pins")]
    [InlineData("Part(\"A\"); Pin(\"1\", \"A\", Left); Pin(\"1\", \"B\", Left);", "number 1")]
    [InlineData("Part(\"A\"); Pin(\"1\", \"A\", Left); Pin(\"2\", \"B\", 0, 0, Left);", "not both")]
    [InlineData("Part(\"A\"); Pin(\"1\", \"A\", 0.3, 0, Left);", "grid")]
    [InlineData("Part(\"A\"); Pin(\"1\", \"A\", Left); Pad(\"7\", 0, 0);", "no such pin")]
    [InlineData("Part(\"A\"); Pin(\"1\", \"A\", Left); Step(p => { });", "Output")]
    [InlineData("Part(\"A\"); Pin(\"1\", \"A\", Left); Spice(\".subckt X a b\\n.ends\");", "1 pins")]
    [InlineData("Part(\"A\"); Pin(\"1\", \"A\", Left); Footprint(\"nonsense\");", "nonsense")]
    public void A_part_that_makes_no_sense_is_refused(string code, string message) =>
        Assert.Contains(message, Assert.Throws<ScriptException>(() => ScriptHost.MakePart(code)).Message, StringComparison.Ordinal);

    [Fact]
    public void Scripted_parts_are_saved_with_the_project()
    {
        var bench = Bench(Example("LFO"), "");
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ProjectFile.Extension);
        try
        {
            ProjectFile.Save(bench, path, "test");
            var part = ProjectFile.Load(path).Library.Single(p => p.Name == "LFO");
            Assert.Equal(Example("LFO"), part.Script);
            Assert.Equal(SpiceKind.Behaviour, part.Spice!.Kind);
            Assert.Equal(100, part.Spice.OutputOhms);
        }
        finally
        {
            File.Delete(path);
        }
    }
}
