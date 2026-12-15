using System.Collections.Immutable;
using System.Collections.ObjectModel;
using CheeseBoard.App.Schematic;
using CheeseBoard.Core.Documents;
using CheeseBoard.Core.Editing;
using CheeseBoard.Core.Library;
using CheeseBoard.Scripting;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace CheeseBoard.App.Scripts;

/// <summary>A macro in the menus.</summary>
/// <param name="Name">What it is called.</param>
/// <param name="File">Its file, or null for an example.</param>
public sealed record MacroItem(string Name, string? File);

/// <summary>What the script editor works on: the text, and what its button does with it.</summary>
public sealed class ScriptSession
{
    public required string Name { get; set; }

    public required bool IsMacro { get; init; }

    public required string Code { get; init; }

    /// <summary>A new one, not kept anywhere yet.</summary>
    public bool IsNew { get; set; }

    /// <summary>Of a part's script: the part as it is now, to show; null until the script made one.</summary>
    public Part? Part { get; set; }
}

/// <summary>How a run went.</summary>
/// <param name="Output">What it printed.</param>
/// <param name="Error">Why it failed, or null.</param>
public sealed record ScriptResult(IReadOnlyList<string> Output, string? Error);

/// <summary>
/// Scripts in the app: the user's macros (files in a folder) run on the open document, parts made by scripts, and which
/// scripts of a project from elsewhere may run. The window supplies the editor and the dialogs.
/// </summary>
public sealed partial class ScriptsViewModel : ObservableObject
{
    private const string NewMacro = "// Changes the open circuit; one run is one undo step. Ctrl+Space lists what there is.\nforeach (var part in Parts)\n{\n    Print(part);\n}\n";

    private const string NewPart = "// Describes a part; Build adds it to your parts. Ctrl+Space lists what there is.\nPart(\"My part\", prefix: \"U\", value: \"\");\n\nPin(\"1\", \"IN\", Left, Input);\nPin(\"2\", \"OUT\", Right, Output);\nPin(\"3\", \"GND\", Bottom);\nFootprint(\"dip-8-w3\");\n\n// Runs while simulating: OUT follows IN.\nStep(p =>\n{\n    p[\"OUT\"] = p[\"IN\"];\n});\n";

    // More would freeze the window; a macro that prints this much has gone wrong.
    private const int MostLines = 2000;

    private readonly SchematicEditor _editor;
    private readonly PartLibraryViewModel _library;
    private readonly MacroFolder? _folder;
    private readonly ScriptTrust _trust;
    private ImmutableArray<SchematicComponent> _checkedComponents = [];
    private ImmutableArray<Part> _checkedLibrary = [];
    private Action? _stop;

