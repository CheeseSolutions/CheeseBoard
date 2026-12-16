using System.Globalization;
using CheeseBoard.Core.Checks;
using CheeseBoard.Core.Documents;
using CheeseBoard.Core.Editing;
using CheeseBoard.Core.Geometry;
using CheeseBoard.Core.Layouts;
using CheeseBoard.Core.Tests.Samples;
using Stopwatch = System.Diagnostics.Stopwatch;

namespace CheeseBoard.Core.Tests.Layouts;

public sealed class AutorouterTests(ITestOutputHelper output)
{
    // A sample on an empty board of the given size, every part quick placed.
    internal static (Project Project, ElementId Layout) QuickPlaced(Project project, BoardSpec board)
    {
        var layout = Layout.Create("Perfboard 1", board);
        var history = new History(project.WithLayout(layout));
        var placements = QuickPlacer.Place(history.Current, layout.Id);
        history.Do(LayoutEdits.SetPlacements(layout.Id, placements));
        return (history.Current, layout.Id);
    }

    private static Project Apply(Project project, ElementId layout, AutorouteResult result)
    {
        var history = new History(project);
        history.Do(LayoutEdits.ReplaceAutoWires(layout, result.Wires));
        return history.Current;
    }

    private static string Problems(BoardAnalysis analysis) =>
        string.Join("; ", analysis.Problems.Where(p => p.Severity == Severity.Error).Select(p => p.Message));

    public static TheoryData<string, int, int> Samples => new()
    {
        { "starter", 20, 14 },
        { "class-a-transistor", 30, 20 },
        { "class-a-tube", 30, 20 },
        { "vibrato", 48, 32 },
    };

    internal static Project Sample(string name) => name switch
    {
        "starter" => SampleProjects.Starter(),
        "class-a-transistor" => SampleProjects.ClassATransistor(),
        "class-a-tube" => SampleProjects.ClassATube(),
        "vibrato" => SampleProjects.Vibrato(),
        _ => throw new ArgumentOutOfRangeException(nameof(name)),
    };

    [Theory]
    [MemberData(nameof(Samples))]
    public void Quick_placed_samples_route_completely_without_errors(string sample, int columns, int rows)
    {
        var (project, layout) = QuickPlaced(Sample(sample), new BoardSpec(columns, rows));
        var placed = BoardAnalysis.Analyze(project, project.FindLayout(layout)!);
        Assert.Empty(placed.Unplaced);
        Assert.DoesNotContain(placed.Problems, p => p.Code is "DRC001" or "DRC002" or "DRC003");

        var clock = Stopwatch.StartNew();
        var result = Autorouter.Route(project, layout, cancellationToken: TestContext.Current.CancellationToken);
        clock.Stop();
        var routed = Apply(project, layout, result);
        var analysis = BoardAnalysis.Analyze(routed, routed.FindLayout(layout)!);

        var traces = result.Wires.OfType<Trace>().Sum(t => t.Length);
        var jumpers = result.Wires.OfType<Jumper>().ToList();
        output.WriteLine(string.Create(CultureInfo.InvariantCulture,
            $"{sample}: {result.RoutedNets.Length} nets routed, {result.FailedNets.Length} failed, {jumpers.Count} jumpers ({jumpers.Sum(j => j.Length):0.#} holes), {traces:0} holes of trace, {result.Attempts} attempts, {clock.ElapsedMilliseconds} ms"));

        Assert.True(result.IsComplete, string.Join(", ", result.FailedNets));
        Assert.All(analysis.Nets, n => Assert.True(n.IsComplete, n.Name));
        Assert.True(analysis.IsDone, Problems(analysis));
        Assert.All(result.Wires, w => Assert.Equal(WireOrigin.Auto, w.Origin));
        Assert.All(result.Wires.SelectMany(w => w.Holes), h => Assert.True(routed.FindLayout(layout)!.Board.Contains(h)));
        // Jumpers never end in a lead's hole or share an end.
        Assert.DoesNotContain(analysis.Problems, p => p.Code is "DRC006" or "DRC007");
    }

