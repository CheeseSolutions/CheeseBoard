using CheeseBoard.Core.Documents;
using CheeseBoard.Core.Library;

namespace CheeseBoard.Core.Layouts;

/// <summary>
/// A way to mount a part: lying flat or standing up, its shaft up or along the board, or off the board on wires. Each is a
/// footprint, so a layout stores nothing but that.
/// </summary>
/// <param name="Name">Short, for a list ("Standing up").</param>
/// <param name="Footprint">The footprint's id.</param>
/// <param name="Description">What speaks for it.</param>
public sealed record Mounting(string Name, string Footprint, string Description)
{
    public const string OffBoardName = "Off the board, on wires";

    /// <summary>Whether the part is elsewhere (in a panel, say) and only its wires come to the board.</summary>
    public bool IsOffBoard => Footprint.StartsWith(Footprints.WiresPrefix, StringComparison.Ordinal);

    /// <summary>The ways a component can be mounted on a kind of board, the usual one first and off the board last.</summary>
    public static IReadOnlyList<Mounting> For(Part part, SchematicComponent component, LayoutKind board)
    {
        var usual = Footprints.DefaultFor(part, component);
        var kind = (part.Spice ?? BuiltInParts.Find(part.Id)?.Spice)?.Kind;
        var pins = part.Symbol.Pins.Length;
        var ways = new List<Mounting>();
        if (AxialKindOf(usual) is { } axial)
        {
            ways.Add(new("Lying flat", usual, "Low and sturdy, and other wires can cross under it"));
            ways.Add(new("Standing up", $"axial-{axial}-standing-1", "Takes two neighbouring holes: saves room, but nothing crosses under it"));
        }
        else if (usual.StartsWith("radial-cp-", StringComparison.Ordinal))
        {
            ways.Add(new("Standing up", usual, "The usual way, takes the least room"));
            ways.Add(new("Lying down", usual + Footprints.LyingSuffix, "For flat enclosures: the leads are bent and the can lies on the board"));
        }
        else if (usual == "to220")
        {
            ways.Add(new("Standing up", usual, "Takes the least room, and a heatsink can be screwed on"));
            ways.Add(new("Lying down", usual + Footprints.LyingSuffix, "For flat enclosures: the leads are bent and the metal back lies on the board"));
        }
        else if (kind == SpiceKind.Potentiometer)
        {
            var dual = pins > 3;
            if (!dual) ways.Add(new("Trimmer", "trimpot-inline", "Set with a screwdriver"));
            ways.Add(new("Pot, shaft up", dual ? "pot-16mm-dual" : "pot-16mm", "It lies in the board's plane and the shaft points up: the board sits behind the panel"));
            ways.Add(new("Pot, shaft sideways", dual ? "pot-16mm-dual-standing" : "pot-16mm-standing", "It stands on its pins and the shaft goes out over the board's edge"));
        }
        else if (!usual.StartsWith(Footprints.WiresPrefix, StringComparison.Ordinal))
        {
            ways.Add(new("On the board", usual, ""));
        }
        else if (kind is not (SpiceKind.VoltageSource or SpiceKind.SignalSource) && part.ReferencePrefix == "SW" && pins is 2 or 3)
        {
            ways.Add(new("On the board", "switch-1pdt", "A toggle switch soldered to the board"));
        }
        var off = Footprints.OffBoardFor(part, component);
        if (usual.StartsWith(Footprints.WiresPrefix, StringComparison.Ordinal))
        {
            if (pins is 2 or 3) ways.Add(new("Screw terminal", $"terminal-{pins}-p2", "Its wires come off again with a screwdriver"));
            if (pins is >= 2 and <= 8) ways.Add(new("Pin header", $"header-1x{pins}", "Its wires plug on"));
        }
        ways.Add(new(OffBoardName, off, "It is mounted elsewhere: each of its wires goes to any hole you like"));
        return [.. ways.Where(w => Footprints.Find(w.Footprint) is { } f
            && part.Symbol.Pins.All(pin => f.PadsFor(pin.Number, pin.Name).Count > 0)
            && (board != LayoutKind.Breadboard || Breadboard.Fits(f)))];
    }

    /// <summary>The way a footprint is: itself, or of the same kind in another size (a resistor on longer leads still lies flat).</summary>
    public static Mounting? Of(IReadOnlyList<Mounting> ways, string footprint) =>
        ways.FirstOrDefault(w => w.Footprint == footprint)
        ?? ways.FirstOrDefault(w => w.IsOffBoard && footprint.StartsWith(Footprints.WiresPrefix, StringComparison.Ordinal))
        ?? (AxialKindOf(footprint) is { } kind ? ways.FirstOrDefault(w => AxialKindOf(w.Footprint) == kind) : null);

    // "r" of "axial-r-4"; null for those that stand.
    private static string? AxialKindOf(string footprint) =>
        footprint.Split('-') is ["axial", var kind, not "standing", ..] ? kind : null;
}
