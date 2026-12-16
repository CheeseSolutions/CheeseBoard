using System.Globalization;
using System.IO.Compression;
using System.Text.RegularExpressions;
using CheeseBoard.Core.Checks;
using CheeseBoard.Core.Connectivity;
using CheeseBoard.Core.Documents;
using CheeseBoard.Core.Editing;
using CheeseBoard.Core.Geometry;
using CheeseBoard.Core.Layouts;

namespace CheeseBoard.Formats.Tests;

/// <summary>A PCB's production data (Gerber, Excellon) and the way to an outside autorouter and back (Specctra).</summary>
public sealed partial class PcbExportTests
{
    private const long P = Units.StandardPitch;

    [GeneratedRegex(@"D(\d+)\*")]
    private static partial Regex Select { get; }

    [GeneratedRegex(@"%ADD(\d+)[CR],")]
    private static partial Regex Define { get; }

    /// <summary>A sample on a PCB, placed and routed. CHEESEBOARD_PCB_OUT keeps the files, to look at with other programs.</summary>
    private static (Project Project, Layout Layout) Board(string file, PcbRules rules)
    {
        var project = Samples.Load(file) with { Layouts = [] };
        var layout = Layout.Create("PCB", new(48, 32), LayoutKind.Pcb) with { Pcb = rules };
        project = project.WithLayout(layout);
        foreach (var edit in (Func<Project, Edit>[])[p => LayoutEdits.SetPlacements(layout.Id, QuickPlacer.Place(p, layout.Id)), p => LayoutEdits.ReplaceAutoWires(layout.Id, Autorouter.Route(p, layout.Id).Wires), _ => LayoutEdits.Crop(layout.Id)])
        {
            project = edit(project).Apply(project);
        }
        return (project, project.FindLayout(layout.Id)!);
    }