    /// <param name="editor">The open schematic.</param>
    /// <param name="library">The parts panel.</param>
    /// <param name="folder">Where the user's macros are; null for nowhere (tests).</param>
    /// <param name="trust">Which scripts may run.</param>
    public ScriptsViewModel(SchematicEditor editor, PartLibraryViewModel library, MacroFolder? folder, ScriptTrust trust)
    {
        (_editor, _library, _folder, _trust) = (editor, library, folder, trust);
        _editor.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(SchematicEditor.History)) _dismissed = false;
            if (e.PropertyName is nameof(SchematicEditor.Project) or nameof(SchematicEditor.History)) CheckTrust();
            if (e.PropertyName == nameof(SchematicEditor.SelectedComponent)) EditSelectedCommand.NotifyCanExecuteChanged();
        };
        CheckTrust();
    }

    /// <summary>What was done, for the status bar.</summary>
    [ObservableProperty]
    public partial string? Message { get; private set; }

    /// <summary>Opens the script editor.</summary>
    internal Action<ScriptSession>? OpenEditor { get; set; }

    /// <summary>Shows what a macro run from the ribbon printed (its name, the lines).</summary>
    internal Func<string, IReadOnlyList<string>, Task>? ShowOutput { get; set; }

    /// <summary>Asks for a macro's name (a suggestion); null to leave it.</summary>
    internal Func<string, Task<string?>>? AskName { get; set; }

    /// <summary>Asks before a macro is replaced or deleted (question, detail, action).</summary>
    internal Func<string, string, string, Task<bool>>? Confirm { get; set; }

    /// <summary>Shows the scripts of parts and asks whether they may run.</summary>
    internal Func<IReadOnlyList<Part>, Task<bool>>? AskTrust { get; set; }

    /// <summary>Raised when scripts were allowed to run: a running simulation starts anew.</summary>
    public event Action? Trusted;

    // ---- Macros ----

    /// <summary>The user's macros, read anew each time a menu opens.</summary>
    public IReadOnlyList<MacroItem> Mine()
    {
        try
        {
            return [.. (_folder?.Files() ?? []).Select(f => new MacroItem(Path.GetFileNameWithoutExtension(f), f))];
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Message = $"Could not read your macros: {e.Message}";
            return [];
        }
    }

    /// <summary>The macros that come with the app.</summary>
    public IReadOnlyList<MacroItem> Examples { get; } = [.. ScriptExample.All.Where(e => e.IsMacro).Select(e => new MacroItem(e.Name, null))];

    /// <summary>The parts that come with the app as scripts, to start from.</summary>
    public IReadOnlyList<ScriptExample> PartExamples { get; } = [.. ScriptExample.All.Where(e => !e.IsMacro)];

    /// <summary>The folder of the user's macros.</summary>
    public string? Folder => _folder?.Path;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(StopCommand), nameof(RunCommand))]
    public partial bool IsRunning { get; private set; }

    [RelayCommand(CanExecute = nameof(IsRunning))]
    private void Stop() => _stop?.Invoke();

    /// <summary>Runs a macro from the menu.</summary>
    [RelayCommand(CanExecute = nameof(CanRun))]
    private async Task RunAsync(MacroItem macro)
    {
        if (CodeOf(macro) is not { } code) return;
        var result = await RunMacroAsync(macro.Name, code);
        if (result.Error is { } error) Message = $"{macro.Name}: {error}";
        var lines = result.Error is null ? result.Output : [.. result.Output, "Failed: " + result.Error];
        if (lines.Count > 0 && ShowOutput is not null) await ShowOutput(macro.Name, lines);
    }

    private bool CanRun(MacroItem? macro) => !IsRunning;

    private string? CodeOf(MacroItem macro)
    {
        if (macro.File is null) return ScriptExample.All.First(e => e.IsMacro && e.Name == macro.Name).Code;
        try
        {
            return File.ReadAllText(macro.File);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Message = $"Could not read {macro.Name}: {e.Message}";
            return null;
        }
    }

    /// <summary>Runs a macro's text on the open document, off the UI thread. What it changes is one undo step.</summary>
    internal async Task<ScriptResult> RunMacroAsync(string name, string code)
    {
        if (IsRunning) return new([], "another macro is running: stop it first");
        var (project, selection) = (_editor.Project, _editor.Selection);
        var output = new List<string>();
        using var stop = new CancellationTokenSource();
        _stop = stop.Cancel;
        IsRunning = true;
        try
        {
            var changed = await Task.Run(() => ScriptHost.RunMacro(code, project, selection, Print, stop.Token), CancellationToken.None);
            if (!ReferenceEquals(project, _editor.Project)) return new(output, "the document changed while it ran, so its changes were dropped: run it again");
            if (!ReferenceEquals(changed, project)) _editor.Do(new Edit($"Run {name}", _ => changed));
            Message = $"{name} ran";
            return new(output, null);
        }
        catch (ScriptException e)
        {
            return new(output, e.Message);
        }
        catch (OperationCanceledException)
        {
            return new(output, "stopped");
        }
        finally
        {
            _stop = null;
            IsRunning = false;
        }

        void Print(string line)
        {
            if (output.Count < MostLines) output.Add(line);
            else if (output.Count == MostLines) output.Add("… and more");
        }
    }

    [RelayCommand]
    private void AddMacro() => OpenEditor?.Invoke(new() { Name = "New macro", IsMacro = true, Code = NewMacro, IsNew = true });

    /// <summary>Opens a macro in the editor; an example as a new one.</summary>
    [RelayCommand]
    private void EditMacro(MacroItem macro)
    {
        if (CodeOf(macro) is { } code) OpenEditor?.Invoke(new() { Name = macro.Name, IsMacro = true, Code = code, IsNew = macro.File is null });
    }

    [RelayCommand]
    private async Task DeleteMacroAsync(MacroItem macro)
    {
        if (macro.File is null || Confirm is null || !await Confirm($"Delete the macro {macro.Name}?", "This cannot be undone.", "Delete")) return;
        try
        {
            File.Delete(macro.File);
            Message = $"Deleted {macro.Name}";
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Message = $"Could not delete {macro.Name}: {e.Message}";
        }
    }

    /// <summary>Saves a macro from the editor, asking for a name if it is new. Returns false if it was not saved.</summary>
    internal async Task<bool> SaveMacroAsync(ScriptSession session, string code)
    {
        if (_folder is null) return false;
        if (session.IsNew)
        {
            if (AskName is null || (await AskName(session.Name))?.Trim() is not { Length: > 0 } name) return false;
            var file = _folder.FileOf(name);
            if (File.Exists(file) && (Confirm is null || !await Confirm($"Replace {Path.GetFileNameWithoutExtension(file)}?", "There is a macro of this name already.", "Replace"))) return false;
            session.Name = name;
        }
        try
        {
            session.Name = Path.GetFileNameWithoutExtension(_folder.Save(session.Name, code));
            session.IsNew = false;
            Message = $"Saved {session.Name}";
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Message = $"Could not save {session.Name}: {e.Message}";
            return false;
        }
    }

    // ---- Parts ----

    /// <summary>Opens the editor on a new part, from an example or from scratch.</summary>
    [RelayCommand]
    private void AddPart(ScriptExample? example) =>
        OpenEditor?.Invoke(new() { Name = example?.Name ?? "New part", IsMacro = false, Code = example?.Code ?? NewPart, IsNew = true });

    /// <summary>Opens the script a part was made by.</summary>
    [RelayCommand(CanExecute = nameof(HasScript))]
    private void EditPart(Part part) => OpenEditor?.Invoke(new() { Name = part.Name, IsMacro = false, Code = part.Script!, Part = part });

    private static bool HasScript(Part? part) => part?.Script is not null;

    /// <summary>Whether the selected component's part was made by a script.</summary>
    public bool IsSelectedScripted => HasScript(SelectedPart);

    private Part? SelectedPart => _editor.SelectedComponent is { } c ? _editor.Project.FindPart(c.PartId) : null;

    [RelayCommand(CanExecute = nameof(IsSelectedScripted))]
    private void EditSelected()
    {
        if (SelectedPart is { Script: not null } part) EditPart(part);
    }

    /// <summary>
    /// Runs a part's script and puts the part where it belongs: a new one into the user's parts, a changed one wherever
    /// it was (the user's parts, the open project).
    /// </summary>
    internal async Task<ScriptResult> BuildPartAsync(ScriptSession session, string code)
    {
        Part made;
        try
        {
            made = await Task.Run(() => ScriptHost.MakePart(code));
        }
        catch (ScriptException e)
        {
            return new([], e.Message);
        }
        if (session.Part is { } before)
        {
            // It stays the same part, also under another name.
            made = made with { Id = before.Id };
        }
        else if (_library.Mine.Parts.FirstOrDefault(p => p.Id == made.Id) is { } other)
        {
            return new([], $"you have a part called {other.Name} already: give this one another name, or edit that one");
        }
        // Whoever built it has seen it.
        Keep(code);
        var done = new List<string>();
        if (session.Part is null || _library.Mine.Parts.Any(p => p.Id == made.Id))
        {
            if (!_library.AddMine(made)) return new([], _library.Message);
            done.Add("your parts");
        }
        if (session.Part is not null && _editor.Project.FindPart(made.Id) is { } present)
        {
            if (present != made) _editor.Do(new Edit($"Change {made.Name}", p => p.WithPart(made)));
            done.Add("this project");
        }
        (session.Part, session.Name, session.IsNew) = (made, made.Name, false);
        CheckTrust();
        Message = done.Count > 0 ? $"{made.Name} is in {string.Join(" and ", done)}" : $"{made.Name} is no longer in this project or your parts";
        return new([], null);
    }

    // ---- Trust ----

    private bool _dismissed;

    /// <summary>The parts of the open circuit whose scripts came from elsewhere and do not run.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AsksTrust), nameof(TrustQuestion))]
    public partial ImmutableArray<Part> Untrusted { get; private set; } = [];

    /// <summary>Whether the bar about them is shown.</summary>
    public bool AsksTrust => !Untrusted.IsEmpty && !_dismissed;

    public string TrustQuestion => Untrusted.Length switch
    {
        0 => "",
        1 => $"{Untrusted[0].Name} is programmed by a script from elsewhere. It stays idle in simulations until you allow it to run.",
        var n => $"{n} parts ({string.Join(", ", Untrusted.Select(p => p.Name))}) are programmed by scripts from elsewhere. They stay idle in simulations until you allow them to run.",
    };

    private void CheckTrust()
    {
        var project = _editor.Project;
        if (_checkedComponents == project.Schematic.Components && _checkedLibrary == project.Library && Untrusted.All(p => !_trust.IsTrusted(p.Script!)))
        {
            OnPropertyChanged(nameof(AsksTrust));
            return;
        }
        (_checkedComponents, _checkedLibrary) = (project.Schematic.Components, project.Library);
        Untrusted = [.. ScriptHost.Programmed(project).Where(p => !_trust.IsTrusted(p.Script!))];
    }

    /// <summary>Shows the scripts; if the user allows them, they run from now on.</summary>
    [RelayCommand]
    private async Task ReviewAsync()
    {
        var parts = Untrusted;
        if (parts.IsEmpty || AskTrust is null || !await AskTrust(parts)) return;
        foreach (var part in parts) Keep(part.Script!);
        CheckTrust();
        Message = parts.Length == 1 ? $"{parts[0].Name} runs from now on" : $"{parts.Length} parts run from now on";
        Trusted?.Invoke();
    }

    /// <summary>Puts the bar away for this document.</summary>
    [RelayCommand]
    private void Dismiss()
    {
        _dismissed = true;
        OnPropertyChanged(nameof(AsksTrust));
    }

    private void Keep(string code)
    {
        try
        {
            _trust.Trust(code);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Message = $"Allowed until you close CheeseBoard; it could not be remembered: {e.Message}";
        }
    }
}
