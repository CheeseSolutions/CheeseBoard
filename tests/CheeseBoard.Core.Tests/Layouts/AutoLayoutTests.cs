using System.Globalization;
using CheeseBoard.Core.Checks;
using CheeseBoard.Core.Documents;
using CheeseBoard.Core.Editing;
using CheeseBoard.Core.Geometry;
using CheeseBoard.Core.Layouts;
using CheeseBoard.Core.Tests.Samples;
using Stopwatch = System.Diagnostics.Stopwatch;

namespace CheeseBoard.Core.Tests.Layouts;

public sealed class AutoLayoutTests(ITestOutputHelper output)
{
    private static (Project Project, ElementId Layout) Empty(Project project, BoardSpec board)
    {
        var layout = Layout.Create("Perfboard 1", board);
        return (project.WithLayout(layout), layout.Id);
    }

    private static Project Apply(Project project, ElementId layout, AutoLayoutResult result)
    {
        var history = new History(project);
        history.Do(LayoutEdits.SetPlacements(layout, result.Placements));
        history.Do(LayoutEdits.ReplaceAutoWires(layout, result.Wires));
        return history.Current;
    }

    [Theory]
    [InlineData("starter", 20, 14)]
    [InlineData("class-a-transistor", 30, 20)]
    [InlineData("vibrato", 48, 32)]
    public void Auto_layout_places_everything_and_improves_or_keeps_the_score(string sample, int columns, int rows)
    {
        var (project, layout) = Empty(AutorouterTests.Sample(sample), new BoardSpec(columns, rows));
        var reports = new List<AutoLayoutProgress>();
        var result = AutoLayout.Run(project, layout, new AutoLayoutOptions { Workers = 1, MaxRounds = 6, MovesPerRound = 1500, TimeLimit = TimeSpan.FromSeconds(2) },
            new SyncProgress<AutoLayoutProgress>(reports.Add), TestContext.Current.CancellationToken);
        output.WriteLine(string.Create(CultureInfo.InvariantCulture,
            $"{sample}: {result.InitialScore} ({result.InitialScore.Total:0}) -> {result.Score} ({result.Score.Total:0}), {result.Rounds} rounds, {result.Elapsed.TotalMilliseconds:0} ms"));

        Assert.True(result.Score.Total <= result.InitialScore.Total);
        Assert.NotEmpty(reports);
        Assert.True(reports[0].Improved);
        var done = Apply(project, layout, result);
        var analysis = BoardAnalysis.Analyze(done, done.FindLayout(layout)!);
        Assert.Empty(analysis.Unplaced);
        Assert.Equal(result.Score.UnroutedNets, analysis.Nets.Count(n => !n.IsComplete));
        Assert.DoesNotContain(analysis.Problems, p => p.Code is "DRC001" or "DRC002" or "DRC003" or "DRC005" or "DRC009");
        if (result.Score.UnroutedNets == 0) Assert.True(analysis.IsDone, string.Join("; ", analysis.Problems.Where(p => p.Severity == Severity.Error).Select(p => p.Message)));
        // The result's layout is the input with the result applied.
        Assert.Equal(done.FindLayout(layout)!.Parts.Select(p => p.Placement), result.Layout.Parts.Select(p => p.Placement));
    }

    [Fact]
    public void One_worker_and_a_round_limit_are_reproducible()
    {
        var (project, layout) = Empty(SampleProjects.ClassATransistor(), new BoardSpec(30, 20));
        var options = new AutoLayoutOptions { Workers = 1, MaxRounds = 3, MovesPerRound = 800, TimeLimit = TimeSpan.FromSeconds(30) };
        var a = AutoLayout.Run(project, layout, options, cancellationToken: TestContext.Current.CancellationToken);
        var b = AutoLayout.Run(project, layout, options, cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(a.Score, b.Score);
        Assert.Equal(a.Placements.OrderBy(kv => kv.Key.Value), b.Placements.OrderBy(kv => kv.Key.Value));
    }

    [Fact]
    public void Locked_parts_and_parts_with_manual_wires_stay_put()
    {
        var (project, layout) = AutorouterTests.QuickPlaced(SampleProjects.Starter(), new BoardSpec(20, 14));
        var l = project.FindLayout(layout)!;
        var r1 = project.Schematic.Components.Single(c => c.Designator == "R1").Id;
        var d1 = project.Schematic.Components.Single(c => c.Designator == "D1").Id;
        var d1Pad = BoardAnalysis.PlacedParts(project, l).Single(p => p.Component.Id == d1).Pads.First().Hole;
        var history = new History(project);
        history.Do(LayoutEdits.SetLocked(layout, [r1], true));
        var stub = new Trace(ElementId.New(), [d1Pad, d1Pad + new GridPoint(0, d1Pad.Y > 0 ? -1 : 1)]);
        history.Do(LayoutEdits.AddWire(layout, stub));

        var result = AutoLayout.Run(history.Current, layout, new AutoLayoutOptions { Workers = 1, MaxRounds = 4, MovesPerRound = 800 }, cancellationToken: TestContext.Current.CancellationToken);
        Assert.False(result.Placements.ContainsKey(r1));
        Assert.False(result.Placements.ContainsKey(d1));
        Assert.Equal(l.Find(r1)!.Placement, result.Layout.Find(r1)!.Placement);
        Assert.Equal(l.Find(d1)!.Placement, result.Layout.Find(d1)!.Placement);
        Assert.Contains(stub, result.Layout.Wires);
        Assert.DoesNotContain(result.Wires, w => w.Id == stub.Id);
    }

    [Fact]
    public void Cancelling_returns_promptly_with_the_best_so_far()
    {
        var (project, layout) = Empty(SampleProjects.Vibrato(), new BoardSpec(48, 32));
        using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(300));
        // From the cancel itself: on a busy machine its timer can fire seconds late.
        var clock = new Stopwatch();
        using var _ = cts.Token.Register(clock.Start);
        var result = AutoLayout.Run(project, layout, new AutoLayoutOptions { Workers = 2, TimeLimit = TimeSpan.FromMinutes(5) }, cancellationToken: cts.Token);
        clock.Stop();
        Assert.True(cts.IsCancellationRequested);
        output.WriteLine($"stopped {clock.ElapsedMilliseconds} ms after the cancel, {result.Rounds} rounds");
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(3), $"took {clock.ElapsedMilliseconds} ms");
        Assert.True(result.Score.Total <= result.InitialScore.Total);
        Assert.NotEmpty(result.Placements);
    }

    // Progress<T> posts to the thread pool; tests want the reports in order, at once.
    private sealed class SyncProgress<T>(Action<T> report) : IProgress<T>
    {
        public void Report(T value) => report(value);
    }

    [Fact]
    public void The_vibrato_fits_a_70_by_90_mm_board()
    {
        // 30×24 holes; before moves that join a lead to its net, it needed 48×32.
        var (project, layout) = Empty(AutorouterTests.Sample("vibrato"), new BoardSpec(30, 24));
        var result = AutoLayout.Run(project, layout, new AutoLayoutOptions { Workers = 1, MaxRounds = 20, TimeLimit = TimeSpan.FromMinutes(5) },
            cancellationToken: TestContext.Current.CancellationToken);
        var quality = LayoutQuality.Measure(project, result.Layout);
        output.WriteLine(quality.Summary);
        Assert.Equal((0, 0), (quality.Unplaced, quality.UnroutedNets));
        Assert.InRange(quality.Wires, 0, 4);
    }
}
