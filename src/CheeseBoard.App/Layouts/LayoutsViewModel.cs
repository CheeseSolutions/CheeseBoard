using System.Collections.ObjectModel;
using System.Diagnostics;
using CheeseBoard.App.Schematic;
using CheeseBoard.Core.Documents;
using CheeseBoard.Core.Editing;
using CheeseBoard.Core.Geometry;
using CheeseBoard.Core.Layouts;
using CheeseBoard.Core.ThreeD;
using CheeseBoard.Formats;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace CheeseBoard.App.Layouts;

/// <summary>A document tab: the schematic, or one layout with its editor (and its tab's Delete).</summary>
public sealed partial class DocumentView(string name, LayoutEditor? editor, Action<DocumentView>? delete = null) : ObservableObject
{
    [ObservableProperty]
    public partial string Name { get; set; } = name;

    /// <summary>The layout's editor, or null for the schematic.</summary>
    public LayoutEditor? Editor { get; } = editor;

    public bool IsSchematic => Editor is null;

    /// <summary>Deletes this layout after asking (undoable); the schematic's tab has nothing to delete.</summary>
    [RelayCommand(CanExecute = nameof(CanDelete))]
    private void Delete() => delete?.Invoke(this);

    private bool CanDelete => delete is not null;
}

/// <summary>A part waiting in the tray to be put on the board.</summary>
public sealed record TrayItem(ComponentId Component, string Designator, string Value, string Footprint)
{
    public string Title => Value.Length > 0 ? $"{Designator}  {Value}" : Designator;
}

/// <summary>A footprint a part can have, for the properties panel.</summary>
public sealed record FootprintChoice(string? Id, string Name)
{
    public override string ToString() => Name;
}

/// <summary>A choice of how long auto layout searches.</summary>
/// <param name="Label">What the box shows.</param>
/// <param name="Time">The time; null searches until stopped.</param>
public sealed record AutoLayoutLength(string Label, TimeSpan? Time)
{
    public override string ToString() => Label;
}

/// <summary>
/// The layouts of the document: the tabs (schematic first, then each layout), the current layout's editor, its tray,
/// the board size and the selected part's footprint. Follows the project: undoing "New board" takes its tab away.
/// </summary>
public sealed partial class LayoutsViewModel : ObservableObject
{
    private readonly SchematicEditor _schematic;
    private readonly DocumentView _schematicView = new("Schematic", null);