    [Fact]
    public void Manual_wires_are_kept_and_joined()
    {
        var (project, layout) = QuickPlaced(SampleProjects.Starter(), new BoardSpec(20, 14));
        var analysis = BoardAnalysis.Analyze(project, project.FindLayout(layout)!);
        // Hand-wire one air wire with a jumper.
        var line = analysis.Ratsnest[0];
        var manual = new Jumper(ElementId.New(), line.A, line.B);
        var history = new History(project);
        history.Do(LayoutEdits.AddWire(layout, manual));

        var result = Autorouter.Route(history.Current, layout, cancellationToken: TestContext.Current.CancellationToken);
        Assert.True(result.IsComplete);
        Assert.DoesNotContain(result.Wires, w => w.Id == manual.Id);
        history.Do(LayoutEdits.ReplaceAutoWires(layout, result.Wires));
        var after = history.Current.FindLayout(layout)!;
        Assert.Contains(manual, after.Wires);
        var done = BoardAnalysis.Analyze(history.Current, after);
        Assert.True(done.IsDone, Problems(done));
    }

    [Fact]
    public void Without_rip_up_earlier_auto_wires_are_kept_and_with_it_they_are_redone()
    {
        var (project, layout) = QuickPlaced(SampleProjects.Starter(), new BoardSpec(20, 14));
        var first = Autorouter.Route(project, layout, cancellationToken: TestContext.Current.CancellationToken);
        var routed = Apply(project, layout, first);

        var again = Autorouter.Route(routed, layout, cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(first.Wires.Select(w => w.Id), again.Wires.Select(w => w.Id));
        Assert.Empty(again.RoutedNets);

        var redone = Autorouter.Route(routed, layout, new AutorouteOptions { RipUpAutoWires = true }, cancellationToken: TestContext.Current.CancellationToken);
        Assert.True(redone.IsComplete);
        Assert.DoesNotContain(redone.Wires, w => first.Wires.Any(f => f.Id == w.Id));
        var done = Apply(routed, layout, redone);
        Assert.True(BoardAnalysis.Analyze(done, done.FindLayout(layout)!).IsDone);
    }

    [Fact]
    public void Routing_only_some_nets_leaves_the_others()
    {
        var (project, layout) = QuickPlaced(SampleProjects.Starter(), new BoardSpec(20, 14));
        var result = Autorouter.Route(project, layout, new AutorouteOptions { Nets = new HashSet<string> { "MID" } }, cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(["MID"], result.RoutedNets);
        var routed = Apply(project, layout, result);
        var analysis = BoardAnalysis.Analyze(routed, routed.FindLayout(layout)!);
        Assert.True(analysis.Nets.Single(n => n.Name == "MID").IsComplete);
        Assert.Contains(analysis.Nets, n => !n.IsRouted);
    }

    [Fact]
    public void Without_jumpers_only_traces_are_made()
    {
        var (project, layout) = QuickPlaced(SampleProjects.ClassATransistor(), new BoardSpec(30, 20));
        var result = Autorouter.Route(project, layout, new AutorouteOptions { AllowJumpers = false }, cancellationToken: TestContext.Current.CancellationToken);
        Assert.All(result.Wires, w => Assert.IsType<Trace>(w));
        Assert.Equal(0, result.Jumpers);
        // Whatever it routed must not short anything.
        var routed = Apply(project, layout, result);
        Assert.DoesNotContain(BoardAnalysis.Analyze(routed, routed.FindLayout(layout)!).Problems, p => p.Code == "DRC009");
    }

    [Theory]
    [InlineData(LayoutKind.Perfboard)]
    [InlineData(LayoutKind.Stripboard)]
    [InlineData(LayoutKind.Breadboard)]
    [InlineData(LayoutKind.Pcb)]
    public void Every_try_is_reported_and_the_last_report_is_the_result(LayoutKind kind)
    {
        var project = SampleProjects.ClassATransistor() with { Layouts = [] };
        var layout = Layout.Create("Board", kind == LayoutKind.Breadboard ? new BoardSpec(63, 18) : new BoardSpec(30, 20), kind);
        project = project.WithLayout(layout);
        project = LayoutEdits.SetPlacements(layout.Id, QuickPlacer.Place(project, layout.Id)).Apply(project);
        var reports = new List<AutorouteProgress>();
        var result = Autorouter.Route(project, layout.Id, progress: new Reports(reports), cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(Enumerable.Range(1, result.Attempts), reports.Select(r => r.Attempt));
        Assert.Equal(result.Wires.Select(w => w.Holes.ToArray()), reports[^1].Wires.Select(w => w.Holes.ToArray()));
        Assert.Equal(result.FailedNets.Length, reports[^1].FailedNets);
    }

    private sealed class Reports(List<AutorouteProgress> to) : IProgress<AutorouteProgress>
    {
        public void Report(AutorouteProgress value) => to.Add(value);
    }

    [Fact]
    public void Jumpers_go_round_parts_where_they_can()
    {
        // Quick placed and cramped, the vibrato needs jumpers.
        var (project, layout) = QuickPlaced(SampleProjects.Vibrato(), new BoardSpec(48, 32));
        int Over(double cost)
        {
            var wires = Autorouter.Route(project, layout, new AutorouteOptions { JumperOverPartCost = cost }, cancellationToken: TestContext.Current.CancellationToken).Wires;
            var bodies = BoardAnalysis.PlacedParts(project, project.FindLayout(layout)!).Select(p => p.Body.Inflate(-0.01)).ToList();
            return wires.OfType<Jumper>().Sum(j => GridPoint.Line(j.A, j.B).Count(h => bodies.Any(b => b.Contains(h))));
        }
        var (careless, careful) = (Over(0), Over(new AutorouteOptions().JumperOverPartCost));
        output.WriteLine($"holes of parts under jumpers: {careless} without the cost, {careful} with it");
        Assert.True(careful < careless);
    }

    [Fact]
    public void A_cancelled_token_stops_routing()
    {
        var (project, layout) = QuickPlaced(SampleProjects.Vibrato(), new BoardSpec(48, 32));
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        var clock = Stopwatch.StartNew();
        Assert.ThrowsAny<OperationCanceledException>(() => Autorouter.Route(project, layout, cancellationToken: cts.Token));
        Assert.True(clock.ElapsedMilliseconds < 1000);
    }

    [Fact]
    public void Same_seed_same_routing()
    {
        var (project, layout) = QuickPlaced(SampleProjects.ClassATransistor(), new BoardSpec(30, 20));
        var a = Autorouter.Route(project, layout, cancellationToken: TestContext.Current.CancellationToken);
        var b = Autorouter.Route(project, layout, cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(a.Wires.Select(Shape), b.Wires.Select(Shape));

        static string Shape(BoardWire w) => w switch
        {
            Trace t => "T" + string.Join(' ', t.Path),
            Jumper j => $"J{j.A}{j.B}",
            _ => "?",
        };
    }

    [Fact]
    public void A_board_without_room_reports_failed_nets_instead_of_shorting()
    {
        // The starter on a board just big enough for its parts and no jumpers.
        var (project, layout) = QuickPlaced(SampleProjects.Starter(), new BoardSpec(9, 6));
        var result = Autorouter.Route(project, layout, new AutorouteOptions { AllowJumpers = false, Attempts = 4 }, cancellationToken: TestContext.Current.CancellationToken);
        var routed = Apply(project, layout, result);
        var analysis = BoardAnalysis.Analyze(routed, routed.FindLayout(layout)!);
        Assert.DoesNotContain(analysis.Problems, p => p.Code is "DRC009" or "DRC005");
        Assert.Equal(analysis.Nets.Where(n => !n.IsRouted).Select(n => n.Name).Order(StringComparer.Ordinal), result.FailedNets.Order(StringComparer.Ordinal));
    }
}
