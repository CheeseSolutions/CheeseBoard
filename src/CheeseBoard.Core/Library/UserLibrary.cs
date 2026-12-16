using System.Collections.Immutable;

namespace CheeseBoard.Core.Library;

/// <summary>The parts and footprints (ids) the user brought along, for every project.</summary>
public sealed record UserLibrary(ImmutableArray<Part> Parts, ImmutableArray<string> Footprints)
{
    public static UserLibrary Empty { get; } = new([], []);

    /// <summary>The library with more parts and footprints; a part with an id it already has replaces that one.</summary>
    public UserLibrary With(IEnumerable<Part> parts, IEnumerable<string> footprints)
    {
        var added = parts.DistinctBy(p => p.Id).ToDictionary(p => p.Id);
        var kept = Parts.Select(p => added.Remove(p.Id, out var newer) ? newer : p).ToList();
        return new([.. kept, .. added.Values], [.. Footprints.Union(footprints, StringComparer.Ordinal)]);
    }

    public UserLibrary Without(string partId) => this with { Parts = Parts.RemoveAll(p => p.Id == partId) };
}
