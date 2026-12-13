using System.Collections.Immutable;
using CheeseBoard.Core.Documents;

namespace CheeseBoard.Core.Editing;

/// <summary>A set of selected schematic items: components by <see cref="ComponentId"/>, the rest by <see cref="ElementId"/>.</summary>
public sealed record Selection(ImmutableHashSet<ComponentId> Components, ImmutableHashSet<ElementId> Elements)
{
    public static Selection Empty { get; } = new([], []);

    public bool IsEmpty => Components.IsEmpty && Elements.IsEmpty;

    public bool Contains(ComponentId id) => Components.Contains(id);

    public bool Contains(ElementId id) => Elements.Contains(id);

    public static Selection Of(params ComponentId[] ids) => new([.. ids], []);

    public static Selection Of(params ElementId[] ids) => new([], [.. ids]);

    public Selection Add(ComponentId id) => this with { Components = Components.Add(id) };

    public Selection Add(ElementId id) => this with { Elements = Elements.Add(id) };

    /// <summary>A key that is equal for equal selections, for merging drags into one undo step.</summary>
    public string Key => string.Join(',', Components.Select(c => c.Value.ToString("N")).Concat(Elements.Select(e => e.Value.ToString("N"))).Order(StringComparer.Ordinal));

    /// <summary>A short description for the undo menu.</summary>
    public string Describe() => (Components.Count + Elements.Count) switch
    {
        1 => Components.Count == 1 ? "component" : "item",
        var n => $"{n} items",
    };
}
