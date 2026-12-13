using CheeseBoard.Core.Checks;
using CheeseBoard.Core.Connectivity;
using CheeseBoard.Core.Documents;
using CheeseBoard.Core.Layouts;
using CheeseBoard.Core.Persistence;

namespace CheeseBoard.Core.Tests.Samples;

/// <summary>
/// The repo's <c>samples/</c>: each file opens and is wired as intended. <c>CHEESEBOARD_WRITE_SAMPLES=1</c> rewrites them
/// from <see cref="SampleProjects"/> first.
/// </summary>
public sealed class SampleFileTests
{
    public static TheoryData<string> Files() => [.. SampleProjects.All().Select(s => s.File)];

    [Theory]
    [MemberData(nameof(Files))]
    public void A_sample_opens_and_is_wired_as_drawn(string file)
    {
        var (_, drawn, nets) = SampleProjects.All().Single(s => s.File == file);
        var path = Path.Combine(SamplesFolder(), file);
        if (Environment.GetEnvironmentVariable("CHEESEBOARD_WRITE_SAMPLES") == "1") ProjectFile.Save(SampleProjects.WithPerfboard(file, drawn), path, "samples");

        var project = ProjectFile.Load(path);
        var netlist = SchematicNetlist.Compute(project);
        Assert.Empty(netlist.Unconnected);
        var netOf = new Dictionary<string, string>();
        foreach (var net in netlist.Nets)
        {
            foreach (var pin in net.Pins) netOf[Describe(project, pin)] = net.Name;
        }
        var seen = new HashSet<string>();
        foreach (var group in nets)
        {
            var names = group.Select(p => netOf.TryGetValue(p, out var n) ? n : $"(no net for {p})").Distinct().ToList();
            Assert.True(names.Count == 1, $"{file}: {string.Join(", ", group)} are on {string.Join(" / ", names)}");
            Assert.True(seen.Add(names[0]), $"{file}: {string.Join(", ", group)} joins another group's net {names[0]}");
        }
        Assert.Equal(netOf.Count, nets.Sum(g => g.Length));
    }

    [Theory]
    [MemberData(nameof(Files))]
    public void A_sample_has_a_finished_perfboard(string file)
    {
        var project = ProjectFile.Load(Path.Combine(SamplesFolder(), file));
        var layout = Assert.Single(project.Layouts);
        var analysis = BoardAnalysis.Analyze(project, layout);
        Assert.True(analysis.IsDone, string.Join("\n", analysis.Problems.Select(p => $"{p.Code} {p.Message}")));
        Assert.DoesNotContain(analysis.Problems, p => p.Severity != Severity.Info);
    }

    /// <summary>A pin as R1.2 or Q1.B (by the pin's name).</summary>
    private static string Describe(Project project, PinRef pin)
    {
        var component = project.Schematic.Find(pin.Component)!;
        var name = project.FindPart(component.PartId)!.Symbol.FindPin(pin.Pin)!.Name;
        return $"{component.Designator}.{name}";
    }

    private static string SamplesFolder()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            var samples = Path.Combine(dir.FullName, "samples");
            if (Directory.Exists(samples) && Directory.Exists(Path.Combine(dir.FullName, "src"))) return samples;
        }
        throw new DirectoryNotFoundException("samples/ not found above the test folder");
    }
}