    [Theory]
    [InlineData("class-a-transistor.cheeseboard", 2, "GND")]
    [InlineData("tremolo.cheeseboard", 2, "GND")]
    [InlineData("tremolo.cheeseboard", 1, null)]
    public void The_production_files_hold_every_pad_track_and_hole(string file, int layers, string? fill)
    {
        var (project, layout) = Board(file, new() { Layers = layers, BottomPour = fill });
        Assert.Empty(GerberExport.Warnings(project, layout));
        var files = GerberExport.Files(project, layout);
        Assert.Equal(layers == 1 ? 5 : 7, files.Length);
        foreach (var gerber in files.Where(f => !f.Name.EndsWith(".drl", StringComparison.Ordinal)))
        {
            Assert.StartsWith("G04", gerber.Text, StringComparison.Ordinal);
            Assert.EndsWith("M02*\n", gerber.Text, StringComparison.Ordinal);
            Assert.All(gerber.Text, c => Assert.InRange(c, '\n', '~'));
            var defined = Define.Matches(gerber.Text).Select(m => m.Groups[1].Value).ToHashSet();
            Assert.All(gerber.Text.Split('\n').Where(l => l.StartsWith('D')), l => Assert.Contains(Select.Match(l).Groups[1].Value, defined));
        }
        var copper = BoardAnalysis.Analyze(project, layout).Copper!;
        var holes = copper.Items.Where(i => i.Drill > 0).Select(i => i.A).Distinct().Count();
        Assert.Equal(holes, files[^1].Text.Split('\n').Count(l => l.StartsWith('X')));
        var pads = copper.Items.Count(i => i.Layer is null && i.Drill > 0.5);
        Assert.Equal(pads, files.Single(f => f.Name.EndsWith(".gbs", StringComparison.Ordinal)).Text.Split('\n').Count(l => l.EndsWith("D03*", StringComparison.Ordinal)));
        // Nothing lies outside the board, whose corner is the origin.
        var (width, height) = (layout.Board.Columns * P, layout.Board.Rows * P);
        foreach (Match m in Regex.Matches(string.Concat(files.Where(f => !f.Name.EndsWith(".drl", StringComparison.Ordinal) && !f.Name.EndsWith(".gto", StringComparison.Ordinal)).Select(f => f.Text)), @"X(-?\d+)Y(-?\d+)"))
        {
            Assert.InRange(long.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture), 0, width);
            Assert.InRange(long.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture), 0, height);
        }
        using var zip = new ZipArchive(new MemoryStream(GerberExport.Zip(project, layout)));
        Assert.Equal(files.Select(f => f.Name), zip.Entries.Select(e => e.Name));
        if (Environment.GetEnvironmentVariable("CHEESEBOARD_PCB_OUT") is { Length: > 0 } folder)
        {
            var target = Path.Combine(folder, $"{Path.GetFileNameWithoutExtension(file)}-{layers}");
            Directory.CreateDirectory(target);
            foreach (var f in files) File.WriteAllText(Path.Combine(target, f.Name), f.Text);
        }
    }

    [Theory]
    [InlineData(2)]
    [InlineData(1)]
    public void Screw_holes_are_drilled_without_copper(int layers)
    {
        var (project, layout) = Board("class-a-transistor.cheeseboard", new() { Layers = layers, BottomPour = "GND" });
        project = LayoutEdits.AddCornerHoles(layout.Id, ScrewSize.M3).Apply(project);
        layout = project.FindLayout(layout.Id)!;
        Assert.Empty(GerberExport.Warnings(project, layout));
        var files = GerberExport.Files(project, layout);
        var bare = files.Single(f => f.Name.EndsWith("-NPTH.drl", StringComparison.Ordinal)).Text;
        Assert.Contains("C3.200", bare, StringComparison.Ordinal);
        // The last tool is the biggest: four holes, the same distance from both edges of the board.
        var at = bare[bare.LastIndexOf("\nT", bare.LastIndexOf("\nT0", StringComparison.Ordinal) - 1, StringComparison.Ordinal)..].Split('\n').Where(l => l.StartsWith('X')).ToList();
        Assert.Equal(4, at.Count);
        Assert.Contains("X3.81Y3.81", at);
        if (layers == 2) Assert.DoesNotContain("C3.200", files.Single(f => f.Name.EndsWith("-PTH.drl", StringComparison.Ordinal)).Text, StringComparison.Ordinal);
        Assert.Equal(4 * layers, Regex.Count(Specctra.Design(project, layout), @"\(keepout "));
    }

    [Fact]
    public void Net_names_are_escaped()
    {
        var project = Samples.Load("starter.cheeseboard") with { Layouts = [], Name = "Größe 1*" };
        var layout = Layout.Create("PCB", new(20, 14), LayoutKind.Pcb);
        project = project.WithLayout(layout);
        Assert.All(GerberExport.Files(project, layout), f => Assert.Matches("^[A-Za-z0-9_.-]+$", f.Name));
        Assert.NotEmpty(GerberExport.Warnings(project, layout));
        Assert.Throws<ArgumentException>(() => GerberExport.Files(project, Layout.Create("Perfboard")));
    }

    [Theory]
    [InlineData("starter.cheeseboard", 2)]
    [InlineData("tremolo.cheeseboard", 2)]
    [InlineData("tremolo.cheeseboard", 1)]
    public void A_design_names_every_pin_and_net(string file, int layers)
    {
        var (project, layout) = Board(file, new() { Layers = layers });
        var design = Specctra.Design(project, layout);
        if (Environment.GetEnvironmentVariable("CHEESEBOARD_PCB_OUT") is { Length: > 0 } folder)
        {
            Directory.CreateDirectory(folder);
            File.WriteAllText(Path.Combine(folder, $"{Path.GetFileNameWithoutExtension(file)}-{layers}.dsn"), design);
        }
        Assert.Equal(design.Count(c => c == '('), design.Count(c => c == ')'));
        Assert.Equal(layers, Regex.Count(design, @"\(type signal\)"));
        // The autorouter's own tracks are not sent along.
        Assert.DoesNotContain("(type protect)", design, StringComparison.Ordinal);
        foreach (var net in SchematicNetlist.Compute(project).Nets.Where(n => n.Pins.Length > 1)) Assert.Contains($"(net \"{net.Name}\"", design, StringComparison.Ordinal);
        foreach (var c in project.Schematic.Components.Where(c => layout.Parts.Any(p => p.Component == c.Id && p.Placement is not null))) Assert.Contains($"(component \"{c.Designator}\"", design, StringComparison.Ordinal);
    }

    [Fact]
    public void A_session_brings_back_tracks_and_vias_but_not_the_users_own()
    {
        var own = new PcbTrack(ElementId.New(), CopperLayer.Bottom, [new(0, 0), new(4 * P, 0)], 400_000);
        var layout = Layout.Create("PCB", new(20, 14), LayoutKind.Pcb) with { Wires = [own] };
        const string session = """
            (session "x.ses" (base_design "x.dsn") (placement (resolution um 10))
              (routes (resolution um 10) (parser (host_cad "CheeseBoard"))
                (network_out
                  (net "GND"
                    (wire (path F.Cu 4000 25400 -50800 50800 -50800 50800 -76200))
                    (wire (path B.Cu 4000 25400 0 76200 0))
                    (via "Via" 50800 -76200)
                  ))))
            """;
        var wires = Specctra.ReadSession(session, layout);
        Assert.Equal(2, wires.Length);
        var track = Assert.IsType<PcbTrack>(wires[0]);
        Assert.Equal((CopperLayer.Top, 400_000L), (track.Layer, track.Width));
        Assert.Equal([new Point(P, 2 * P), new Point(2 * P, 2 * P), new Point(2 * P, 3 * P)], track.Path);
        Assert.Equal(new Point(2 * P, 3 * P), Assert.IsType<Via>(wires[1]).At);
        Assert.Throws<FormatException>(() => Specctra.ReadSession("(pcb x)", layout));
        Assert.Throws<FormatException>(() => Specctra.ReadSession("nonsense", layout));
    }

    /// <summary>With CHEESEBOARD_PCB_OUT: a session that an outside router made of a design written above (same name).</summary>
    [Theory]
    [InlineData("starter.cheeseboard", 2)]
    [InlineData("tremolo.cheeseboard", 2)]
    [InlineData("tremolo.cheeseboard", 1)]
    public void A_routers_session_finishes_the_board(string file, int layers)
    {
        var path = Path.Combine(Environment.GetEnvironmentVariable("CHEESEBOARD_PCB_OUT") ?? "", $"{Path.GetFileNameWithoutExtension(file)}-{layers}.ses");
        Assert.SkipUnless(File.Exists(path), "No session to read");
        var (project, layout) = Board(file, new() { Layers = layers });
        var routed = LayoutEdits.ReplaceAutoWires(layout.Id, Specctra.ReadSession(File.ReadAllText(path), layout)).Apply(project);
        var analysis = BoardAnalysis.Analyze(routed, routed.FindLayout(layout.Id)!);
        Assert.True(analysis.IsDone, string.Join("\n", analysis.Nets.Where(n => !n.IsComplete).Select(n => n.Name)));
        Assert.DoesNotContain(analysis.Problems, p => p.Severity == Severity.Error);
    }
}