    public LayoutsViewModel(SchematicEditor schematic)
    {
        _schematic = schematic;
        AutoLayoutLength = AutoLayoutLengths[0];
        Views.Add(_schematicView);
        Selected = _schematicView;
        schematic.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(SchematicEditor.Project) or nameof(SchematicEditor.History)) Sync(e.PropertyName == nameof(SchematicEditor.History));
        };
        Sync(reset: true);
    }

    public ObservableCollection<DocumentView> Views { get; } = [];

    [ObservableProperty]
    public partial DocumentView Selected { get; set; }

    partial void OnSelectedChanged(DocumentView oldValue, DocumentView newValue)
    {
        // A list box can take its selection away (Ctrl+click on the open tab): some tab is always open.
        if (newValue is null)
        {
            Selected = oldValue is not null && Views.Contains(oldValue) ? oldValue : _schematicView;
            return;
        }
        if (oldValue?.Editor is { } old) old.PropertyChanged -= OnEditorChanged;
        AutoStatus = "";
        if (newValue?.Editor is { } editor) editor.PropertyChanged += OnEditorChanged;
        OnPropertyChanged(nameof(Editor));
        OnPropertyChanged(nameof(IsSchematic));
        OnPropertyChanged(nameof(IsLayout));
        OnPropertyChanged(nameof(IsBoard));
        OnPropertyChanged(nameof(CanEditBoard));
        OnPropertyChanged(nameof(IsStripboard));
        OnPropertyChanged(nameof(JumperLabel));
        OnPropertyChanged(nameof(IsBreadboard));
        OnPropertyChanged(nameof(HasTraces));
        OnPropertyChanged(nameof(IsPcb));
        OnPropertyChanged(nameof(TraceLabel));
        OnPropertyChanged(nameof(EditorHint));
        OnPropertyChanged(nameof(SheetExporter));
        Refresh();
    }

    /// <summary>The current layout's editor, or null on the schematic tab.</summary>
    public LayoutEditor? Editor => Selected?.Editor;

    public bool IsSchematic => Editor is null;

    public bool IsLayout => Editor is not null;

    /// <summary>Whether the open layout is a stripboard: it has cuts, and no bare wire.</summary>
    public bool IsStripboard => Editor?.IsStripboard == true;

    /// <summary>What a wire on the component side is called on this board.</summary>
    public string JumperLabel => IsStripboard || IsPcb ? "Link" : IsBreadboard ? "Wire" : "Jumper";

    /// <summary>Whether the open layout is a breadboard: nothing to solder, and its height is given.</summary>
    public bool IsBreadboard => Editor?.IsBreadboard == true;

    public bool IsPcb => Editor?.IsPcb == true;

    /// <summary>What the wire along the board is called.</summary>
    public string TraceLabel => IsPcb ? "Track" : "Wire";

    /// <summary>The open PCB's rules.</summary>
    private PcbRules Rules => Editor?.Layout?.PcbRules ?? new();

    private void SetRules(PcbRules rules)
    {
        if (Editor?.Layout is { Kind: LayoutKind.Pcb } layout && rules != layout.PcbRules) _schematic.Do(LayoutEdits.SetRules(layout.Id, rules));
    }

    public IReadOnlyList<string> LayerChoices { get; } = ["One copper layer", "Two copper layers"];

    public bool HasTwoLayers => Rules.Layers > 1;

    /// <summary>One or two copper layers, as an index into <see cref="LayerChoices"/>.</summary>
    public int LayerChoice
    {
        get => Rules.Layers - 1;
        set
        {
            if (value is not (0 or 1)) return;
            SetRules(Rules with { Layers = value + 1 });
            if (value == 0 && Editor is { IsTopLayer: true } editor) editor.SwitchLayer();
        }
    }

    /// <summary>The selected tracks' width in millimetres, or what new ones get.</summary>
    public decimal TrackWidth
    {
        get => (decimal)Units.ToMm(SelectedTracks.FirstOrDefault()?.Width ?? Rules.TrackWidth);
        set
        {
            if (value is < 0.1m or > 10 || Editor?.Layout is not { } layout) return;
            var width = Units.FromMm((double)value);
            var tracks = SelectedTracks.Where(t => t.Width != width).Select(t => t.Id).ToList();
            if (tracks.Count > 0) _schematic.Do(LayoutEdits.SetTrackWidth(layout.Id, tracks, width));
            else if (SelectedTracks.Count == 0) SetRules(Rules with { TrackWidth = width });
        }
    }

    public string TrackWidthLabel => SelectedTracks.Count > 0 ? "Width of the selected tracks (mm)" : "Width of new tracks (mm)";

    private List<PcbTrack> SelectedTracks => Editor is { Layout: { } layout } editor ? [.. layout.Wires.OfType<PcbTrack>().Where(t => editor.SelectedWires.Contains(t.Id))] : [];

    public decimal Clearance
    {
        get => (decimal)Units.ToMm(Rules.Clearance);
        set
        {
            if (value is >= 0.1m and <= 5) SetRules(Rules with { Clearance = Units.FromMm((double)value) });
        }
    }

    private const string NoFill = "Nothing";

    /// <summary>What a layer's free copper can be joined to: nothing, or a net (the biggest first).</summary>
    public IReadOnlyList<string> FillChoices { get; private set; } = [NoFill];

    public string? BottomFill
    {
        get => Rules.BottomPour ?? NoFill;
        set
        {
            if (value is not null) SetRules(Rules with { BottomPour = value == NoFill ? null : value });
        }
    }

    public string? TopFill
    {
        get => Rules.TopPour ?? NoFill;
        set
        {
            if (value is not null) SetRules(Rules with { TopPour = value == NoFill ? null : value });
        }
    }

    private void RefreshRules()
    {
        List<string> fills = [NoFill, .. (Editor?.Analysis?.Nets ?? []).OrderByDescending(n => n.PinCount).Select(n => n.Name)];
        // A fill keeps its net's name when that is gone from the schematic.
        foreach (var gone in ((string?[])[Rules.BottomPour, Rules.TopPour]).OfType<string>().Where(n => !fills.Contains(n)).Distinct().ToList()) fills.Add(gone);
        // A new list makes the boxes drop their choice for a moment: only when it is another.
        if (!fills.SequenceEqual(FillChoices))
        {
            FillChoices = fills;
            OnPropertyChanged(nameof(FillChoices));
        }
        OnPropertyChanged(nameof(HasTwoLayers));
        OnPropertyChanged(nameof(LayerChoice));
        OnPropertyChanged(nameof(TrackWidth));
        OnPropertyChanged(nameof(TrackWidthLabel));
        OnPropertyChanged(nameof(Clearance));
        OnPropertyChanged(nameof(BottomFill));
        OnPropertyChanged(nameof(TopFill));
        OnPropertyChanged(nameof(HasLinks));
    }

    /// <summary>Whether wire links make sense: not on a board with two copper layers.</summary>
    public bool HasLinks => !IsPcb || !HasTwoLayers;

    [RelayCommand]
    private void SwitchLayer() => Editor?.SwitchLayer();

    /// <summary>Whether the open board can be wired along its face.</summary>
    public bool HasTraces => Editor?.HasTraces == true;

    /// <summary>Whether the board editor shows: a layout is open, and not in 3D.</summary>
    public bool IsBoard => IsLayout && !Show3D;

    /// <summary>The open layout's tool hint, or how to move the 3D view.</summary>
    public string EditorHint => Editor is null ? ""
        : Show3D ? "Drag to turn the board · right-drag to move it · wheel to zoom · Home or double-click for the whole board · arrow keys turn"
        : Editor.Hint;

    /// <summary>The current layout's unplaced parts.</summary>
    public ObservableCollection<TrayItem> Tray { get; } = [];

    public bool TrayIsEmpty => Tray.Count == 0;

    /// <summary>Adds a layout on a kind of board and opens it.</summary>
    [RelayCommand]
    public void AddLayout(LayoutKind kind = LayoutKind.Perfboard)
    {
        var names = _schematic.Project.Layouts.Select(l => l.Name).ToHashSet();
        var name = kind == LayoutKind.Pcb ? "PCB" : kind.ToString();
        var n = 1;
        while (names.Contains($"{name} {n}")) ++n;
        var layout = Layout.Create($"{name} {n}", kind: kind);
        _schematic.Do(LayoutEdits.AddLayout(layout));
        Selected = Views.First(v => v.Editor?.LayoutId == layout.Id);
    }

    /// <summary>
    /// Asks before a layout is deleted (the window shows a dialog; given the layout's name, true deletes). Unset, as in
    /// tests, deletes without asking.
    /// </summary>
    public Func<string, Task<bool>>? ConfirmDelete { get; set; }

    /// <summary>Deletes the current layout after asking (undoable).</summary>
    [RelayCommand]
    public Task DeleteLayoutAsync() => Selected is { Editor: not null } view ? DeleteViewAsync(view) : Task.CompletedTask;

    private void DeleteView(DocumentView view) => _ = DeleteViewAsync(view);

    private async Task DeleteViewAsync(DocumentView view)
    {
        if (view.Editor is not { } editor) return;
        if (ConfirmDelete is { } confirm && !await confirm(view.Name)) return;
        _schematic.Do(LayoutEdits.RemoveLayout(editor.LayoutId));
    }

    [RelayCommand]
    private void Tool(LayoutTool tool) => Editor?.SelectTool(tool);

    [RelayCommand]
    private void Rotate() => Editor?.Rotate();

    [RelayCommand]
    private void Delete() => Editor?.DeleteSelection();

    [RelayCommand]
    private void Lock() => Editor?.ToggleLock();

    [RelayCommand]
    private void Place(TrayItem? item)
    {
        if (item is null || Editor is null || IsBusy) return;
        Show3D = false; // a part is put down on the board, not in the 3D view
        Editor.BeginPlace(item.Component);
    }

    /// <summary>What the last automatic step did ("Routed 7 of 7 nets, 1 jumper"), or its progress.</summary>
    [ObservableProperty]
    public partial string AutoStatus { get; private set; } = "";

    /// <summary>Whether an automatic step is running: no other one starts, and the board is not edited.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(QuickPlaceCommand), nameof(AutorouteCommand), nameof(AutoLayoutCommand))]
    public partial bool IsBusy { get; private set; }

    /// <summary>Whether the card of the running step shows; steps that take no time to speak of do without.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanEditBoard))]
    public partial bool ShowsWork { get; private set; }

    /// <summary>Whether the board's tools are for use: its drawing is open and no automatic step is at work.</summary>
    public bool CanEditBoard => IsBoard && !ShowsWork;

    /// <summary>What is running: "Arranging Perfboard".</summary>
    [ObservableProperty]
    public partial string WorkTitle { get; private set; } = "";

    /// <summary>The best result so far, and how the search goes.</summary>
    [ObservableProperty]
    public partial string WorkDetail { get; private set; } = "";

    /// <summary>How much of its time a search has used, 0 to 1; null if it ends when it is done.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(WorkIsTimed))]
    public partial double? WorkProgress { get; private set; }

    public bool WorkIsTimed => WorkProgress is not null;

    private CancellationTokenSource? _work;

    private bool CanAuto() => !IsBusy;

    /// <summary>What a running step has to show: its best board so far, and a word about it.</summary>
    private sealed record WorkReport(Layout? Best, string Detail);

    /// <summary>What an automatic step does to the project in the end (nothing if null), and how it went.</summary>
    private sealed record WorkResult(Edit? Edit, string Status);

    private static readonly TimeSpan WorkTick = TimeSpan.FromMilliseconds(100);

    /// <summary>
    /// Runs an automatic step off the UI thread. A search can report hundreds of times a second, so it is asked how far
    /// it is at a steady pace instead; its best board so far shows on the canvas. The step stops as soon as the project changes.
    /// </summary>
    private async Task WorkAsync(string doing, string name, TimeSpan? limit, Func<Project, Layout, CancellationToken, WorkResult> work, Func<WorkReport?>? report = null)
    {
        if (IsBusy || Editor is not { Layout: { } layout } editor) return;
        var project = _schematic.Project;
        using var cancel = new CancellationTokenSource();
        _work = cancel;
        IsBusy = true;
        (WorkTitle, WorkDetail, WorkProgress) = ($"{doing} {layout.Name}", "", limit is null ? null : 0);
        AutoStatus = $"{doing}…";
        editor.BeginWork(StopAuto);
        try
        {
            var clock = Stopwatch.StartNew();
            var running = Task.Run(() => work(project, layout, cancel.Token));
            while (true)
            {
                // A timeout or a failure does not throw here: the step itself is awaited below.
                await ((Task)running).WaitAsync(WorkTick).ConfigureAwait(ConfigureAwaitOptions.ContinueOnCapturedContext | ConfigureAwaitOptions.SuppressThrowing);
                if (running.IsCompleted) break;
                if (!ReferenceEquals(project, _schematic.Project)) await cancel.CancelAsync();
                if (limit is { } most) WorkProgress = Math.Min(1, clock.Elapsed / most);
                if (cancel.IsCancellationRequested)
                {
                    WorkDetail = "Stopping…";
                }
                else if (report?.Invoke() is { } now)
                {
                    WorkDetail = now.Detail;
                    if (now.Best is { } best) editor.ShowPreview(best);
                }
                ShowsWork = true;
            }
            var result = await running;
            if (!ReferenceEquals(project, _schematic.Project))
            {
                AutoStatus = $"{name} stopped: the project changed meanwhile. Run it again.";
                return;
            }
            if (result.Edit is { } edit) _schematic.Do(edit);
            AutoStatus = result.Status;
        }
        finally
        {
            _work = null;
            editor.EndWork();
            (ShowsWork, IsBusy) = (false, false);
        }
    }

    /// <summary>Puts every part from the tray on the board, near the parts it connects to.</summary>
    [RelayCommand(CanExecute = nameof(CanAuto))]
    public Task QuickPlaceAsync() => WorkAsync("Placing parts on", "Quick place", null, (project, layout, cancel) =>
    {
        var placements = QuickPlacer.Place(project, layout.Id);
        if (cancel.IsCancellationRequested) return new(null, "Quick place stopped");
        var edit = placements.Count > 0 ? LayoutEdits.SetPlacements(layout.Id, placements, "Quick place") : null;
        var left = BoardAnalysis.Analyze(project, layout).Unplaced.Length - placements.Count;
        return new(edit, $"Placed {placements.Count} part(s)" + (left > 0 ? $"; {left} did not fit: make the board bigger" : ""));
    });

    /// <summary>Wires the unrouted nets: bare wire where it can, jumpers where it must; links and cuts on strips. Manual wires stay.</summary>
    [RelayCommand(CanExecute = nameof(CanAuto))]
    public Task AutorouteAsync()
    {
        var latest = new Latest<AutorouteProgress>();
        Layout? start = null;
        (AutorouteProgress Progress, WorkReport Report)? shown = null;
        return WorkAsync("Routing", "Autoroute", null, (project, layout, cancel) =>
        {
            Volatile.Write(ref start, Autorouter.RipUp(project, layout));
            try
            {
                var result = Autorouter.Route(project, layout.Id, new AutorouteOptions { RipUpAutoWires = true }, latest, cancel);
                return new(LayoutEdits.ReplaceAutoWires(layout.Id, result.Wires), result.IsComplete
                    ? $"Routed every net ({Count(result.Jumpers, layout.Kind switch { LayoutKind.Stripboard => "link", LayoutKind.Breadboard => "wire", _ => "jumper" })}{(layout.Kind == LayoutKind.Stripboard ? ", " + Count(result.Cuts, "cut") : layout.Kind == LayoutKind.Pcb ? ", " + Count(result.Vias, "via") : "")})"
                    : $"Could not route {string.Join(", ", result.FailedNets)}: move parts apart or make the board bigger");
            }
            catch (OperationCanceledException)
            {
                return latest.Value is { } best
                    ? new(LayoutEdits.ReplaceAutoWires(layout.Id, best.Wires), "Autoroute stopped: " + (best.FailedNets == 0 ? "every net routed" : $"{Count(best.FailedNets, "net")} left to route"))
                    : new(null, "Autoroute stopped");
            }
        }, () =>
        {
            if (latest.Value is not { } best || Volatile.Read(ref start) is not { } bare) return null;
            if (!ReferenceEquals(shown?.Progress, best))
            {
                shown = (best, new(bare with { Wires = [.. bare.Wires, .. best.Wires] }, $"Try {best.Attempt}: " + (best.FailedNets == 0 ? "every net routed, looking for shorter wiring" : $"{Count(best.FailedNets, "net")} left to route")));
            }
            return shown?.Report;
        });
    }

    private static string Count(int n, string what) => $"{n} {what}{(n == 1 ? "" : "s")}";

    /// <summary>Searches for a placement that routes with short wires and few jumpers, then places and routes it.</summary>
    [RelayCommand(CanExecute = nameof(CanAuto))]
    public Task AutoLayoutAsync()
    {
        var time = AutoLayoutLength.Time;
        var options = new AutoLayoutOptions { TimeLimit = time ?? TimeSpan.MaxValue };
        var latest = new Latest<AutoLayoutProgress>();
        var clock = Stopwatch.StartNew();
        Layout? best = null;
        var (better, since) = (-1, TimeSpan.Zero); // the first board is the start
        return WorkAsync("Arranging", "Auto layout", time, (project, layout, cancel) =>
        {
            var result = AutoLayout.Run(project, layout.Id, options, latest, cancel);
            return new(SchematicEditor.Combine("Auto layout",
                LayoutEdits.SetPlacements(layout.Id, result.Placements, "Auto layout"),
                LayoutEdits.ReplaceAutoWires(layout.Id, result.Wires)), $"{result.Score.Summary} (was {result.InitialScore.Summary})");
        }, () =>
        {
            if (latest.Value is not { } now) return null;
            if (!ReferenceEquals(best, now.Best)) (best, better, since) = (now.Best, better + 1, clock.Elapsed);
            var quiet = (int)(clock.Elapsed - since).TotalSeconds;
            return new(now.Best, $"Best so far: {now.BestScore.Summary}\n"
                + (better == 0 ? $"{now.Round:N0} boards tried" : $"{now.Round:N0} boards tried, last improvement {(quiet == 0 ? "just now" : $"{quiet} s ago")}"));
        });
    }

    /// <summary>How long auto layout may search: a few lengths, or until Stop.</summary>
    public IReadOnlyList<AutoLayoutLength> AutoLayoutLengths { get; } =
        [new("15 s", TimeSpan.FromSeconds(15)), new("1 min", TimeSpan.FromMinutes(1)), new("5 min", TimeSpan.FromMinutes(5)), new("Until Stop", null)];

    /// <summary>How long the next auto layout searches.</summary>
    [ObservableProperty]
    public partial AutoLayoutLength AutoLayoutLength { get; set; }

    /// <summary>The last report of a search on other threads.</summary>
    private sealed class Latest<T> : IProgress<T> where T : class
    {
        private T? _value;

        public T? Value => Volatile.Read(ref _value);

        public void Report(T value) => Volatile.Write(ref _value, value);
    }

    /// <summary>Whether the open layout shows in 3D instead of the board editor.</summary>
    [ObservableProperty]
    public partial bool Show3D { get; set; }

    partial void OnShow3DChanged(bool value)
    {
        if (value) Editor?.Cancel();
        OnPropertyChanged(nameof(Scene));
        OnPropertyChanged(nameof(IsBoard));
        OnPropertyChanged(nameof(CanEditBoard));
        OnPropertyChanged(nameof(EditorHint));
    }

    private (Project Project, ElementId Layout, Scene3 Scene)? _scene;

    /// <summary>The open layout's 3D model while <see cref="Show3D"/> is on (built when first asked for after a change).</summary>
    public Scene3? Scene
    {
        get
        {
            if (!Show3D || Editor?.Layout is not { } layout) return null;
            if (_scene is not { } cached || !ReferenceEquals(cached.Project, _schematic.Project) || cached.Layout != layout.Id)
            {
                _scene = (_schematic.Project, layout.Id, BoardModel.Build(_schematic.Project, layout));
            }
            return _scene.Value.Scene;
        }
    }

    /// <summary>Asks where to save a 3D model (the window's file dialog); null means cancelled.</summary>
    public Func<string, IModelExporter, Task<string?>>? PickModelPath { get; set; }

    /// <summary>The document's name for suggested file names (the file's, once saved); the project's own if unset.</summary>
    public Func<string>? DocumentName { get; set; }

    /// <summary>Exports the open layout's 3D model in a format the user picks a file for.</summary>
    [RelayCommand]
    public async Task Export3DAsync(IModelExporter? exporter)
    {
        if (exporter is null || Editor?.Layout is not { } layout || PickModelPath is null) return;
        if (await PickModelPath($"{DocumentName?.Invoke() ?? _schematic.Project.Name} {layout.Name}", exporter) is not { } path) return;
        Export3D(exporter, path);
    }

    /// <summary>Writes the open layout's 3D model to a path, reporting in <see cref="AutoStatus"/>.</summary>
    public bool Export3D(IModelExporter exporter, string path)
    {
        if (Editor?.Layout is not { } layout) return false;
        try
        {
            var scene = BoardModel.Build(_schematic.Project, layout);
            File.WriteAllBytes(path, exporter.Export(scene));
            AutoStatus = $"Exported {Path.GetFileName(path)} ({new FileInfo(path).Length / 1024.0:N0} KB)";
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            AutoStatus = $"Could not export to {Path.GetFileName(path)}: {e.Message}";
            return false;
        }
    }

    /// <summary>Asks where to save a PCB's file (suggested name, what it is, its extension); null if cancelled.</summary>
    public Func<string, string, string, Task<string?>>? PickPcbPath { get; set; }

    /// <summary>Asks for an autorouter's session file; null if cancelled.</summary>
    public Func<Task<string?>>? PickSessionPath { get; set; }

    [RelayCommand]
    private async Task ExportGerberAsync()
    {
        if (await AskPcbPathAsync("Gerber files", ".zip") is { } path) ExportGerber(path);
    }

    /// <summary>Writes the open PCB's production files as a zip, saying what is not finished.</summary>
    public bool ExportGerber(string path) => Guarded(path, "export to", layout =>
    {
        var project = _schematic.Project with { Name = DocumentName?.Invoke() ?? _schematic.Project.Name };
        File.WriteAllBytes(path, GerberExport.Zip(project, layout));
        var warnings = GerberExport.Warnings(project, layout);
        return warnings.IsEmpty ? $"Exported {Path.GetFileName(path)}: the board is finished and follows its rules" : $"Exported {Path.GetFileName(path)}, but do not order it yet: {string.Join(", ", warnings)}";
    });

    [RelayCommand]
    private async Task ExportDesignAsync()
    {
        if (await AskPcbPathAsync("Specctra design", ".dsn") is { } path) ExportDesign(path);
    }

    /// <summary>Writes the open PCB for an outside autorouter.</summary>
    public bool ExportDesign(string path) => Guarded(path, "export to", layout =>
    {
        File.WriteAllText(path, Specctra.Design(_schematic.Project, layout));
        return $"Exported {Path.GetFileName(path)}: route it, save the session (.ses), and import that here";
    });

    [RelayCommand]
    private async Task ImportSessionAsync()
    {
        if (PickSessionPath is not null && await PickSessionPath() is { } path) ImportSession(path);
    }

    /// <summary>Takes over the tracks and vias of an autorouter's session (undoable); the user's own stay.</summary>
    public bool ImportSession(string path) => Guarded(path, "import", layout =>
    {
        var wires = Specctra.ReadSession(File.ReadAllText(path), layout);
        _schematic.Do(LayoutEdits.ReplaceAutoWires(layout.Id, wires) with { Description = "Import tracks" });
        return $"Imported {wires.Count(w => w is PcbTrack)} track(s) and {wires.Count(w => w is Via)} via(s) from {Path.GetFileName(path)}";
    });

    private async Task<string?> AskPcbPathAsync(string what, string extension) =>
        PickPcbPath is null || Editor?.Layout is not { Kind: LayoutKind.Pcb } layout ? null : await PickPcbPath($"{DocumentName?.Invoke() ?? _schematic.Project.Name} {layout.Name}", what, extension);

    private bool Guarded(string path, string verb, Func<Layout, string> run)
    {
        if (Editor?.Layout is not { Kind: LayoutKind.Pcb } layout) return false;
        try
        {
            AutoStatus = run(layout);
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or FormatException)
        {
            AutoStatus = $"Could not {verb} {Path.GetFileName(path)}: {e.Message}";
            return false;
        }
    }

    public IModelExporter GlbExporter { get; } = new GlbExporter();

    public IModelExporter StlExporter { get; } = new StlExporter();

    public IModelExporter ThreeMfExporter { get; } = new ThreeMfExporter();

    public IModelExporter StepExporter { get; } = new StepExporter();

    public IModelExporter DetailedStepExporter { get; } = new StepExporter(detailed: true);

    /// <summary>The open layout's build sheet exporter, for Print sheet; null on the schematic.</summary>
    public IExporter? SheetExporter => Editor is { } editor ? new BoardSheetExporter(editor.LayoutId) : null;

    /// <summary>Stops the running automatic step; the board keeps the best result so far.</summary>
    [RelayCommand]
    private void StopAuto() => _work?.Cancel();

    /// <summary>The layout's name; typing renames it.</summary>
    public string LayoutName
    {
        get => Editor?.Layout?.Name ?? "";
        set
        {
            if (Editor?.Layout is { } layout && value.Trim().Length > 0 && value != layout.Name) _schematic.Do(LayoutEdits.RenameLayout(layout.Id, value.Trim()));
        }
    }

    /// <summary>The board's width in holes.</summary>
    public decimal BoardColumns
    {
        get => Editor?.Layout?.Board.Columns ?? 0;
        set
        {
            if (Editor?.Layout is { } layout && value is >= 2 and <= 200 && (int)value != layout.Board.Columns)
            {
                _schematic.Do(LayoutEdits.SetBoard(layout.Id, layout.Board with { Columns = (int)value }));
            }
        }
    }

    /// <summary>The board's height in holes.</summary>
    public decimal BoardRows
    {
        get => Editor?.Layout?.Board.Rows ?? 0;
        set
        {
            if (Editor?.Layout is { } layout && value is >= 2 and <= 200 && (int)value != layout.Board.Rows)
            {
                _schematic.Do(LayoutEdits.SetBoard(layout.Id, layout.Board with { Rows = (int)value }));
            }
        }
    }

    /// <summary>Shrinks the board to what its parts and wires need, moving them to the corner (undoable).</summary>
    [RelayCommand]
    private void Crop()
    {
        if (Editor?.Layout is { } layout) _schematic.Do(LayoutEdits.Crop(layout.Id));
    }

    /// <summary>Puts a hole for a screw of this size in each corner; the board grows where one would be in the way.</summary>
    [RelayCommand]
    private void CornerHoles(ScrewSize size)
    {
        if (Editor is not { Layout: { } layout } editor) return;
        editor.Screw = size;
        if (!_schematic.Do(LayoutEdits.AddCornerHoles(layout.Id, size)) || editor.Layout?.Board is not { } board) return;
        AutoStatus = board == layout.Board ? $"{MountingHole.NameOf(size)} holes in the corners"
            : $"{MountingHole.NameOf(size)} holes in the corners; the board grew to {board.Columns} × {board.Rows} holes to make room";
    }

    /// <summary>The tool that drills screw holes one by one.</summary>
    [RelayCommand]
    private void ScrewTool() => Editor?.SelectTool(LayoutTool.Screw);

    [RelayCommand]
    private void RemoveScrewHoles()
    {
        if (Editor?.Layout is { } layout) _schematic.Do(LayoutEdits.RemoveMountingHoles(layout.Id));
    }

    /// <summary>The board's size in millimetres, for the ribbon.</summary>
    public string BoardSize => Editor?.Layout?.Board is { } b
        ? FormattableString.Invariant($"{b.Columns * b.Pitch / 1e6:0.#} × {b.Rows * b.Pitch / 1e6:0.#} mm")
        : "";

    /// <summary>The selected part, for the properties panel.</summary>
    public bool HasPartSelection => Editor?.SelectedPart is not null;

    public string SelectedPartTitle => Editor?.SelectedPart is { } p ? $"{p.Component.Designator}  {p.Component.Value}  ({p.Part.Name})" : "";

    private IReadOnlyList<PlacedPart> SelectedPlaced => Editor is { Analysis: { } analysis } editor ? [.. analysis.Placed.Where(p => editor.SelectedParts.Contains(p.Component.Id))] : [];

    /// <summary>Whether parts are selected: how they are mounted can be chosen for all of them at once.</summary>
    public bool HasPartsSelection => Editor?.SelectedParts.IsEmpty == false;

    /// <summary>"3 parts", when it is more than one.</summary>
    public string SelectionTitle => Editor?.SelectedParts.Count is > 1 and var n ? $"{n} parts selected" : "";

    public bool HasSeveralParts => SelectionTitle.Length > 0;

    /// <summary>The ways the selected parts can be mounted, those they all have.</summary>
    public IReadOnlyList<string> MountingChoices { get; private set; } = [];

    private List<string> CommonMountings
    {
        get
        {
            var ways = SelectedPlaced.Select(p => MountingsOf(p.Component.Id).Select(m => m.Name).ToList()).ToList();
            return ways.Count == 0 ? [] : [.. ways.Aggregate(ways[0], (a, b) => [.. a.Intersect(b)])];
        }
    }

    /// <summary>How the selected parts are mounted; null if not all the same way.</summary>
    public string? SelectedMounting
    {
        get
        {
            if (_swapping) return null;
            var ways = SelectedPlaced.Select(p => Mounting.Of(MountingsOf(p.Component.Id), p.Footprint.Id)?.Name).Distinct().ToList();
            return ways is [var one] ? one : null;
        }
        set
        {
            if (!_refreshing && value is not null && value != SelectedMounting) Mount([.. SelectedPlaced.Select(p => p.Component.Id)], value);
        }
    }

    /// <summary>What speaks for the way they are mounted.</summary>
    public string MountingDescription => SelectedPlaced is [var first, ..] && SelectedMounting is { } name ? MountingsOf(first.Component.Id).FirstOrDefault(m => m.Name == name)?.Description ?? "" : "";

    /// <summary>The ways a component can be mounted on the open board.</summary>
    public IReadOnlyList<Mounting> MountingsOf(ComponentId component) =>
        Editor?.Layout is { } layout && _schematic.Project.Schematic.Find(component) is { } c && _schematic.Project.FindPart(c.PartId) is { } part ? Mounting.For(part, c, layout.Kind) : [];

    /// <summary>The name of the way a component is mounted, or will be when it leaves the tray.</summary>
    public string? MountingOf(ComponentId component) =>
        Editor?.Layout is { } layout && _schematic.Project.Schematic.Find(component) is { } c && BoardAnalysis.FootprintOf(_schematic.Project, layout, c) is { } footprint
            ? Mounting.Of(MountingsOf(component), footprint.Id)?.Name : null;

    /// <summary>Mounts components another way, on the board or still in the tray.</summary>
    public void Mount(IReadOnlyCollection<ComponentId> components, string way)
    {
        if (IsBusy || Editor?.Layout is not { } layout) return;
        var footprints = new Dictionary<ComponentId, string?>();
        foreach (var id in components)
        {
            if (MountingsOf(id).FirstOrDefault(m => m.Name == way) is not { } mounting || MountingOf(id) == way) continue;
            var c = _schematic.Project.Schematic.Find(id)!;
            footprints[id] = mounting.Footprint == Footprints.DefaultFor(_schematic.Project.FindPart(c.PartId)!, c, layout.Kind) ? null : mounting.Footprint;
        }
        if (footprints.Count > 0) _schematic.Do(LayoutEdits.SetFootprints(layout.Id, footprints));
    }

    /// <summary>The footprints the user imported (ids).</summary>
    internal Func<IEnumerable<string>> MyFootprints { get; set; } = () => [];

    /// <summary>The footprints the selected part can have: those with a pad for every pin, the default first.</summary>
    public IReadOnlyList<FootprintChoice> FootprintChoices { get; private set; } = [];

    private List<FootprintChoice> FootprintsOfSelected
    {
        get
        {
            if (Editor?.SelectedPart is not { } selected) return [];
            var fallback = Footprints.Find(Footprints.DefaultFor(selected.Part, selected.Component, Editor.Layout?.Kind ?? LayoutKind.Perfboard));
            var choices = new List<FootprintChoice> { new(null, $"Default: {fallback?.Name ?? "none"}") };
            foreach (var f in MyFootprints().Select(Footprints.Find).OfType<Footprint>().Concat(Footprints.Presets).Where(f => selected.Part.Symbol.Pins.All(pin => f.PadsFor(pin.Number, pin.Name).Count > 0)))
            {
                choices.Add(new(f.Id, f.Name));
            }
            if (Editor.Layout?.Find(selected.Component.Id)?.Footprint is { } chosen && choices.All(c => c.Id != chosen))
            {
                choices.Add(new(chosen, Footprints.Find(chosen)?.Name ?? chosen));
            }
            return choices;
        }
    }

    public FootprintChoice? SelectedFootprint
    {
        get
        {
            if (_swapping) return null;
            var chosen = Editor?.SelectedPart is { } p ? Editor.Layout?.Find(p.Component.Id)?.Footprint : null;
            return FootprintChoices.FirstOrDefault(c => c.Id == chosen);
        }
        set
        {
            if (_refreshing || value is null || Editor?.SelectedPart is not { } p || Editor.Layout is not { } layout) return;
            if (layout.Find(p.Component.Id)?.Footprint != value.Id) _schematic.Do(LayoutEdits.SetFootprint(layout.Id, p.Component.Id, value.Id));
        }
    }

    public bool SelectedPartLocked
    {
        get => Editor?.SelectedPart is { } p && Editor.Layout?.Find(p.Component.Id)?.Locked == true;
        set
        {
            if (Editor?.SelectedPart is { } p && Editor.Layout is { } layout) _schematic.Do(LayoutEdits.SetLocked(layout.Id, [p.Component.Id], value));
        }
    }

    /// <summary>"12 of 14 nets connected", for the ribbon.</summary>
    public string Progress => Editor?.Analysis is { } a
        ? $"{a.Nets.Count(n => n.IsComplete)} of {a.Nets.Length} nets done" + (a.Unplaced.IsEmpty ? "" : $", {a.Unplaced.Length} to place")
        : "";

    private void OnEditorChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(LayoutEditor.SelectedPart) or nameof(LayoutEditor.Analysis)) Refresh();
        if (e.PropertyName == nameof(LayoutEditor.Hint)) OnPropertyChanged(nameof(EditorHint));
    }

    // The tabs follow the project's layouts (new, deleted, renamed, undone); a new document starts on the schematic.
    private void Sync(bool reset)
    {
        var project = _schematic.Project;
        if (reset)
        {
            foreach (var view in Views.Where(v => !v.IsSchematic).ToList()) Close(view);
        }
        foreach (var view in Views.Where(v => v.Editor is { } e && project.FindLayout(e.LayoutId) is null).ToList())
        {
            if (Selected == view) Selected = _schematicView;
            Close(view);
        }
        for (var i = 0; i < project.Layouts.Length; ++i)
        {
            var layout = project.Layouts[i];
            var view = Views.FirstOrDefault(v => v.Editor?.LayoutId == layout.Id);
            if (view is null)
            {
                view = new DocumentView(layout.Name, new LayoutEditor(_schematic, layout.Id), DeleteView);
                Views.Insert(Math.Min(i + 1, Views.Count), view);
            }
            view.Name = layout.Name;
        }
        if (reset) Selected = _schematicView;
        Refresh();
    }

    private void Close(DocumentView view)
    {
        if (Selected == view) Selected = _schematicView;
        view.Editor?.Detach();
        Views.Remove(view);
    }

    // A box that gets another list writes its old choice back if that is in the new one too: not the user's doing, and it
    // would undo what they just chose in the other box.
    private bool _refreshing;

    // While a box gets another list it has no choice, or it would go on showing the old one.
    private bool _swapping;

    private void Swap(string choices, string selected, Action swap)
    {
        _swapping = true;
        OnPropertyChanged(selected);
        swap();
        OnPropertyChanged(choices);
        _swapping = false;
    }

    private void RefreshChoices()
    {
        if (_refreshing) return;
        _refreshing = true;
        try
        {
            if (CommonMountings is var ways && !ways.SequenceEqual(MountingChoices))
            {
                Swap(nameof(MountingChoices), nameof(SelectedMounting), () => MountingChoices = ways);
            }
            if (FootprintsOfSelected is var footprints && !footprints.SequenceEqual(FootprintChoices))
            {
                Swap(nameof(FootprintChoices), nameof(SelectedFootprint), () => FootprintChoices = footprints);
            }
            OnPropertyChanged(nameof(SelectedMounting));
            OnPropertyChanged(nameof(MountingDescription));
            OnPropertyChanged(nameof(SelectedFootprint));
        }
        finally
        {
            _refreshing = false;
        }
    }

    private void Refresh()
    {
        Tray.Clear();
        if (Editor is { Analysis: { } analysis, Layout: { } layout })
        {
            foreach (var id in analysis.Unplaced)
            {
                if (_schematic.Project.Schematic.Find(id) is not { } c) continue;
                Tray.Add(new TrayItem(id, c.Designator, c.Value, BoardAnalysis.FootprintOf(_schematic.Project, layout, c)?.Name ?? "?"));
            }
        }
        OnPropertyChanged(nameof(TrayIsEmpty));
        OnPropertyChanged(nameof(LayoutName));
        OnPropertyChanged(nameof(BoardColumns));
        OnPropertyChanged(nameof(BoardRows));
        OnPropertyChanged(nameof(BoardSize));
        OnPropertyChanged(nameof(HasPartSelection));
        OnPropertyChanged(nameof(SelectedPartTitle));
        OnPropertyChanged(nameof(HasPartsSelection));
        OnPropertyChanged(nameof(HasSeveralParts));
        OnPropertyChanged(nameof(SelectionTitle));
        RefreshChoices();
        OnPropertyChanged(nameof(SelectedPartLocked));
        OnPropertyChanged(nameof(Progress));
        OnPropertyChanged(nameof(Scene));
        if (IsPcb) RefreshRules();
        else OnPropertyChanged(nameof(HasLinks));
    }
}
