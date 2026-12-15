using System.Buffers.Binary;
using CheeseBoard.Core.Checks;
using CheeseBoard.Core.Layouts;
using CheeseBoard.Core.ThreeD;
using CheeseBoard.Formats;

namespace CheeseBoard.Simulation.Tests;

/// <summary>
/// The maturity goal, end to end, for each goal circuit: it opens, passes the electrical rules check, simulates with a
/// signal at the output, has a finished perfboard (every net wired, no design rule errors or warnings), and exports the
/// SPICE and KiCad netlists, the bill of materials, the build sheet and the 3D model in every format.
/// </summary>
public sealed class MaturityGoalTests
{
    public static TheoryData<string, bool, double> Goals => new()
    {
        { "class-a-transistor.cheeseboard", false, 5e-3 },
        { "class-a-tube.cheeseboard", false, 5e-3 },
        { "vibrato.cheeseboard", true, 0.3 },
        { "tremolo.cheeseboard", true, 0.3 },
    };

    [Theory]
    [MemberData(nameof(Goals))]
    public void The_goal_circuit_goes_from_schematic_to_3d(string file, bool powerOn, double seconds)
    {
        var project = Samples.Load(file);

        Assert.DoesNotContain(Erc.Check(project), d => d.Severity == Severity.Error);

        using (var sim = CircuitSimulation.Start(project, new SimulationSettings(10e-6, powerOn)))
        {
            var (low, high) = (double.MaxValue, double.MinValue);
            for (var t = 0.0; t <= seconds; t += seconds / 200)
            {
                sim.AdvanceTo(t);
                var v = sim.Voltage("OUT");
                (low, high) = (Math.Min(low, v), Math.Max(high, v));
            }
            Assert.True(high - low > 1e-3, $"{file}: OUT swings only {high - low:G3} V");
        }

        var layout = Assert.Single(project.Layouts);
        var analysis = BoardAnalysis.Analyze(project, layout);
        Assert.True(analysis.IsDone);
        Assert.DoesNotContain(analysis.Problems, p => p.Severity != Severity.Info);

        foreach (var exporter in Exporters.All.Append(new BoardSheetExporter(layout.Id)))
        {
            var result = exporter.Export(project);
            Assert.True(result.Text.Length > 100, exporter.Id);
            if (exporter is BoardSheetExporter) Assert.Empty(result.Warnings);
        }

        var scene = BoardModel.Build(project, layout);
        foreach (var exporter in ModelExporters.All) Assert.True(exporter.Export(scene).Length > 10_000, exporter.Id);
        Assert.Equal(0x46546C67u, BinaryPrimitives.ReadUInt32LittleEndian(new GlbExporter().Export(scene)));
    }
}
