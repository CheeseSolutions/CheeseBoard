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
        Assert.Equal(["Triode", "Dual triode"], doc.Library.Parts.Select(p => p.Name));
        doc.Library.Search = "cap";
        Assert.Equal(2, doc.Library.Parts.Count);
    }

    [Theory]
    [InlineData(SaveChoice.Discard, true, true)]
    [InlineData(SaveChoice.Cancel, false, true)]
    [InlineData(SaveChoice.Save, true, false)]
    public async Task Unsaved_changes_are_asked_about(SaveChoice choice, bool proceeds, bool stillDirty)
    {
        var doc = new DocumentViewModel("0.0.0-test") { AskSaveChanges = _ => Task.FromResult(choice) };
        doc.PickSavePath = _ => Task.FromResult<string?>(Path.Combine(_dir, "saved.cheeseboard"));
        doc.Editor.BeginPlace(BuiltInParts.Resistor());
        doc.Editor.PointerPressed(Point.Zero, 1000, EditorModifiers.None);
        Assert.Equal(proceeds, await doc.ConfirmDiscardAsync());
        Assert.Equal(stillDirty, doc.Editor.History.IsDirty);
    }

    [Fact]
    public async Task A_clean_document_is_never_asked_about()
    {
        var asked = false;
        var doc = new DocumentViewModel("0.0.0-test") { AskSaveChanges = _ => { asked = true; return Task.FromResult(SaveChoice.Cancel); } };
        Assert.True(await doc.ConfirmDiscardAsync());
        Assert.False(asked);
    }

    [Fact]
    public void A_supply_is_renamed_in_properties()
    {
        var doc = new DocumentViewModel("0.0.0-test");
        doc.SupplyCommand.Execute("+9V");
        doc.Editor.PointerPressed(Point.Zero, 1000, EditorModifiers.None);
        doc.Editor.SelectTool(SchematicTool.Select);
        doc.Editor.PointerPressed(Point.Zero, 1000, EditorModifiers.None);
        doc.Editor.PointerReleased(Point.Zero);
        Assert.True(doc.HasNetSelection);
        Assert.Equal("Supply", doc.SelectedNetKind);
        doc.SelectedNetName = "+1";
        doc.SelectedNetName = "+15V";
        Assert.Equal("+15V", doc.Editor.Project.Schematic.Ports.Single().Net);
        doc.Editor.Undo();
        Assert.Equal("+9V", doc.Editor.Project.Schematic.Ports.Single().Net);
    }

    [Fact]
    public async Task An_example_opens_as_an_unsaved_copy()
    {
        var doc = new DocumentViewModel("0.0.0-test");
        await doc.OpenExampleCommand.ExecuteAsync(doc.Examples[1]);
        Assert.Null(doc.FilePath);
        Assert.Equal("Class-A transistor stage", doc.Title);
        Assert.NotEmpty(doc.Editor.Project.Schematic.Components);
    }

    [Fact]
    public async Task Exports_write_the_file_and_report_warnings()
    {
        var doc = new DocumentViewModel("0.0.0-test");
        await doc.OpenExampleCommand.ExecuteAsync(doc.Examples[2]);
        var path = Path.Combine(_dir, "tube.cir");
        doc.PickExportPath = (_, _) => Task.FromResult<string?>(path);
        await doc.ExportCommand.ExecuteAsync(doc.SpiceExporter);
        Assert.Contains(".subckt 12AX7", File.ReadAllText(path), StringComparison.Ordinal);
        Assert.StartsWith("Exported the SPICE netlist", doc.Message, StringComparison.Ordinal);

        doc.Editor.Load(CheeseBoard.Core.Documents.Project.Empty);
        Assert.True(doc.Export(doc.SpiceExporter, path));
        Assert.Contains("warning", doc.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Problems_follow_the_document_and_a_click_selects_the_culprit()
    {
        var doc = new DocumentViewModel("0.0.0-test");
        await doc.OpenExampleCommand.ExecuteAsync(doc.Examples[0]);
        Assert.Equal("No problems", doc.ProblemSummary);
        Assert.True(doc.NoProblems);

        var changed = new List<string?>();
        doc.PropertyChanged += (_, e) => changed.Add(e.PropertyName);
        doc.Editor.BeginPlace(CheeseBoard.Core.Library.BuiltInParts.Resistor());
        doc.Editor.PointerPressed(new(CheeseBoard.Core.Geometry.Units.FromMm(200), 0), 0, EditorModifiers.None);
        Assert.Contains(nameof(DocumentViewModel.ProblemSummary), changed);
        Assert.Equal("2 warnings", doc.ProblemSummary);
        Assert.True(doc.WorstIsWarning);

        doc.ProblemsOpen = true;
        Assert.True(doc.Editor.ShowDiagnostics);
        var problem = doc.Problems[0];
        doc.ShowProblemCommand.Execute(problem);
        Assert.Equal(problem.Diagnostic.Components, [.. doc.Editor.Selection.Components]);
        Assert.Equal(SchematicTool.Select, doc.Editor.Tool);
    }

    [Fact]
    public void The_signal_generator_fields_rewrite_the_sources_value()
    {
        var doc = new DocumentViewModel("0.0.0-test");
        doc.Editor.BeginPlace(BuiltInParts.SignalSource());
        doc.Editor.PointerPressed(Point.Zero, 1000, EditorModifiers.None);
        doc.Editor.SelectTool(SchematicTool.Select);
        doc.Editor.PointerPressed(Point.Zero, 1000, EditorModifiers.None);
        doc.Editor.PointerReleased(Point.Zero);
        Assert.True(doc.IsSignalSelected);
        doc.SelectedValue = "sine 100mV 1kHz";

        doc.SignalFrequency = "440 Hz";
        Assert.Equal("sine 100mV 440Hz", doc.SelectedValue);
        doc.SignalWaveform = CheeseBoard.Core.Values.Waveform.Square;
        doc.SignalAmplitude = "1.5";
        doc.SignalOffset = "4.5 V";
        Assert.Equal("square 1.5V 440Hz offset 4.5V", doc.SelectedValue);
        Assert.Equal("1.5 V", doc.SignalAmplitude);
        // Nonsense is ignored rather than written.
        doc.SignalFrequency = "fast";
        Assert.Equal("square 1.5V 440Hz offset 4.5V", doc.SelectedValue);
        doc.SignalWaveform = CheeseBoard.Core.Values.Waveform.Dc;
        Assert.False(doc.IsPeriodicSignal);
    }
}
