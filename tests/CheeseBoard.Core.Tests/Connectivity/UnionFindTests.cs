using CheeseBoard.Core.Connectivity;

namespace CheeseBoard.Core.Tests.Connectivity;

public sealed class UnionFindTests
{
    [Fact]
    public void Unions_are_transitive()
    {
        var uf = new UnionFind<string>();
        uf.Union("a", "b");
        uf.Union("c", "d");
        Assert.False(uf.Connected("a", "c"));
        uf.Union("b", "c");
        Assert.True(uf.Connected("a", "d"));
        Assert.Equal(uf.Find("a"), uf.Find("d"));
    }

    [Fact]
    public void Unknown_keys_are_connected_only_to_themselves()
    {
        var uf = new UnionFind<int>();
        Assert.True(uf.Connected(1, 1));
        Assert.False(uf.Connected(1, 2));
        Assert.False(uf.Contains(1));
    }

    [Fact]
    public void Groups_keep_insertion_order()
    {
        var uf = new UnionFind<int>();
        uf.Add(5);
        uf.Union(1, 2);
        uf.Union(3, 5);
        var groups = uf.Groups();
        Assert.Equal([[5, 3], [1, 2]], groups.Select(g => g.ToArray()));
    }
}
