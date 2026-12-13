namespace CheeseBoard.Core.Connectivity;

/// <summary>A disjoint-set forest over arbitrary keys, with path compression and union by size.</summary>
public sealed class UnionFind<T>
    where T : notnull
{
    private readonly Dictionary<T, int> _index = [];
    private readonly List<T> _keys = [];
    private readonly List<int> _parent = [];
    private readonly List<int> _size = [];

    /// <summary>The keys added so far, in the order they were added.</summary>
    public IReadOnlyList<T> Keys => _keys;

    /// <summary>Adds a key as its own singleton set, if it is not there yet.</summary>
    public void Add(T key) => IndexOf(key);

    /// <summary>True if the key was added.</summary>
    public bool Contains(T key) => _index.ContainsKey(key);

    /// <summary>Merges the sets of two keys, adding them if needed.</summary>
    public void Union(T a, T b)
    {
        var ra = Root(IndexOf(a));
        var rb = Root(IndexOf(b));
        if (ra == rb) return;
        if (_size[ra] < _size[rb])
        {
            (ra, rb) = (rb, ra);
        }
        _parent[rb] = ra;
        _size[ra] += _size[rb];
    }

    /// <summary>The representative of the key's set, adding the key if needed.</summary>
    public T Find(T key) => _keys[Root(IndexOf(key))];

    /// <summary>True if both keys are in the same set. A key never added is connected only to itself.</summary>
    public bool Connected(T a, T b)
    {
        if (EqualityComparer<T>.Default.Equals(a, b)) return true;
        if (!_index.TryGetValue(a, out var ia) || !_index.TryGetValue(b, out var ib)) return false;
        return Root(ia) == Root(ib);
    }

    /// <summary>Every set, each as its members in the order they were added; sets ordered by their first member.</summary>
    public IReadOnlyList<IReadOnlyList<T>> Groups()
    {
        var byRoot = new Dictionary<int, List<T>>();
        var order = new List<List<T>>();
        for (var i = 0; i < _keys.Count; ++i)
        {
            var root = Root(i);
            if (!byRoot.TryGetValue(root, out var group))
            {
                group = [];
                byRoot.Add(root, group);
                order.Add(group);
            }
            group.Add(_keys[i]);
        }
        return order;
    }

    private int IndexOf(T key)
    {
        if (_index.TryGetValue(key, out var i)) return i;
        i = _keys.Count;
        _index.Add(key, i);
        _keys.Add(key);
        _parent.Add(i);
        _size.Add(1);
        return i;
    }

    private int Root(int i)
    {
        var root = i;
        while (_parent[root] != root)
        {
            root = _parent[root];
        }
        while (_parent[i] != root)
        {
            var next = _parent[i];
            _parent[i] = root;
            i = next;
        }
        return root;
    }
}
