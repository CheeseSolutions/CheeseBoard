using System.Collections.ObjectModel;
using CheeseBoard.Core.Library;
using CheeseBoard.Formats;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace CheeseBoard.App.Schematic;

/// <summary>A part offered for import.</summary>
public sealed partial class ImportItem(Part part, bool ticked) : ObservableObject
{
    public Part Part { get; } = part;

    [ObservableProperty]
    public partial bool IsTicked { get; set; } = ticked;

    public string Detail => Part.Description.Length > 0 ? Part.Description : $"{Part.Symbol.Pins.Length} pins";

    public string Simulated => Part.Spice is null ? "not simulated" : "";
}

/// <summary>The choice of parts to import. A few are all ticked to begin with; of a whole library the user picks.</summary>
public sealed partial class ImportViewModel : ObservableObject
{
    /// <summary>Up to this many parts start ticked.</summary>
    public const int TickAllUpTo = 25;

    private readonly List<ImportItem> _items;
    private readonly int _footprints;
    private bool _many;

    public ImportViewModel(PartImport import)
    {
        _items = [.. import.Parts.Select(p => new ImportItem(p, import.Parts.Length <= TickAllUpTo))];
        _footprints = import.Footprints.Length;
        Notes = string.Join('\n', import.Notes);
        foreach (var item in _items)
        {
            item.PropertyChanged += (_, _) =>
            {
                if (!_many) NotifyTicked();
            };
        }
        Filter();
    }

    public ObservableCollection<ImportItem> Shown { get; } = [];

    public string Title => _items.Count == 0 ? $"{Count(_footprints, "footprint")} found"
        : $"{Count(_items.Count, "part")}{(_footprints > 0 ? $" and {Count(_footprints, "footprint")}" : "")} found";

    public string Notes { get; }

    public bool HasNotes => Notes.Length > 0;

    [ObservableProperty]
    public partial string Search { get; set; } = "";

    partial void OnSearchChanged(string value) => Filter();

    public IReadOnlyList<Part> Ticked => [.. _items.Where(i => i.IsTicked).Select(i => i.Part)];

    public bool CanAdd => _footprints > 0 || _items.Any(i => i.IsTicked);

    public string AddText => _items.Count(i => i.IsTicked) is > 0 and var n ? $"Add {Count(n, "part")}" : _footprints > 0 ? $"Add {Count(_footprints, "footprint")}" : "Add";

    [RelayCommand]
    private void TickShown(bool ticked)
    {
        _many = true;
        foreach (var item in Shown) item.IsTicked = ticked;
        _many = false;
        NotifyTicked();
    }

    private void NotifyTicked()
    {
        OnPropertyChanged(nameof(CanAdd));
        OnPropertyChanged(nameof(AddText));
    }

    private void Filter()
    {
        var words = Search.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        Shown.Clear();
        foreach (var item in _items.Where(i => words.All(w => PartLibraryViewModel.Matches(i.Part, w)))) Shown.Add(item);
    }

    private static string Count(int n, string what) => n == 1 ? $"1 {what}" : $"{n} {what}s";
}
