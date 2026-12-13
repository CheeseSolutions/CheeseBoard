using CheeseBoard.App.Schematic;
using CheeseBoard.Core.Geometry;
using CheeseBoard.Core.Library;

namespace CheeseBoard.App.Tests.Schematic;

public sealed class DocumentViewModelTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("cheeseboard-tests-").FullName;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    [Fact]
    public void Save_and_open_keep_the_schematic_and_clear_the_dirty_mark()
    {
        var doc = new DocumentViewModel("0.0.0-test");
        doc.Editor.BeginPlace(BuiltInParts.Resistor());
        doc.Editor.PointerPressed(Point.Zero, 1000, EditorModifiers.None);
        Assert.EndsWith("•", doc.Title, StringComparison.Ordinal);

        var path = Path.Combine(_dir, "amp.cheeseboard");
        Assert.True(doc.Save(path));
        Assert.Equal("amp", doc.Title);

        var other = new DocumentViewModel("0.0.0-test");
        Assert.True(other.Open(path));
        Assert.Equal("R1", other.Editor.Project.Schematic.Components.Single().Designator);
    }

    [Fact]
    public void Editing_the_value_in_properties_is_one_undo_step()
    {
        var doc = new DocumentViewModel("0.0.0-test");
        doc.Editor.BeginPlace(BuiltInParts.Resistor());
        doc.Editor.PointerPressed(Point.Zero, 1000, EditorModifiers.None);
        doc.Editor.SelectTool(SchematicTool.Select);
        doc.Editor.PointerPressed(Point.Zero, 1000, EditorModifiers.None);
        doc.Editor.PointerReleased(Point.Zero);
        Assert.True(doc.HasSelection);
        doc.SelectedValue = "4";
        doc.SelectedValue = "4k";
        doc.SelectedValue = "4k7";
        Assert.Equal("4k7", doc.Editor.Project.Schematic.Components.Single().Value);
        doc.UndoCommand.Execute(null);
        Assert.Equal("10k", doc.Editor.Project.Schematic.Components.Single().Value);
    }

    [Fact]
    public void A_damaged_file_is_reported_not_thrown()
    {
        var path = Path.Combine(_dir, "bad.cheeseboard");
        File.WriteAllText(path, "nope");
        var doc = new DocumentViewModel("0.0.0-test");
        Assert.False(doc.Open(path));
        Assert.Contains("Could not open", doc.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Searching_parts_filters_by_name_keyword_and_value()
    {
        var doc = new DocumentViewModel("0.0.0-test");
        doc.Library.Search = "12AX7";
        Assert.Equal(["Triode"], doc.Library.Parts.Select(p => p.Name));
        doc.Library.Search = "cap";
        Assert.Equal(2, doc.Library.Parts.Count);
    }
}
