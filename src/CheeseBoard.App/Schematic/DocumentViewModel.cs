using System.Collections.Immutable;
using CheeseBoard.App.Scripts;
using CheeseBoard.Core.Checks;
using CheeseBoard.Core.Documents;
using CheeseBoard.Core.Editing;
using CheeseBoard.Core.Library;
using CheeseBoard.Core.Persistence;
using CheeseBoard.Core.Values;
using CheeseBoard.Formats;
using CheeseBoard.Scripting;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace CheeseBoard.App.Schematic;

/// <summary>
/// The open document: the schematic editor, its file, and the properties of the selected component. The window supplies
/// the file dialogs (<see cref="PickOpenPath"/>, <see cref="PickSavePath"/>).
/// </summary>
public sealed partial class DocumentViewModel : ObservableObject
{
    private readonly string _appVersion;

    /// <param name="appVersion">The app's version, for the files it writes.</param>
    /// <param name="library">Where the user's own parts are kept; null for nowhere (tests).</param>
    /// <param name="snippets">Where the user's snippets are kept; null for nowhere (tests).</param>
    /// <param name="macros">Where the user's macros are kept; null for nowhere (tests).</param>
    /// <param name="trust">Which scripts may run; null for only those of the app and this session.</param>
    public DocumentViewModel(string appVersion, UserLibraryFile? library = null, SnippetFolder? snippets = null, MacroFolder? macros = null, ScriptTrust? trust = null)
    {
        _appVersion = appVersion;
        Editor = new SchematicEditor(Project.Empty);
        Library = new PartLibraryViewModel(BuiltInParts.All, library, () => Editor.Project);
        Library.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(PartLibraryViewModel.Message) && Library.Message is { } message) Message = message;
        };
        Message = Library.Message;
        Snippets = new SnippetsViewModel(Editor, snippets, appVersion);
        Snippets.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(SnippetsViewModel.Message) && Snippets.Message is { } message) Message = message;
        };
        Simulation = new SimulationViewModel(Editor);
        trust ??= new ScriptTrust();
        ScriptHost.Install(trust.IsTrusted);
        Scripts = new ScriptsViewModel(Editor, Library, macros, trust);
        Scripts.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(ScriptsViewModel.Message) && Scripts.Message is { } message) Message = message;
        };
        Scripts.Trusted += () =>
        {
            if (Simulation.IsRunning) Simulation.RestartCommand.Execute(null);
        };
        Listen = new ListenViewModel(Editor, () => Simulation.Positions, () => Simulation.SignalSettings);
        Analysis = new AnalysisViewModel(Editor, () => Simulation.Positions, () => Simulation.SignalSettings);
        Listen.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(ListenViewModel.Message) && Listen.Message is { } message) Message = message;
        };
        Layouts = new CheeseBoard.App.Layouts.LayoutsViewModel(Editor);
        Layouts.MyFootprints = () => Library.Mine.Footprints;
        Layouts.DocumentName = () => FilePath is null ? DisplayName(Editor.Project) : Path.GetFileNameWithoutExtension(FilePath);
        // What the board's automatic steps and exports did, and why a simulation stopped, go to the status bar.
        Simulation.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(SimulationViewModel.Error) && Simulation.Error is { } error) Message = $"The simulation stopped: {error}";
            if (e.PropertyName == nameof(SimulationViewModel.Warning) && Simulation.Warning is { } warning) Message = warning;
        };
        Layouts.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(CheeseBoard.App.Layouts.LayoutsViewModel.AutoStatus) && Layouts.AutoStatus.Length > 0) Message = Layouts.AutoStatus;
            // What was said of one board does not go for the next.
            if (e.PropertyName == nameof(CheeseBoard.App.Layouts.LayoutsViewModel.Selected)) Message = null;
            if (e.PropertyName is nameof(CheeseBoard.App.Layouts.LayoutsViewModel.Selected) or nameof(CheeseBoard.App.Layouts.LayoutsViewModel.EditorHint))
            {
                NotifyProblems();
                OnPropertyChanged(nameof(Hint));
            }
        };
        Editor.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(SchematicEditor.Project) or nameof(SchematicEditor.SelectedComponent) or nameof(SchematicEditor.SelectedNet) or nameof(SchematicEditor.Hint))
            {
                OnPropertyChanged(nameof(HasNetSelection));
                OnPropertyChanged(nameof(HasNoSelection));
                OnPropertyChanged(nameof(SelectedNetName));
                OnPropertyChanged(nameof(SelectedNetKind));
                OnPropertyChanged(nameof(Title));
                OnPropertyChanged(nameof(HasSelection));
                OnPropertyChanged(nameof(SelectedDesignator));
                OnPropertyChanged(nameof(SelectedValue));
                OnPropertyChanged(nameof(SelectedPartName));
                OnPropertyChanged(nameof(IsSignalSelected));
                OnPropertyChanged(nameof(IsTransistorSelected));
                OnPropertyChanged(nameof(LeadOrders));
                OnPropertyChanged(nameof(SelectedLeads));
                OnPropertyChanged(nameof(IsPotSelected));
                OnPropertyChanged(nameof(SelectedTaper));
                OnPropertyChanged(nameof(SignalWaveform));
                OnPropertyChanged(nameof(SignalAmplitude));
                OnPropertyChanged(nameof(SignalFrequency));
                OnPropertyChanged(nameof(SignalOffset));
                OnPropertyChanged(nameof(IsPeriodicSignal));
                OnPropertyChanged(nameof(Hint));
                if (e.PropertyName == nameof(SchematicEditor.Project))
                {
                    NotifyProblems();
                    Library.ProjectChanged();
                }
                UndoCommand.NotifyCanExecuteChanged();
                RedoCommand.NotifyCanExecuteChanged();
            }
        };
    }

    public SchematicEditor Editor { get; }

    /// <summary>The document's tabs: the schematic and its board layouts.</summary>
    public CheeseBoard.App.Layouts.LayoutsViewModel Layouts { get; }

    /// <summary>The status bar's hint: the schematic editor's, or the open layout's.</summary>
    public string Hint => Layouts.IsLayout ? Layouts.EditorHint : Editor.Hint;

    private void NotifyProblems()
    {
        OnPropertyChanged(nameof(Problems));
        OnPropertyChanged(nameof(ProblemSummary));
        OnPropertyChanged(nameof(WorstIsError));
        OnPropertyChanged(nameof(WorstIsWarning));
        OnPropertyChanged(nameof(NoProblems));
    }

    public PartLibraryViewModel Library { get; }

    public SnippetsViewModel Snippets { get; }

    /// <summary>Macros, parts made by scripts, and which scripts may run.</summary>
    public ScriptsViewModel Scripts { get; }

    /// <summary>The live simulation: run, pause, speed, the controls.</summary>
    public SimulationViewModel Simulation { get; }

    /// <summary>Listening to a net: render, play, save as a WAV.</summary>
    public ListenViewModel Listen { get; }

    /// <summary>The Analysis panel: frequency response, sweep, the circuit at rest.</summary>
    public AnalysisViewModel Analysis { get; }

    /// <summary>The recent files list (in the settings in the app).</summary>
    public RecentFiles Recent { get; init; } = RecentFiles.InMemory();

    /// <summary>Where unsaved changes are autosaved; null for none (tests).</summary>
    public Autosave? Autosave { get; init; }

    private Project? _autosaved;

    /// <summary>
    /// Called now and then: writes unsaved changes to the autosave if they changed since the last time, or removes the
    /// autosave when there is nothing unsaved.
    /// </summary>
    public void AutosaveTick()
    {
        if (Autosave is null) return;
        try
        {
            if (!Editor.History.IsDirty)
            {
                if (Autosave.HasCopy) Autosave.Clear();
                _autosaved = null;
            }
            else if (!ReferenceEquals(_autosaved, Editor.Project))
            {
                Autosave.Write(Editor.Project with { Name = DisplayName(Editor.Project) }, FilePath, _appVersion);
                _autosaved = Editor.Project;
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Message = $"Could not autosave: {e.Message}";
        }
    }

    // A new document replaced the old one: its autosave is no longer wanted.
    private void Loaded()
    {
        _autosaved = null;
        try
        {
            Autosave?.Clear();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Left behind; the next start offers it, which is harmless.
        }
    }

    /// <summary>Loads a crashed session's autosave as an unsaved document (saving goes back to its file, if it had one).</summary>
    public bool Recover(Recovery recovery)
    {
        try
        {
            Editor.Load(recovery.Load());
            Editor.History.MarkUnsaved();
            FilePath = recovery.Info.OriginalPath;
            recovery.Delete();
            _autosaved = null;
            AutosaveTick();
            Message = $"Recovered {recovery.Info.Name}: save it to keep it";
            OnPropertyChanged(nameof(Title));
            return true;
        }
        catch (Exception e) when (e is ProjectFileException or IOException or UnauthorizedAccessException)
        {
            Message = $"Could not recover {recovery.Info.Name}: {e.Message}";
            return false;
        }
    }

    /// <summary>Opens a file from the recent list; one that is gone is dropped from it.</summary>
    [RelayCommand]
    private async Task OpenRecentAsync(string path)
    {
        if (!await ConfirmDiscardAsync()) return;
        if (!File.Exists(path))
        {
            Recent.Remove(path);
            Message = $"{Path.GetFileName(path)} is no longer there; removed it from the recent files";
            return;
        }
        Open(path);
    }

    /// <summary>Opens a file that was dropped on the window, after asking about unsaved changes.</summary>
    [RelayCommand]
    private async Task OpenFileAsync(string path)
    {
        if (await ConfirmDiscardAsync()) Open(path);
    }

    /// <summary>Asks for a file to open; null if cancelled.</summary>
    public Func<Task<string?>>? PickOpenPath { get; set; }

    /// <summary>Asks for a file to save to (with a suggested name); null if cancelled.</summary>
    public Func<string, Task<string?>>? PickSavePath { get; set; }

    /// <summary>Asks for a file to export to (suggested name, the exporter); null if cancelled.</summary>
    public Func<string, IExporter, Task<string?>>? PickExportPath { get; set; }

    /// <summary>Asks what to do with unsaved changes (the document name is given); without it, changes are discarded.</summary>
    public Func<string, Task<SaveChoice>>? AskSaveChanges { get; set; }

    /// <summary>
    /// Before the document goes away (New, Open, closing the window): if it has unsaved changes, asks to save them.
    /// Returns false if the user cancelled or saving failed.
    /// </summary>
    public async Task<bool> ConfirmDiscardAsync()
    {
        if (!Editor.History.IsDirty || AskSaveChanges is null) return true;
        var name = FilePath is null ? DisplayName(Editor.Project) : Path.GetFileName(FilePath);
        return await AskSaveChanges(name) switch
        {
            SaveChoice.Save => await SaveInteractiveAsync(),
            SaveChoice.Discard => true,
            _ => false,
        };
    }

    /// <summary>The file the document was last opened from or saved to, or null.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Title))]
    public partial string? FilePath { get; private set; }

    /// <summary>Whether the Problems panel is open (and the canvas marks them).</summary>
    [ObservableProperty]
    public partial bool ProblemsOpen { get; set; }

    partial void OnProblemsOpenChanged(bool value) => Editor.ShowDiagnostics = value;

    /// <summary>The electrical rules check, live: most severe first.</summary>
    public ImmutableArray<ProblemItem> Problems => [.. Diagnostics.Select(d => new ProblemItem(d))];

    // The schematic's electrical rules check, or the open layout's design rules check.
    private ImmutableArray<Diagnostic> Diagnostics => Layouts.Editor is { } layout
        ? layout.Analysis?.Problems ?? []
        : Editor.Diagnostics;

    /// <summary>"No problems", "1 error, 2 warnings", for the status bar and the panel's header.</summary>
    public string ProblemSummary
    {
        get
        {
            var d = Diagnostics;
            var errors = d.Count(x => x.Severity == Severity.Error);
            var warnings = d.Count(x => x.Severity == Severity.Warning);
            var notes = d.Length - errors - warnings;
            if (d.IsEmpty) return "No problems";
            List<string> parts = [];
            if (errors > 0) parts.Add(Plural(errors, "error"));
            if (warnings > 0) parts.Add(Plural(warnings, "warning"));
            if (notes > 0) parts.Add(Plural(notes, "note"));
            return string.Join(", ", parts);
        }
    }

    /// <summary>The worst problem's severity, for the status bar's dot.</summary>
    public bool WorstIsError => Diagnostics is [{ Severity: Severity.Error }, ..];

    public bool WorstIsWarning => Diagnostics is [{ Severity: Severity.Warning }, ..];

    public bool NoProblems => Diagnostics.IsEmpty;

    private static string Plural(int n, string what) => n == 1 ? $"1 {what}" : $"{n} {what}s";

    /// <summary>Selects what a problem is about and shows it on the canvas.</summary>
    [RelayCommand]
    private void ShowProblem(ProblemItem? item)
    {
        if (item is null) return;
        if (Layouts.Editor is { } layout) layout.Reveal(item.Diagnostic);
        else Editor.Reveal(item.Diagnostic);
    }

    [RelayCommand]
    private void ToggleProblems() => ProblemsOpen = !ProblemsOpen;

    /// <summary>A message for the status bar (errors, "Saved").</summary>
    [ObservableProperty]
    public partial string? Message { get; private set; }

    /// <summary>The document name with a dirty mark.</summary>
    public string Title => (FilePath is null ? DisplayName(Editor.Project) : Path.GetFileNameWithoutExtension(FilePath)) + (Editor.History.IsDirty ? " •" : "");

    private static string DisplayName(Project project) => project.Name.Trim().Length > 0 ? project.Name : "Untitled";

    /// <summary>The sample circuits for the Examples menu.</summary>
    public IReadOnlyList<Example> Examples { get; } = Example.All;

    /// <summary>Opens a sample circuit as a new, unsaved document (saving asks where).</summary>
    [RelayCommand]
    private async Task OpenExampleAsync(Example example)
    {
        if (!await ConfirmDiscardAsync()) return;
        try
        {
            Editor.Load(example.Load() with { Name = example.Title });
            Loaded();
            FilePath = null;
            Message = $"Opened the example {example.Title}: Save keeps a copy of your changes";
            OnPropertyChanged(nameof(Title));
        }
        catch (Exception e) when (e is ProjectFileException or IOException)
        {
            Message = $"Could not open the example {example.Title}: {e.Message}";
        }
    }

    /// <summary>The exporters for the Export group, by id.</summary>
    public IExporter SpiceExporter { get; } = Exporters.Find("spice")!;

    public IExporter KiCadExporter { get; } = Exporters.Find("kicad")!;

    public IExporter BomExporter { get; } = Exporters.Find("bom")!;

    /// <summary>Exports the schematic to a file the user picks; warnings go to <see cref="Message"/>.</summary>
    [RelayCommand]
    private async Task ExportAsync(IExporter exporter)
    {
        var name = FilePath is null ? DisplayName(Editor.Project) : Path.GetFileNameWithoutExtension(FilePath);
        if (PickExportPath is null || await PickExportPath(name, exporter) is not { } path) return;
        Export(exporter, path);
    }

    /// <summary>Exports to a path, reporting the result (and the first warning) in <see cref="Message"/>.</summary>
    public bool Export(IExporter exporter, string path)
    {
        try
        {
            var result = exporter.Export(Editor.Project with { Name = DisplayName(Editor.Project) });
            File.WriteAllText(path, result.Text);
            Message = result.Warnings.Length switch
            {
                0 => $"Exported the {exporter.Name} to {Path.GetFileName(path)}",
                1 => $"Exported the {exporter.Name} to {Path.GetFileName(path)}, with a warning: {result.Warnings[0]}",
                var n => $"Exported the {exporter.Name} to {Path.GetFileName(path)}, with {n} warnings; the first: {result.Warnings[0]}",
            };
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Message = $"Could not export to {Path.GetFileName(path)}: {e.Message}";
            return false;
        }
    }

    /// <summary>Puts a supply port with this net name (+9V, +250V, ...) on the cursor.</summary>
    [RelayCommand]
    private void Supply(string name)
    {
        if (name.Trim().Length == 0) return;
        Editor.PowerName = name.Trim();
        Editor.SelectTool(SchematicTool.Power);
    }

    /// <summary>Puts a net label with this name on the cursor.</summary>
    [RelayCommand]
    private void NetLabel(string name)
    {
        if (name.Trim().Length == 0) return;
        Editor.LabelName = name.Trim();
        Editor.SelectTool(SchematicTool.Label);
    }

    /// <summary>The supply nets the Supply menu offers.</summary>
    public IReadOnlyList<string> SupplyPresets { get; } = ["+9V", "+12V", "+18V", "+5V", "-9V", "+250V"];

    /// <summary>The label names the Label menu offers.</summary>
    public IReadOnlyList<string> LabelPresets { get; } = ["IN", "OUT", "LFO", "VREF"];

    /// <summary>Puts a part from the parts panel on the place tool.</summary>
    [RelayCommand]
    private void Place(Part part) => Editor.BeginPlace(part);

    [RelayCommand]
    private void Tool(SchematicTool tool) => Editor.SelectTool(tool);

    [RelayCommand(CanExecute = nameof(CanUndo))]
    private void Undo() => Editor.Undo();

    private bool CanUndo() => Editor.History.CanUndo;

    [RelayCommand(CanExecute = nameof(CanRedo))]
    private void Redo() => Editor.Redo();

    private bool CanRedo() => Editor.History.CanRedo;

    [RelayCommand]
    private void Rotate() => Editor.RotateOrMirror(mirror: false);

    [RelayCommand]
    private void Mirror() => Editor.RotateOrMirror(mirror: true);

    [RelayCommand]
    private void Delete() => Editor.DeleteSelection();

    [RelayCommand]
    private async Task NewAsync()
    {
        if (!await ConfirmDiscardAsync()) return;
        Editor.Load(Project.Empty);
        Loaded();
        FilePath = null;
        Message = null;
        OnPropertyChanged(nameof(Title));
    }

    [RelayCommand]
    private async Task OpenAsync()
    {
        if (PickOpenPath is null || !await ConfirmDiscardAsync() || await PickOpenPath() is not { } path) return;
        Open(path);
    }

    /// <summary>Shows what there is to know about an import (title, the notes).</summary>
    public Func<string, IReadOnlyList<string>, Task>? ShowNotes { get; set; }

    /// <summary>
    /// Opens a project file, or another program's circuit as a new, unsaved project; reports a failure in
    /// <see cref="Message"/>.
    /// </summary>
    public bool Open(string path)
    {
        if (SchematicImports.Handles(path)) return Import(path);
        try
        {
            Editor.Load(ProjectFile.Load(path));
            Loaded();
            OnPropertyChanged(nameof(Title));
            FilePath = path;
            Recent.Add(path);
            Message = $"Opened {Path.GetFileName(path)}";
            return true;
        }
        catch (Exception e) when (e is ProjectFileException or IOException or UnauthorizedAccessException)
        {
            Message = $"Could not open {Path.GetFileName(path)}: {e.Message}";
            return false;
        }
    }

    private bool Import(string path)
    {
        var file = Path.GetFileName(path);
        try
        {
            var import = SchematicImports.Read(path, Library.Mine.Parts);
            Editor.Load(import.Project);
            Loaded();
            // There is no project file of it yet: closing asks.
            Editor.History.MarkUnsaved();
            FilePath = null;
            OnPropertyChanged(nameof(Title));
            Message = import.Warnings.Length switch
            {
                0 => $"Imported {file}: save it to keep it as a project",
                1 => $"Imported {file}, with a note: {import.Warnings[0]}",
                var n => $"Imported {file}, with {n} notes",
            };
            if (import.Warnings.Length > 0) _ = ShowNotes?.Invoke($"{file} is imported, but not all of it as it was", import.Warnings);
            return true;
        }
        catch (Exception e) when (e is FormatException or IOException or UnauthorizedAccessException)
        {
            Message = $"Could not import {file}: {e.Message}";
            return false;
        }
    }

    /// <summary>Draws the schematic anew from its nets.</summary>
    [RelayCommand]
    private void Redraw()
    {
        if (Editor.Project.Schematic.Components.IsEmpty) return;
        Editor.Redraw();
        Message = "Drew the schematic anew; Undo brings yours back";
    }

    [RelayCommand]
    private async Task SaveAsync() => await SaveInteractiveAsync();

    [RelayCommand]
    private async Task SaveAsAsync() => await SaveAsInteractiveAsync();

    private async Task<bool> SaveInteractiveAsync() => FilePath is { } path ? Save(path) : await SaveAsInteractiveAsync();

    private async Task<bool> SaveAsInteractiveAsync()
    {
        if (PickSavePath is null || await PickSavePath(FilePath is null ? DisplayName(Editor.Project) : Path.GetFileNameWithoutExtension(FilePath)) is not { } path) return false;
        return Save(path);
    }

    /// <summary>Saves to a path, reporting a failure in <see cref="Message"/>.</summary>
    public bool Save(string path)
    {
        try
        {
            var project = Editor.Project with { Name = Path.GetFileNameWithoutExtension(path) };
            ProjectFile.Save(project, path, _appVersion);
            Editor.History.MarkSaved();
            FilePath = path;
            Recent.Add(path);
            Loaded();
            Message = $"Saved {Path.GetFileName(path)}";
            OnPropertyChanged(nameof(Title));
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Message = $"Could not save {Path.GetFileName(path)}: {e.Message}";
            return false;
        }
    }

    public bool HasSelection => Editor.SelectedComponent is not null;

    public bool HasNetSelection => Editor.SelectedNet is not null;

    public bool HasNoSelection => !HasSelection && !HasNetSelection;

    /// <summary>What the selected net item is: Net label, Supply or Ground.</summary>
    public string SelectedNetKind => Editor.SelectedNet?.Kind ?? "";

    /// <summary>The selected label's or supply's net name; typing renames it (one undo step per field).</summary>
    public string SelectedNetName
    {
        get => Editor.SelectedNet?.Name ?? "";
        set
        {
            if (Editor.SelectedNet is { } net && value != net.Name && value.Trim().Length > 0)
            {
                Editor.Do(SchematicEdits.RenameNet(net.Id, value) with { MergeKey = $"net:{net.Id}" });
            }
        }
    }

    public string SelectedPartName => Editor.SelectedComponent is { } c ? Editor.Project.FindPart(c.PartId)?.Name ?? "" : "";

    /// <summary>The selected component's designator; typing edits it (one undo step per field).</summary>
    public string SelectedDesignator
    {
        get => Editor.SelectedComponent?.Designator ?? "";
        set
        {
            if (Editor.SelectedComponent is { } c && value != c.Designator && value.Trim().Length > 0)
            {
                Editor.Do(SchematicEdits.SetDesignator(c.Id, value) with { MergeKey = $"designator:{c.Id}" });
            }
        }
    }

    /// <summary>The selected component's value; typing edits it (one undo step per field).</summary>
    public string SelectedValue
    {
        get => Editor.SelectedComponent?.Value ?? "";
        set
        {
            if (Editor.SelectedComponent is { } c && value != c.Value)
            {
                Editor.Do(SchematicEdits.SetValue(c.Id, value) with { MergeKey = $"value:{c.Id}" });
            }
        }
    }

    /// <summary>Whether the selection is a transistor whose lead order can be chosen.</summary>
    public bool IsTransistorSelected => SelectedPart is { } part && Pinouts.HasPinout(part);

    /// <summary>The lead orders the selected transistor can have.</summary>
    public IReadOnlyList<string> LeadOrders => SelectedPart is { } part ? Pinouts.Choices(part) : [];

    /// <summary>The selected transistor's leads in pad order, like CBE.</summary>
    public string? SelectedLeads
    {
        get => SelectedPart is { } part ? Pinouts.PinoutOf(part) : null;
        set
        {
            if (value is not null && value != SelectedLeads && Editor.SelectedComponent is { } c) Editor.Do(SchematicEdits.SetPinout(c.Id, value));
        }
    }

    private Part? SelectedPart => Editor.SelectedComponent is { } c ? Editor.Project.FindPart(c.PartId) : null;

    /// <summary>Whether the selection is a signal source: the panel then shows its generator settings.</summary>
    public bool IsSignalSelected => Editor.SelectedComponent is { } c
        && Editor.Project.SpiceOf(c)?.Kind == SpiceKind.SignalSource;

    /// <summary>Whether the selection is a pot: the panel then offers its taper.</summary>
    public bool IsPotSelected => Editor.SelectedComponent is { } c && Editor.Project.SpiceOf(c)?.Kind == SpiceKind.Potentiometer;

    public IReadOnlyList<TaperChoice> Tapers { get; } =
        [new("B: linear", PotTaper.Linear), new("A: logarithmic", PotTaper.Log), new("C: reverse logarithmic", PotTaper.ReverseLog)];

    /// <summary>The selected pot's taper, kept as the letter of its value (A100k).</summary>
    public TaperChoice? SelectedTaper
    {
        get => Tapers.First(t => t.Taper == (PotValue.TryParse(SelectedValue, out var pot) ? pot.Taper : PotTaper.Linear));
        set
        {
            if (IsPotSelected && value is not null && value != SelectedTaper) SelectedValue = PotValue.WithTaper(SelectedValue, value.Taper);
        }
    }

    public IReadOnlyList<Waveform> Waveforms { get; } = [Waveform.Sine, Waveform.Square, Waveform.Triangle, Waveform.Dc];

    private SignalSpec SelectedSignal => SignalSpec.TryParse(Editor.SelectedComponent?.Value, out var s) ? s : SignalSpec.Default;

    private void SetSignal(SignalSpec spec) => SelectedValue = spec.ToText();

    public Waveform SignalWaveform
    {
        get => SelectedSignal.Waveform;
        set
        {
            if (IsSignalSelected && value != SelectedSignal.Waveform) SetSignal(SelectedSignal with { Waveform = value });
        }
    }

    /// <summary>Whether the signal has a frequency (not DC).</summary>
    public bool IsPeriodicSignal => SelectedSignal.Waveform != Waveform.Dc;

    /// <summary>The peak amplitude (the level, for DC), as text: typing a value with or without the unit sets it.</summary>
    public string SignalAmplitude
    {
        get => ValueText.Format(SelectedSignal.Amplitude, Unit.Volt);
        set
        {
            if (IsSignalSelected && ValueText.TryParse(Compact(value), Unit.Volt, out var v) && v >= 0) SetSignal(SelectedSignal with { Amplitude = v });
        }
    }

    public string SignalFrequency
    {
        get => ValueText.Format(SelectedSignal.Frequency, Unit.None) + "Hz";
        set
        {
            var text = Compact(value);
            if (text.EndsWith("Hz", StringComparison.OrdinalIgnoreCase)) text = text[..^2];
            if (IsSignalSelected && ValueText.TryParse(text, Unit.None, out var f) && f > 0) SetSignal(SelectedSignal with { Frequency = f });
        }
    }

    public string SignalOffset
    {
        get => ValueText.Format(SelectedSignal.Offset, Unit.Volt);
        set
        {
            if (IsSignalSelected && ValueText.TryParse(Compact(value), Unit.Volt, out var v)) SetSignal(SelectedSignal with { Offset = v });
        }
    }

    private static string Compact(string text) => text.Replace(" ", "", StringComparison.Ordinal);
}
