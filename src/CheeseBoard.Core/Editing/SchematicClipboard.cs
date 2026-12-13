using System.Collections.Immutable;
using System.Text.Json;
using CheeseBoard.Core.Documents;
using CheeseBoard.Core.Geometry;
using CheeseBoard.Core.Library;
using CheeseBoard.Core.Persistence;

namespace CheeseBoard.Core.Editing;

/// <summary>
/// Copy and paste of schematic items. A copy is a fragment (the items and the parts they use) written as JSON text, so
/// it travels through the system clipboard, also between windows and versions that read the same format.
/// </summary>
public static class SchematicClipboard
{
    /// <summary>The <c>format</c> of the clipboard text.</summary>
    public const string FormatName = "cheeseboard-clipboard";

    /// <summary>The selected items of a project as clipboard text, or null if nothing is selected.</summary>
    public static string? Copy(Project project, Selection selection)
    {
        if (selection.IsEmpty) return null;
        var s = project.Schematic;
        var components = s.Components.Where(c => selection.Contains(c.Id)).ToImmutableArray();
        var fragment = new Schematic(
            components,
            [.. s.Wires.Where(w => selection.Contains(w.Id))],
            [.. s.Labels.Where(l => selection.Contains(l.Id))],
            [.. s.Ports.Where(p => selection.Contains(p.Id))]);
        var library = components.Select(c => c.PartId).Distinct().Select(project.FindPart).OfType<Part>().ToImmutableArray();
        return JsonSerializer.Serialize(new ClipboardData(FormatName, ProjectFile.CurrentVersion, library, fragment), ProjectJsonContext.Default.ClipboardData);
    }

    /// <summary>Reads clipboard text written by <see cref="Copy"/>; false for anything else (plain text, a newer format).</summary>
    public static bool TryRead(string? text, out ImmutableArray<Part> library, out Schematic fragment)
    {
        library = [];
        fragment = Schematic.Empty;
        if (string.IsNullOrWhiteSpace(text) || !text.TrimStart().StartsWith('{') || !text.Contains(FormatName, StringComparison.Ordinal)) return false;
        try
        {
            var data = JsonSerializer.Deserialize(text, ProjectJsonContext.Default.ClipboardData);
            if (data is null || data.Format != FormatName || data.Version > ProjectFile.CurrentVersion) return false;
            // Every component's part must come along; otherwise the paste would leave a component without a symbol.
            if (data.Schematic.Components.Any(c => !data.Library.Any(p => p.Id == c.PartId))) return false;
            (library, fragment) = (data.Library, data.Schematic);
            return true;
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException or NotSupportedException)
        {
            return false;
        }
    }

    /// <summary>
    /// Pastes clipboard text so that the middle of the fragment lands on <paramref name="at"/> (snapped to
    /// <paramref name="grid"/>). The items get new ids; a designator already in use becomes the lowest free number of
    /// its prefix. Returns null if the text is not a CheeseBoard copy.
    /// </summary>
    /// <param name="pasted">What the paste adds, to select it.</param>
    public static Edit? Paste(string? text, Point at, long grid, out Selection pasted)
    {
        pasted = Selection.Empty;
        if (!TryRead(text, out var library, out var fragment)) return null;
        var bounds = Bounds(fragment);
        var offset = (at - bounds.Center).Snap(grid);
        var components = fragment.Components.Select(c => c with { Id = ComponentId.New(), Placement = c.Placement with { Offset = c.Placement.Offset + offset } }).ToImmutableArray();
        var wires = fragment.Wires.Select(w => w with { Id = ElementId.New(), A = w.A + offset, B = w.B + offset }).ToImmutableArray();
        var labels = fragment.Labels.Select(l => l with { Id = ElementId.New(), Position = l.Position + offset }).ToImmutableArray();
        var ports = fragment.Ports.Select(p => p with { Id = ElementId.New(), Position = p.Position + offset }).ToImmutableArray();
        pasted = new([.. components.Select(c => c.Id)], [.. wires.Select(w => w.Id), .. labels.Select(l => l.Id), .. ports.Select(p => p.Id)]);
        var count = components.Length + wires.Length + labels.Length + ports.Length;
        return new($"Paste {(count == 1 ? "1 item" : $"{count} items")}", p =>
        {
            foreach (var part in library.Where(part => p.FindPart(part.Id) is null)) p = p.WithPart(part);
            var taken = p.Schematic.Components.Select(c => c.Designator).ToHashSet();
            var renamed = components.Select(c =>
            {
                if (!c.Designator.EndsWith('?') && taken.Add(c.Designator)) return c;
                var prefix = p.FindPart(c.PartId)?.ReferencePrefix ?? c.Designator.TrimEnd('?', '0', '1', '2', '3', '4', '5', '6', '7', '8', '9');
                var n = 1;
                while (!taken.Add(prefix + n)) ++n;
                return c with { Designator = prefix + n };
            }).ToList();
            var s = p.Schematic;
            return p with
            {
                Schematic = s with
                {
                    Components = s.Components.AddRange(renamed),
                    Wires = s.Wires.AddRange(wires),
                    Labels = s.Labels.AddRange(labels),
                    Ports = s.Ports.AddRange(ports),
                },
            };
        });
    }

    // The box around the fragment's anchor points (component origins, wire ends, labels, ports).
    private static Rect Bounds(Schematic s)
    {
        IEnumerable<Point> points = [
            .. s.Components.Select(c => c.Placement.Offset), .. s.Wires.SelectMany(w => new[] { w.A, w.B }),
            .. s.Labels.Select(l => l.Position), .. s.Ports.Select(p => p.Position)];
        var list = points.ToList();
        return list.Count == 0 ? new Rect(Point.Zero, Point.Zero) : new Rect(
            new Point(list.Min(p => p.X), list.Min(p => p.Y)), new Point(list.Max(p => p.X), list.Max(p => p.Y)));
    }
}

/// <summary>The clipboard text: like a project file's library and schematic entries, in one JSON object.</summary>
internal sealed record ClipboardData(string Format, int Version, ImmutableArray<Part> Library, Schematic Schematic);
