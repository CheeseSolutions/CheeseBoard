using System.Collections.Immutable;
using System.Collections.ObjectModel;
using CheeseBoard.Core.Documents;
using CheeseBoard.Core.Layouts;
using CheeseBoard.Core.Library;
using CheeseBoard.Core.Persistence;
using CheeseBoard.Formats;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace CheeseBoard.App.Schematic;

/// <summary>A part on the ribbon with its short caption.</summary>
public sealed record QuickPart(Part Part, string Label);

/// <summary>
/// The parts panel: the built-in parts, the user's own and those of the open project, filtered by a search text; and
/// importing parts. The window supplies the file dialog and the choice of parts.
/// </summary>
public sealed partial class PartLibraryViewModel : ObservableObject
{
    private const string AllParts = "All parts";
    private const string BuiltIn = "Built in";
    private const string MyParts = "My parts";
    private const string InProject = "In this project";

    private readonly IReadOnlyList<Part> _all;
    private readonly UserLibraryFile? _file;
    private readonly Func<Project> _project;
    private ImmutableArray<Part> _projectParts = [];

    /// <param name="parts">The built-in parts.</param>
    /// <param name="file">Where the user's own parts are kept; null to keep them in memory only.</param>
    /// <param name="project">The open project.</param>
    public PartLibraryViewModel(IReadOnlyList<Part> parts, UserLibraryFile? file = null, Func<Project>? project = null)
    {
        _all = parts;
        _file = file;
        _project = project ?? (() => Project.Empty);
        try
        {
            if (file is not null) Mine = file.Load();
        }
        catch (Exception e) when (e is ProjectFileException or IOException or UnauthorizedAccessException)
        {
            Message = e.Message;
        }
        Filter();
    }

    public ObservableCollection<Part> Parts { get; } = [];

    /// <summary>The user's own parts and footprints.</summary>
    public UserLibrary Mine { get; private set; } = UserLibrary.Empty;

    /// <summary>What an import or a change did, for the status bar.</summary>
    [ObservableProperty]
    public partial string? Message { get; private set; }

    public IReadOnlyList<string> Sources { get; } = [AllParts, BuiltIn, MyParts, InProject];

    /// <summary>Which parts the panel lists.</summary>
    [ObservableProperty]
    public partial string Source { get; set; } = AllParts;

    partial void OnSourceChanged(string value) => Filter();

    public bool IsEmpty => Parts.Count == 0;

    public string EmptyText => Source == MyParts && Mine.Parts.IsEmpty
        ? "No parts of your own yet. Import brings them in from KiCad libraries and SPICE model files."
        : "No part matches.";

    /// <summary>Asks for the files to import.</summary>
    internal Func<Task<IReadOnlyList<string>>>? PickImportPaths { get; set; }

    /// <summary>Asks which of the parts read to keep; null to keep none of it.</summary>
    internal Func<PartImport, Task<IReadOnlyList<Part>?>>? ChooseParts { get; set; }

    [RelayCommand]
    private async Task ImportAsync()
    {
        if (PickImportPaths is null || await PickImportPaths() is not { Count: > 0 } paths) return;
        PartImport import;
        try
        {
            import = await Task.Run(() => PartImport.Read(paths));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Message = $"Could not import: {e.Message}";
            return;
        }
        if (import.Parts.IsEmpty && import.Footprints.IsEmpty)
        {
            Message = import.Notes.IsEmpty ? "There are no parts in it" : import.Notes[0];
            return;
        }
        var chosen = ChooseParts is null ? import.Parts : await ChooseParts(import);
        if (chosen is null || !Change(l => l.With(chosen, import.Footprints))) return;
        if (chosen.Count > 0)
        {
            Search = "";
            Source = MyParts;
        }
        Filter();
        Message = $"Added {Count(chosen.Count, "part")}{(import.Footprints.IsEmpty ? "" : $" and {Count(import.Footprints.Length, "footprint")}")} to your parts";
    }

    private static string Count(int n, string what) => n == 1 ? $"1 {what}" : $"{n} {what}s";

    /// <summary>Keeps a part (of a project someone sent, say) in the user's own.</summary>
    [RelayCommand(CanExecute = nameof(CanKeep))]
    private void Keep(Part part)
    {
        if (Change(l => l.With([part], part.Footprint is { } f && f.StartsWith(CustomFootprint.Prefix, StringComparison.Ordinal) ? [f] : []))) Message = $"{part.Name} is in your parts now";
        Filter();
    }

