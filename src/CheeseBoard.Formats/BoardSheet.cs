using System.Collections.Immutable;
using CheeseBoard.Core.Checks;
using CheeseBoard.Core.Documents;
using CheeseBoard.Core.Layouts;

namespace CheeseBoard.Formats;

/// <summary>
/// A layout's printable build sheet (<see cref="BoardPrint"/>): both sides at 1:1 as SVG. Warns when the board is not
/// finished, since a sheet of a half-routed board is easy to build by mistake.
/// </summary>
public sealed class BoardSheetExporter(ElementId layout) : IExporter
{
    public string Id => "board";

    public string Name => "Board sheet (SVG, 1:1)";

    public string Extension => ".svg";

    public ExportResult Export(Project project)
    {
        var target = project.FindLayout(layout) ?? throw new ArgumentException("The project has no such layout.", nameof(project));
        var analysis = BoardAnalysis.Analyze(project, target);
        List<string> warnings = [];
        if (!analysis.Unplaced.IsEmpty) warnings.Add($"{analysis.Unplaced.Length} part(s) are not on the board");
        var unrouted = analysis.Nets.Count(n => !n.IsComplete);
        if (unrouted > 0) warnings.Add($"{unrouted} net(s) are not wired");
        var errors = analysis.Problems.Count(p => p.Severity == Severity.Error && p.Code is not "DRC011");
        if (errors > 0) warnings.Add($"{errors} design rule error(s)");
        return new(BoardPrint.Svg(project, target), [.. warnings]);
    }
}
