using CheeseBoard.Core.Connectivity;
using CheeseBoard.Core.Documents;
using CheeseBoard.Core.Editing;
using CheeseBoard.Core.Geometry;
using CheeseBoard.Core.Layouts;
using CheeseBoard.Core.Library;
using CheeseBoard.Core.Persistence;

namespace CheeseBoard.Core.Tests.Editing;

public sealed class SnippetTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("cheeseboard-tests-").FullName;

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    // With their layouts: the samples as shipped.
    private static Project Sample(string name) => ProjectFile.Load(Path.Combine(Folder(), name + ".cheeseboard"));

    private static string Folder()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (!File.Exists(Path.Combine(dir.FullName, "samples", "starter.cheeseboard"))) dir = dir.Parent ?? throw new DirectoryNotFoundException("samples/ not found above the test folder");
        return Path.Combine(dir.FullName, "samples");
    }

    private static Selection All(Project p) => new(
        [.. p.Schematic.Components.Select(c => c.Id)],
        [.. p.Schematic.Wires.Select(w => w.Id), .. p.Schematic.Labels.Select(l => l.Id), .. p.Schematic.Ports.Select(o => o.Id)]);

    private static Project Insert(Project into, Project snippet)
    {
        var h = new History(into);
        h.Do(Snippets.Insert(into, snippet, Point.Zero, out _));
        return h.Current;
    }

    private static List<string> Joined(Project p) => [.. SchematicNetlist.Compute(p).Nets.Where(n => n.Pins.Length > 1)
        .Select(n => string.Join(' ', n.Pins.Select(x => $"{p.Schematic.Find(x.Component)!.Designator}-{x.Pin}").Order(StringComparer.Ordinal))).Order(StringComparer.Ordinal)];

    [Theory]
    [InlineData("class-a-transistor")]
    [InlineData("vibrato")]
    public void A_whole_circuit_comes_back_with_its_finished_board(string sample)
    {
        var project = Sample(sample);
        var snippet = Snippets.Take(project, All(project), "Copy")!;
        var into = Project.Empty.WithLayout(Layout.Create("Board", new(60, 40)));
        var result = Insert(into, snippet);
        Assert.Equal(Joined(project), Joined(result));
        var (before, after) = (BoardAnalysis.Analyze(project, project.Layouts[0]), BoardAnalysis.Analyze(result, result.Layouts[0]));
        Assert.Equal(before.Placed.Length, after.Placed.Length);
        Assert.Equal(before.Nets.Count(n => n.IsComplete), after.Nets.Count(n => n.IsComplete));
        Assert.DoesNotContain(after.Nets, n => !n.ShortedWith.IsEmpty);
        // A piece is as big as it has to be.
        Assert.All(snippet.Layouts[0].Wires.SelectMany(w => w.Holes), h => Assert.True(snippet.Layouts[0].Board.Contains(h)));
        Assert.True(snippet.Layouts[0].Board.Columns <= project.Layouts[0].Board.Columns + 1);
    }

    [Fact]
    public void A_piece_of_a_board_keeps_only_the_wires_among_its_parts()
    {
        var project = Sample("class-a-transistor");
        var layout = project.Layouts[0];
        foreach (var pair in project.Schematic.Components.Where(c => layout.Find(c.Id)?.Placement is not null).Chunk(3).Where(c => c.Length > 1))
        {
            var snippet = Snippets.Take(project, new([.. pair.Select(c => c.Id)], []), "Piece")!;
            var piece = Assert.Single(snippet.Layouts);
            var pins = BoardAnalysis.PlacedParts(snippet, piece).SelectMany(p => p.Pads).Select(p => p.Hole).ToHashSet();
            foreach (var w in piece.Wires)
            {
                foreach (var end in new[] { w.Ends.A, w.Ends.B }) Assert.True(pins.Contains(end) || piece.Wires.Any(o => o != w && o.Holes.Contains(end)));
            }
        }
    }

    [Fact]
    public void Two_of_a_kind_share_the_supply_but_not_their_signals()
    {
        var snippet = BuiltInSnippets.All[0].Snippet;
        var twice = Insert(Insert(Project.Empty, snippet), snippet);
        var nets = SchematicNetlist.Compute(twice).Nets;
        Assert.Equal(["IN", "IN_2", "OUT", "OUT_2"], twice.Schematic.Labels.Select(l => l.Name).Distinct().Order());
        Assert.Equal(4, nets.Single(n => n.Name == "+9V").Pins.Length);
        Assert.Equal(2 * snippet.Schematic.Components.Length, twice.Schematic.Components.Select(c => c.Designator).Distinct().Count());
        // Beside each other, not on top.
        var bounds = twice.Schematic.Components.Select(c => SchematicGeometry.Bounds(twice, c)).ToList();
        for (var i = 0; i < bounds.Count; ++i) for (var j = 0; j < i; ++j) Assert.False(bounds[i].Overlaps(bounds[j]));
    }

    [Fact]
    public void A_full_board_leaves_the_parts_in_the_tray()
    {
        var project = Sample("class-a-transistor");
        var snippet = Snippets.Take(project, All(project), "Copy")!;
        var result = Insert(Project.Empty.WithLayout(Layout.Create("Small", new(5, 5))), snippet);
        Assert.Empty(BoardAnalysis.PlacedParts(result, result.Layouts[0]));
        Assert.Empty(result.Layouts[0].Wires);
    }

    [Fact]
    public void Nothing_already_on_the_board_is_touched()
    {
        var project = Sample("class-a-transistor");
        var snippet = Snippets.Take(project, All(project), "Copy")!;
        var roomy = project with { Layouts = [project.Layouts[0] with { Board = new(90, 70) }] };
        var result = Insert(roomy, snippet);
        Assert.Equal(2 * BoardAnalysis.PlacedParts(project, project.Layouts[0]).Count(), BoardAnalysis.PlacedParts(result, result.Layouts[0]).Count());
        Assert.DoesNotContain(BoardAnalysis.Analyze(result, result.Layouts[0]).Nets, n => !n.ShortedWith.IsEmpty);
        Assert.Equal(roomy.Layouts[0].Parts, result.Layouts[0].Parts.Take(roomy.Layouts[0].Parts.Length));
    }

    [Fact]
    public void A_part_with_other_pins_under_the_same_id_joins_beside_the_projects()
    {
        var snippet = BuiltInSnippets.All[0].Snippet;
        var resistor = BuiltInParts.Resistor();
        var moved = resistor with { Symbol = resistor.Symbol with { Pins = [.. resistor.Symbol.Pins.Select(p => p with { Position = p.Position * 2 })] } };
        var result = Insert(Project.Empty.WithPart(moved), snippet);
        Assert.Equal(Joined(snippet), Joined(result));
        Assert.Equal(moved, result.FindPart(resistor.Id));
    }

    [Fact]
    public void The_built_in_ones_are_whole()
    {
        foreach (var (snippet, description) in BuiltInSnippets.All)
        {
            Assert.NotEmpty(description);
            Assert.Empty(SchematicNetlist.Compute(snippet).Unconnected);
        }
    }

    [Fact]
    public void The_folder_keeps_them_under_their_names()
    {
        var folder = new SnippetFolder(Path.Combine(_folder, "snippets"));
        Assert.Empty(folder.Load(out _));
        var snippet = BuiltInSnippets.All[0].Snippet;
        folder.Save(snippet with { Name = "In/Out: a \"stage\"" }, "test");
        folder.Save(snippet with { Name = "con" }, "test");
        File.WriteAllText(Path.Combine(folder.Path, "broken.cheeseboard"), "no project");
        var loaded = folder.Load(out var problems);
        Assert.Equal(["In-Out- a -stage-", "_con"], loaded.Select(l => l.Snippet.Name));
        Assert.Contains("broken", Assert.Single(problems), StringComparison.Ordinal);
        Assert.Equal(Joined(snippet), Joined(loaded[0].Snippet));
        Assert.StartsWith(folder.Path, folder.FileOf("../../elsewhere"), StringComparison.Ordinal);
        Assert.Equal(folder.Path, Path.GetDirectoryName(folder.FileOf("../../elsewhere")));
    }
}
