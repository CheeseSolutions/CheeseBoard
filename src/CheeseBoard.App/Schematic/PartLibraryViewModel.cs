using System.Collections.ObjectModel;
using CheeseBoard.Core.Library;
using CommunityToolkit.Mvvm.ComponentModel;

namespace CheeseBoard.App.Schematic;

/// <summary>The parts panel: the built-in parts, filtered by a search text.</summary>
public sealed partial class PartLibraryViewModel : ObservableObject
{
    private readonly IReadOnlyList<Part> _all;

    public PartLibraryViewModel(IReadOnlyList<Part> parts)
    {
        _all = parts;
        Filter();
    }

    public ObservableCollection<Part> Parts { get; } = [];

    [ObservableProperty]
    public partial string Search { get; set; } = "";

    partial void OnSearchChanged(string value) => Filter();

    private void Filter()
    {
        var words = Search.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        Parts.Clear();
        foreach (var part in _all.Where(p => words.All(w => Matches(p, w))))
        {
            Parts.Add(part);
        }
    }

    private static bool Matches(Part part, string word) =>
        part.Name.Contains(word, StringComparison.OrdinalIgnoreCase)
        || part.Category.Contains(word, StringComparison.OrdinalIgnoreCase)
        || part.DefaultValue.Contains(word, StringComparison.OrdinalIgnoreCase)
        || part.Keywords.Any(k => k.Contains(word, StringComparison.OrdinalIgnoreCase));
}