    private bool CanKeep(Part? part) => part is not null && !_all.Any(p => p.Id == part.Id) && !Mine.Parts.Any(p => p.Id == part.Id);

    /// <summary>Puts a part made here into the user's own, or over the one of the same id.</summary>
    internal bool AddMine(Part part)
    {
        var done = Change(l => l.With([part], part.Footprint is { } f && f.StartsWith(CustomFootprint.Prefix, StringComparison.Ordinal) ? [f] : []));
        Filter();
        return done;
    }

    /// <summary>Removes a part from the user's own; projects that use it have their copy.</summary>
    [RelayCommand(CanExecute = nameof(CanRemove))]
    private void Remove(Part part)
    {
        if (Change(l => l.Without(part.Id))) Message = $"{part.Name} is no longer in your parts; projects that use it keep it";
        Filter();
    }

    private bool CanRemove(Part? part) => part is not null && Mine.Parts.Any(p => p.Id == part.Id);

    private bool Change(Func<UserLibrary, UserLibrary> change)
    {
        try
        {
            Mine = _file is null ? change(Mine) : _file.Update(change);
            KeepCommand.NotifyCanExecuteChanged();
            RemoveCommand.NotifyCanExecuteChanged();
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Message = $"Could not save your parts: {e.Message}";
            return false;
        }
    }

    /// <summary>The open project changed: its parts are listed too.</summary>
    internal void ProjectChanged()
    {
        if (_projectParts == _project().Library) return;
        _projectParts = _project().Library;
        Filter();
    }

    /// <summary>The parts on the ribbon, with their short captions.</summary>
    public IReadOnlyList<QuickPart> Quick => field ??= [.. QuickParts
        .Select(q => (Part: _all.FirstOrDefault(p => p.Id == q.Part.Id), q.Label))
        .Where(q => q.Part is not null)
        .Select(q => new QuickPart(q.Part!, q.Label))];

    private static readonly QuickPart[] QuickParts =
    [
        new(BuiltInParts.Resistor(), "Resistor"), new(BuiltInParts.Potentiometer(), "Pot"), new(BuiltInParts.Capacitor(), "Cap"),
        new(BuiltInParts.ElectrolyticCapacitor(), "Electro"), new(BuiltInParts.Diode(BuiltInParts.DiodeKind.Rectifier), "Diode"),
        new(BuiltInParts.Diode(BuiltInParts.DiodeKind.Led), "LED"), new(BuiltInParts.Bjt(pnp: false), "NPN"), new(BuiltInParts.Bjt(pnp: true), "PNP"),
        new(BuiltInParts.Jfet(pChannel: false), "JFET"), new(BuiltInParts.OpAmp(), "Op-amp"), new(BuiltInParts.Triode(), "Triode"),
        new(BuiltInParts.VoltageSource(), "DC"), new(BuiltInParts.SignalSource(), "Signal"),
    ];

    [ObservableProperty]
    public partial string Search { get; set; } = "";

    partial void OnSearchChanged(string value) => Filter();

    private void Filter()
    {
        var words = Search.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        Parts.Clear();
        var foreign = _projectParts.Where(p => !_all.Any(b => b.Id == p.Id));
        IEnumerable<Part> listed = Source switch
        {
            BuiltIn => _all,
            MyParts => Mine.Parts,
            InProject => _projectParts,
            _ => [.. _all, .. Mine.Parts, .. foreign.Where(p => !Mine.Parts.Any(m => m.Id == p.Id))],
        };
        foreach (var part in listed.Where(p => words.All(w => Matches(p, w))))
        {
            Parts.Add(part);
        }
        OnPropertyChanged(nameof(IsEmpty));
        OnPropertyChanged(nameof(EmptyText));
    }

    internal static bool Matches(Part part, string word) =>
        part.Name.Contains(word, StringComparison.OrdinalIgnoreCase)
        || part.Category.Contains(word, StringComparison.OrdinalIgnoreCase)
        || part.DefaultValue.Contains(word, StringComparison.OrdinalIgnoreCase)
        || part.Keywords.Any(k => k.Contains(word, StringComparison.OrdinalIgnoreCase));
}
