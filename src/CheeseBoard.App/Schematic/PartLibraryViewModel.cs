using System.Collections.ObjectModel;
using CheeseBoard.Core.Library;
using CommunityToolkit.Mvvm.ComponentModel;

namespace CheeseBoard.App.Schematic;

/// <summary>A part on the ribbon with its short caption.</summary>
public sealed record QuickPart(Part Part, string Label);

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
        new(BuiltInParts.VoltageSource(), "DC source"), new(BuiltInParts.SignalSource(), "Signal"),
    ];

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
