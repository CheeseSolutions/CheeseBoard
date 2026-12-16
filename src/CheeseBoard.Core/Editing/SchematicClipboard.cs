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
        var (library, fragment) = Take(project, selection);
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
        var insertion = new Insertion(library, fragment, (at - Bounds(fragment).Center).Snap(grid));
        pasted = insertion.Added;
        var count = pasted.Components.Count + pasted.Elements.Count;
        return new($"Paste {(count == 1 ? "1 item" : $"{count} items")}", insertion.Apply);
    }

    /// <summary>A fragment going into a project: its items with new ids, moved by an offset.</summary>
    internal sealed class Insertion
    {
        private readonly ImmutableArray<Part> _library;
        private readonly Schematic _items;

        public Insertion(ImmutableArray<Part> library, Schematic fragment, Point offset)
        {
            _library = library;
            NewIds = fragment.Components.ToImmutableDictionary(c => c.Id, _ => ComponentId.New());
            _items = new(
                [.. fragment.Components.Select(c => c with { Id = NewIds[c.Id], Placement = c.Placement with { Offset = c.Placement.Offset + offset } })],
                [.. fragment.Wires.Select(w => w with { Id = ElementId.New(), A = w.A + offset, B = w.B + offset })],
                [.. fragment.Labels.Select(l => l with { Id = ElementId.New(), Position = l.Position + offset })],
                [.. fragment.Ports.Select(p => p with { Id = ElementId.New(), Position = p.Position + offset })]);
            Added = new([.. NewIds.Values], [.. _items.Wires.Select(w => w.Id), .. _items.Labels.Select(l => l.Id), .. _items.Ports.Select(p => p.Id)]);
        }

        /// <summary>The new id of each component of the fragment.</summary>
        public ImmutableDictionary<ComponentId, ComponentId> NewIds { get; }

        public Selection Added { get; }

        /// <summary>
        /// Adds the items. A designator in use becomes the lowest free number of its prefix; the project's own copy of
        /// a part is used, unless its pins are elsewhere.
        /// </summary>
        public Project Apply(Project p) => Apply(p, name => name);

        /// <param name="p">The project.</param>
        /// <param name="rename">The name each label gets.</param>
        public Project Apply(Project p, Func<string, string> rename)
        {
            var ids = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var part in _library)
            {
                var joined = part;
                for (var n = 2; p.FindPart(joined.Id) is { } present && !SchematicEdits.SamePins(present, joined); ++n) joined = part with { Id = $"{part.Id}~{n}" };
                if (p.FindPart(joined.Id) is null) p = p.WithPart(joined);
                ids[part.Id] = joined.Id;
            }
            var taken = p.Schematic.Components.Select(c => c.Designator).ToHashSet();
            var components = _items.Components.Select(c =>
            {
                c = c with { PartId = ids.GetValueOrDefault(c.PartId, c.PartId) };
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
                    Components = s.Components.AddRange(components),
                    Wires = s.Wires.AddRange(_items.Wires),
                    Labels = s.Labels.AddRange(_items.Labels.Select(l => l with { Name = rename(l.Name) })),
                    Ports = s.Ports.AddRange(_items.Ports),
                },
            };
        }
    }

    /// <summary>The selected items as a schematic of their own, and the parts they use.</summary>
    internal static (ImmutableArray<Part> Library, Schematic Fragment) Take(Project project, Selection selection)
    {
        var s = project.Schematic;
        var components = s.Components.Where(c => selection.Contains(c.Id)).ToImmutableArray();
        var fragment = new Schematic(
            components,
            [.. s.Wires.Where(w => selection.Contains(w.Id))],
            [.. s.Labels.Where(l => selection.Contains(l.Id))],
            [.. s.Ports.Where(p => selection.Contains(p.Id))]);
        return ([.. components.Select(c => c.PartId).Distinct().Select(project.FindPart).OfType<Part>()], fragment);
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
