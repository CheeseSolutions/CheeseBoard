using System.Collections.Immutable;
using CheeseBoard.Core.Documents;
using CheeseBoard.Core.Geometry;

namespace CheeseBoard.Core.Connectivity;

/// <summary>
/// Derives the nets of a schematic: wires join their two ends; any connection point (a wire end, pin, label or power
/// port) on another wire joins it, also in the middle of a segment; points that coincide join; equal label and port
/// names join across the sheet. Wires that only cross do not join.
/// </summary>
public static class SchematicNetlist
{
    private readonly record struct Node(Point Point, string? Name);

    /// <summary>The nets and unconnected pins of a project's schematic.</summary>
    public static Netlist Compute(Project project)
    {
        var schematic = project.Schematic;
        var uf = new UnionFind<Node>();
        var pins = new List<(PinRef Pin, Point At, string Designator)>();
        foreach (var component in schematic.Components)
        {
            var part = project.FindPart(component.PartId);
            if (part is null) continue;
            foreach (var pin in part.Symbol.Pins)
            {
                var at = component.Placement.Apply(pin.Position);
                pins.Add((new(component.Id, pin.Number), at, component.Designator));
                uf.Add(new(at, null));
            }
        }

        var points = new List<Point>();
        foreach (var wire in schematic.Wires)
        {
            uf.Union(new(wire.A, null), new(wire.B, null));
            points.Add(wire.A);
            points.Add(wire.B);
        }
        foreach (var label in schematic.Labels)
        {
            uf.Union(new(label.Position, null), new(default, label.Name));
            points.Add(label.Position);
        }
        foreach (var port in schematic.Ports)
        {
            uf.Union(new(port.Position, null), new(default, port.Net));
            points.Add(port.Position);
        }
        points.AddRange(pins.Select(p => p.At));

        // T-junctions: a connection point in the middle of a wire segment joins that wire.
        foreach (var wire in schematic.Wires)
        {
            foreach (var p in points)
            {
                if (p != wire.A && p != wire.B && OnSegment(p, wire.A, wire.B)) uf.Union(new(p, null), new(wire.A, null));
            }
        }

        // Roots that hold something besides pins: a pin alone at such a node is still connected (to a dangling wire, a
        // label); a pin alone at a bare node is unconnected.
        var wired = new HashSet<Node>();
        foreach (var p in points.Take(points.Count - pins.Count))
        {
            wired.Add(uf.Find(new(p, null)));
        }
        var pinsByRoot = new Dictionary<Node, List<(PinRef Pin, string Designator)>>();
        foreach (var (pin, at, designator) in pins)
        {
            var root = uf.Find(new(at, null));
            if (!pinsByRoot.TryGetValue(root, out var list))
            {
                list = [];
                pinsByRoot.Add(root, list);
            }
            list.Add((pin, designator));
        }

        var namesByRoot = new Dictionary<Node, List<(string Name, bool IsPort)>>();
        foreach (var label in schematic.Labels)
        {
            AddName(namesByRoot, uf.Find(new(default, label.Name)), label.Name, false);
        }
        foreach (var port in schematic.Ports)
        {
            AddName(namesByRoot, uf.Find(new(default, port.Net)), port.Net, true);
        }

        var unconnected = ImmutableArray.CreateBuilder<PinRef>();
        var nets = new List<Net>();
        var netByRoot = new Dictionary<Node, string>();
        foreach (var (root, members) in pinsByRoot)
        {
            var named = namesByRoot.TryGetValue(root, out var names);
            if (members.Count == 1 && !wired.Contains(root))
            {
                unconnected.Add(members[0].Pin);
                continue;
            }
            var ordered = members.OrderBy(m => m.Designator, DesignatorComparer.Instance).ThenBy(m => m.Pin.Pin, DesignatorComparer.Instance).ToList();
            var sortedNames = named
                ? names!.OrderByDescending(n => n.IsPort).ThenBy(n => n.Name, StringComparer.Ordinal).Select(n => n.Name).Distinct().ToImmutableArray()
                : [];
            var name = named ? sortedNames[0] : $"Net-({ordered[0].Designator}-{ordered[0].Pin.Pin})";
            nets.Add(new(name, [.. ordered.Select(m => m.Pin)], named) { Names = sortedNames });
            netByRoot[root] = name;
        }
        var elementNets = ImmutableDictionary.CreateBuilder<ElementId, string>();
        void Element(ElementId id, Point at)
        {
            if (netByRoot.TryGetValue(uf.Find(new(at, null)), out var name)) elementNets[id] = name;
        }
        foreach (var wire in schematic.Wires) Element(wire.Id, wire.A);
        foreach (var label in schematic.Labels) Element(label.Id, label.Position);
        foreach (var port in schematic.Ports) Element(port.Id, port.Position);
        return new([.. nets.OrderBy(n => n.Name, DesignatorComparer.Instance)], unconnected.ToImmutable()) { ElementNets = elementNets.ToImmutable() };
    }

    private static void AddName(Dictionary<Node, List<(string, bool)>> names, Node root, string name, bool isPort)
    {
        if (!names.TryGetValue(root, out var list))
        {
            list = [];
            names.Add(root, list);
        }
        list.Add((name, isPort));
    }

    /// <summary>True if <paramref name="p"/> lies on the segment from <paramref name="a"/> to <paramref name="b"/>.</summary>
    public static bool OnSegment(Point p, Point a, Point b)
    {
        // Exact integer test: collinear (zero cross product) and inside the bounding box.
        var cross = (Int128)(b.X - a.X) * (p.Y - a.Y) - (Int128)(b.Y - a.Y) * (p.X - a.X);
        if (cross != 0) return false;
        return p.X >= Math.Min(a.X, b.X) && p.X <= Math.Max(a.X, b.X) && p.Y >= Math.Min(a.Y, b.Y) && p.Y <= Math.Max(a.Y, b.Y);
    }
}
