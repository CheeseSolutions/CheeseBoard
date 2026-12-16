using CheeseBoard.Core.Documents;

namespace CheeseBoard.Core.Layouts;

/// <summary>
/// The insulation colours of a layout's jumpers. On a breadboard they tell the net: black is ground, red the supply, and the
/// wires of any other net share one colour. Elsewhere they only tell neighbours apart.
/// </summary>
public static class WireColours
{
    private static readonly string[] Palette = ["#d8423a", "#2f6fd6", "#2e9e4f", "#e0a12a", "#8a49c9", "#222222"];

    // Without red and black.
    private static readonly string[] Signals = ["#2f6fd6", "#2e9e4f", "#e0a12a", "#8a49c9", "#e8e8e8", "#e07b2a", "#4fb7c9", "#d65fa0"];

    /// <summary>The colour at a place in the palette.</summary>
    public static string At(int index) => Palette[index % Palette.Length];

    /// <summary>The colour of an off-board part's wire from its name: plus or a jack's tip red, minus or its sleeve black, others in turn.</summary>
    public static string OfLead(string label, int index) => label switch
    {
        "+" or "T" => Palette[0],
        "-" or "S" => Palette[^1],
        _ => At(index + 1),
    };

    /// <summary>Each jumper's colour (hex), by its id.</summary>
    public static IReadOnlyDictionary<ElementId, string> Of(Layout layout, BoardAnalysis analysis)
    {
        var jumpers = layout.Wires.OfType<Jumper>().ToList();
        var colours = new Dictionary<ElementId, string>();
        if (layout.Kind != LayoutKind.Breadboard)
        {
            for (var i = 0; i < jumpers.Count; ++i) colours[jumpers[i].Id] = At(i);
            return colours;
        }
        var (plus, minus) = Breadboard.RailNets(analysis.Nets.Select(n => (n.Name, n.PinCount)));
        // By first use, so the nets one sees get different colours as long as there are any.
        var seen = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var jumper in jumpers)
        {
            var net = analysis.NetsAt(jumper.A).Order(StringComparer.Ordinal).FirstOrDefault();
            colours[jumper.Id] = net is null ? "#9aa0a8"
                : net == minus ? "#222222"
                : net == plus ? "#d8423a"
                : seen.TryGetValue(net, out var known) ? known
                : seen[net] = Signals[seen.Count % Signals.Length];
        }
        return colours;
    }
}
