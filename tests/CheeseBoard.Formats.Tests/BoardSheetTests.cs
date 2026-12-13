using System.Xml.Linq;
using CheeseBoard.Core.Layouts;

namespace CheeseBoard.Formats.Tests;

/// <summary>The printable build sheet: well-formed SVG at 1:1 with both sides, and warnings for unfinished boards.</summary>
public sealed class BoardSheetTests
{
    [Theory]
    [InlineData("starter.cheeseboard")]
    [InlineData("class-a-transistor.cheeseboard")]
    [InlineData("class-a-tube.cheeseboard")]
    [InlineData("vibrato.cheeseboard")]
    public void A_finished_sample_prints_without_warnings(string file)
    {
        var project = Samples.Load(file);
        var layout = project.Layouts.Single();
        var result = new BoardSheetExporter(layout.Id).Export(project);
        Assert.Empty(result.Warnings);
        var svg = XElement.Parse(result.Text);
        var width = double.Parse(svg.Attribute("width")!.Value.TrimEnd('m'), System.Globalization.CultureInfo.InvariantCulture);
        var pitch = layout.Board.Pitch / 1e6;
        // Two board images side by side, at actual size: wider than both boards.
        Assert.True(width > 2 * layout.Board.Columns * pitch, $"{width} mm");
        Assert.EndsWith("mm", svg.Attribute("width")!.Value, StringComparison.Ordinal);
        var texts = svg.Descendants().Where(e => e.Name.LocalName == "text").Select(e => e.Value).ToList();
        Assert.Contains("Component side", texts);
        Assert.Contains("Solder side (seen from below)", texts);
        foreach (var c in project.Schematic.Components) Assert.Contains(texts, t => t.StartsWith(c.Designator, StringComparison.Ordinal));
    }

    [Fact]
    public void An_unfinished_board_warns()
    {
        var project = Samples.Load("starter.cheeseboard");
        var layout = Layout.Create("Empty");
        project = project.WithLayout(layout);
        var result = new BoardSheetExporter(layout.Id).Export(project);
        Assert.Contains(result.Warnings, w => w.Contains("not on the board", StringComparison.Ordinal));
        Assert.NotNull(XElement.Parse(result.Text));
    }
}
