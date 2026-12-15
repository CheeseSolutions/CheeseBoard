using System.Collections.ObjectModel;
using CheeseBoard.Core.Documents;
using CheeseBoard.Core.Editing;
using CheeseBoard.Core.Persistence;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace CheeseBoard.App.Schematic;

/// <summary>A snippet in the panel.</summary>
/// <param name="Snippet">The piece of circuit.</param>
/// <param name="Description">A line about it.</param>
/// <param name="File">Its file, or null for a built-in one.</param>
public sealed record SnippetItem(Project Snippet, string Description, string? File)
{
    public string Name => Snippet.Name;
}

/// <summary>The snippets panel: the built-in ones and the user's, putting one into the drawing, and saving the selection as one.</summary>
public sealed partial class SnippetsViewModel : ObservableObject
{
    private readonly SchematicEditor _editor;
    private readonly SnippetFolder? _folder;
    private readonly string _appVersion;

    /// <param name="editor">The open schematic.</param>
    /// <param name="folder">Where the user's are kept; null for nowhere (tests).</param>
    /// <param name="appVersion">The app's version, for the files it writes.</param>
    public SnippetsViewModel(SchematicEditor editor, SnippetFolder? folder, string appVersion)
    {
        (_editor, _folder, _appVersion) = (editor, folder, appVersion);
        _editor.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(SchematicEditor.Selection)) SaveSelectionCommand.NotifyCanExecuteChanged();
        };
        Reload();
    }

    public ObservableCollection<SnippetItem> Items { get; } = [];

    /// <summary>The panel's tab: 0 parts, 1 snippets.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsOpen), nameof(IsClosed))]
    public partial int Tab { get; set; }

    // A file someone put into the folder in the meantime shows up.
    partial void OnTabChanged(int value)
    {
        if (value == 1) Reload();
    }

    public bool IsOpen => Tab == 1;

    public bool IsClosed => !IsOpen;

    /// <summary>What was done, for the status bar.</summary>
    [ObservableProperty]
    public partial string? Message { get; private set; }

    /// <summary>Asks for a name (a suggestion); null to leave it.</summary>
    internal Func<string, Task<string?>>? AskName { get; set; }

    /// <summary>Asks before a snippet is replaced or deleted (question, detail, action).</summary>
    internal Func<string, string, string, Task<bool>>? Confirm { get; set; }

    private void Reload()
    {
        IReadOnlyList<string> problems = [];
        IReadOnlyList<(string File, Project Snippet)> mine = [];
        try
        {
            if (_folder is not null) mine = _folder.Load(out problems);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            problems = [e.Message];
        }
        Items.Clear();
        foreach (var (file, snippet) in mine) Items.Add(new(snippet, Describe(snippet), file));
        foreach (var (snippet, description) in BuiltInSnippets.All) Items.Add(new(snippet, description, null));
        if (problems.Count > 0) Message = $"Could not read a snippet: {problems[0]}";
    }

    private static string Describe(Project snippet)
    {
        var parts = snippet.Schematic.Components.Length;
        return (parts == 1 ? "1 part" : $"{parts} parts") + (snippet.Layouts.IsEmpty ? "" : ", with its board layout");
    }

    /// <summary>Puts a snippet into the drawing, near a point, and selects it.</summary>
    public void Insert(SnippetItem item, Core.Geometry.Point near)
    {
        if (_editor.Insert(item.Snippet, near)) Message = $"Added {item.Name}: drag it where you want it";
    }

    [RelayCommand(CanExecute = nameof(CanSaveSelection))]
    private async Task SaveSelectionAsync()
    {
        if (Snippets.Take(_editor.Project, _editor.Selection, "Snippet") is not { } snippet || _folder is null || AskName is null) return;
        if ((await AskName(""))?.Trim() is not { Length: > 0 } name) return;
        var file = _folder.FileOf(name);
        if (File.Exists(file) && (Confirm is null || !await Confirm($"Replace {Path.GetFileNameWithoutExtension(file)}?", "There is a snippet of this name already.", "Replace"))) return;
        try
        {
            _folder.Save(snippet with { Name = name }, _appVersion);
            Reload();
            Message = $"Saved {name} to your snippets";
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Message = $"Could not save the snippet: {e.Message}";
        }
    }

    private bool CanSaveSelection() => !_editor.Selection.Components.IsEmpty;

    [RelayCommand(CanExecute = nameof(CanDelete))]
    private async Task DeleteAsync(SnippetItem item)
    {
        if (item.File is null || Confirm is null || !await Confirm($"Delete the snippet {item.Name}?", "Circuits it was used in keep their copy. This cannot be undone.", "Delete")) return;
        try
        {
            File.Delete(item.File);
            Reload();
            Message = $"Deleted {item.Name}";
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Message = $"Could not delete the snippet: {e.Message}";
        }
    }

    private static bool CanDelete(SnippetItem? item) => item?.File is not null;
}
