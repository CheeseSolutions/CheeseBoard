using System.Collections.Immutable;
using CheeseBoard.App.Schematic;
using CheeseBoard.Core.Documents;
using CheeseBoard.Core.Editing;
using CheeseBoard.Core.Values;

namespace CheeseBoard.App.Tests.Schematic;

public sealed class AnalysisViewModelTests
{
    private static async Task Until(AnalysisViewModel analysis, Func<bool> condition)
    {
        var deadline = DateTime.UtcNow.AddSeconds(30);
        while (!condition())
        {
            Assert.True(DateTime.UtcNow < deadline, analysis.Summary);
            analysis.Refresh();
            await Task.Delay(10, TestContext.Current.CancellationToken);
        }
    }

    [Fact]
    public async Task Follows_the_circuit_and_the_knobs_while_open()
    {
        var editor = new SchematicEditor(Example.All.Single(e => e.File == "tremolo.cheeseboard").Load());
        var positions = ImmutableDictionary<ComponentId, double>.Empty;
        using var analysis = new AnalysisViewModel(editor, () => positions, () => ImmutableDictionary<ComponentId, SignalSpec>.Empty);
        analysis.Refresh();
        Assert.Empty(analysis.Chart.Curves);

        analysis.IsOpen = true;
        await Until(analysis, () => analysis.Chart.Curves.Length == 1 && !analysis.IsBusy);
        Assert.Equal("OUT", analysis.Net);
        Assert.Contains("dB", analysis.Summary, StringComparison.Ordinal);
        Assert.NotNull(analysis.Chart.Phase);

        // Turning VOL down lowers the curve.
        var before = analysis.Chart.Curves[0].Y.Max();
        positions = positions.Add(editor.Project.Schematic.FindByDesignator("VOL")!.Id, 0.2);
        await Until(analysis, () => analysis.Chart.Curves[0].Y.Max() < before - 6);

        analysis.Vary = analysis.Variables.Single(v => v.Label.StartsWith("C3", StringComparison.Ordinal));
        await Until(analysis, () => analysis.Legend.Length == 5);
        Assert.Null(analysis.Chart.Phase);

        analysis.Analysis = analysis.Choices[2];
        await Until(analysis, () => analysis.Rows.Any(r => r.Name == "Q1"));
    }

    [Fact]
    public async Task Says_what_is_missing()
    {
        var editor = new SchematicEditor(Project.Empty);
        using var analysis = new AnalysisViewModel(editor, () => ImmutableDictionary<ComponentId, double>.Empty, () => ImmutableDictionary<ComponentId, SignalSpec>.Empty) { IsOpen = true };
        await Until(analysis, () => analysis.Summary.Contains("signal source", StringComparison.Ordinal));
        analysis.Analysis = analysis.Choices[2];
        await Until(analysis, () => analysis.Summary.Contains("ground", StringComparison.Ordinal));
    }
}
