using System.Collections.Immutable;
using CheeseBoard.Core.Documents;
using CheeseBoard.Core.Geometry;

namespace CheeseBoard.Core.Connectivity;

/// <summary>A straight piece of wire between two connection points.</summary>
public readonly record struct WireSegment(Point A, Point B);

/// <summary>
/// Spreads the currents at the pins over the wires, for current dots. A schematic does not say which way a net's wires
/// carry its current, so each net is solved as a network of resistors, one per wire segment (by its length): the
/// current takes the short ways, loops share it, and a dangling wire carries nothing. What the pins cannot account for
/// (supplies and ground symbols, and pins whose current is not known, like a tube's) enters or leaves through the
/// net's ports, labels and those pins. Built once per circuit; <see cref="Solve"/> is a matrix product per net.
/// </summary>
public sealed class WireCurrentModel
{
    private readonly List<NetModel> _nets = [];

    /// <param name="project">The schematic.</param>
    /// <param name="opaque">Pins whose current is not known: they take what the others leave.</param>
    public WireCurrentModel(Project project, IReadOnlySet<PinRef> opaque)
    {
        var schematic = project.Schematic;
        var netlist = SchematicNetlist.Compute(project);
        var pinAt = new Dictionary<PinRef, Point>();
        foreach (var component in schematic.Components)
        {
            if (project.FindPart(component.PartId) is not { } part) continue;
            foreach (var pin in part.Symbol.Pins) pinAt[new(component.Id, pin.Number)] = component.Placement.Apply(pin.Position);
        }
        var segments = ImmutableArray.CreateBuilder<WireSegment>();
        foreach (var net in netlist.Nets)
        {
            var wires = schematic.Wires.Where(w => netlist.ElementNets.GetValueOrDefault(w.Id) == net.Name).ToList();
            if (wires.Count == 0) continue;
            var model = new NetModel();
            int Node(Point p)
            {
                if (!model.Index.TryGetValue(p, out var i)) model.Index[p] = i = model.Index.Count;
                return i;
            }
            foreach (var w in wires)
            {
                Node(w.A);
                Node(w.B);
            }
            var hubbed = new List<(int Node, double Conductance)>();
            foreach (var pin in net.Pins)
            {
                if (!pinAt.TryGetValue(pin, out var at)) continue;
                var node = Node(at);
                model.Pins.Add((pin, node));
                if (opaque.Contains(pin)) hubbed.Add((node, Strong));
            }
            foreach (var label in schematic.Labels.Where(l => netlist.ElementNets.GetValueOrDefault(l.Id) == net.Name))
            {
                // Weak, like a long wire: labels join separate pieces without short-cutting the wires of one piece.
                hubbed.Add((Node(label.Position), Weak));
            }
            foreach (var port in schematic.Ports.Where(p => netlist.ElementNets.GetValueOrDefault(p.Id) == net.Name))
            {
                hubbed.Add((Node(port.Position), Strong));
            }

            // The pieces: every connection point on a wire splits it.
            var edges = new List<(int A, int B, double G, int Segment)>();
            foreach (var w in wires)
            {
                var on = model.Index.Keys.Where(p => SchematicNetlist.OnSegment(p, w.A, w.B))
                    .OrderBy(p => Distance(p, w.A)).ToList();
                for (var k = 1; k < on.Count; ++k)
                {
                    var length = Distance(on[k - 1], on[k]);
                    if (length <= 0) continue;
                    model.Segments.Add(segments.Count);
                    edges.Add((model.Index[on[k - 1]], model.Index[on[k]], Units.SchematicGrid / length, segments.Count));
                    segments.Add(new(on[k - 1], on[k]));
                }
            }

            // The hub is the reference (node n); without one, node 0 is. A tiny leak to the reference from every node
            // keeps a point no wire reaches from making the matrix singular.
            var n = model.Index.Count;
            var size = n;
            var g = new double[size, size];
            void Stamp(int a, int b, double c)
            {
                if (a < size) g[a, a] += c;
                if (b < size) g[b, b] += c;
                if (a < size && b < size)
                {
                    g[a, b] -= c;
                    g[b, a] -= c;
                }
            }
            foreach (var (a, b, c, _) in edges) Stamp(a, b, c);
            foreach (var (node, c) in hubbed) Stamp(node, n, c);
            for (var i = 0; i < size; ++i) g[i, i] += Leak;
            model.HasHub = hubbed.Count > 0;
            model.Inverse = Invert(g);
            model.Edges = [.. edges.Select(e => (e.A, e.B, e.G))];
            _nets.Add(model);
        }
        Segments = segments.ToImmutable();
    }

    private const double Strong = 1e3;
    private const double Weak = 0.02;
    private const double Leak = 1e-9;

    /// <summary>Every wire piece of every net, in the order <see cref="Solve"/> gives their currents.</summary>
    public ImmutableArray<WireSegment> Segments { get; }

    /// <summary>
    /// The current along each segment, in amperes, positive from <see cref="WireSegment.A"/> to <see cref="WireSegment.B"/>.
    /// </summary>
    /// <param name="pinCurrents">The current into each component at each pin; missing pins carry nothing.</param>
    public double[] Solve(IReadOnlyDictionary<PinRef, double> pinCurrents)
    {
        var result = new double[Segments.Length];
        foreach (var net in _nets)
        {
            var n = net.Index.Count;
            // The current into the net at each point: what the pins there give out.
            var injection = new double[n];
            foreach (var (pin, node) in net.Pins)
            {
                if (pinCurrents.TryGetValue(pin, out var amps)) injection[node] -= amps;
            }
            if (!net.HasHub)
            {
                // Nothing takes up a mismatch (a rounding error): spread it evenly so the sum is zero.
                var mismatch = injection.Sum() / n;
                for (var i = 0; i < n; ++i) injection[i] -= mismatch;
            }
            var v = new double[n];
            for (var i = 0; i < n; ++i)
            {
                double sum = 0;
                for (var j = 0; j < n; ++j) sum += net.Inverse[i, j] * injection[j];
                v[i] = sum;
            }
            for (var k = 0; k < net.Edges.Length; ++k)
            {
                var (a, b, g) = net.Edges[k];
                result[net.Segments[k]] = (v[a] - v[b]) * g;
            }
        }
        return result;
    }

    private static double Distance(Point a, Point b) => Math.Sqrt((double)(b.X - a.X) * (b.X - a.X) + (double)(b.Y - a.Y) * (b.Y - a.Y));

    // Gauss-Jordan with partial pivoting; nets are small (tens of points).
    private static double[,] Invert(double[,] m)
    {
        var n = m.GetLength(0);
        var a = (double[,])m.Clone();
        var inv = new double[n, n];
        for (var i = 0; i < n; ++i) inv[i, i] = 1;
        for (var col = 0; col < n; ++col)
        {
            var pivot = col;
            for (var r = col + 1; r < n; ++r)
            {
                if (Math.Abs(a[r, col]) > Math.Abs(a[pivot, col])) pivot = r;
            }
            if (pivot != col)
            {
                for (var k = 0; k < n; ++k)
                {
                    (a[col, k], a[pivot, k]) = (a[pivot, k], a[col, k]);
                    (inv[col, k], inv[pivot, k]) = (inv[pivot, k], inv[col, k]);
                }
            }
            var d = a[col, col];
            for (var k = 0; k < n; ++k)
            {
                a[col, k] /= d;
                inv[col, k] /= d;
            }
            for (var r = 0; r < n; ++r)
            {
                if (r == col || a[r, col] == 0) continue;
                var f = a[r, col];
                for (var k = 0; k < n; ++k)
                {
                    a[r, k] -= f * a[col, k];
                    inv[r, k] -= f * inv[col, k];
                }
            }
        }
        return inv;
    }

    private sealed class NetModel
    {
        public Dictionary<Point, int> Index { get; } = [];

        public List<(PinRef Pin, int Node)> Pins { get; } = [];

        public List<int> Segments { get; } = [];

        public (int A, int B, double G)[] Edges { get; set; } = [];

        public double[,] Inverse { get; set; } = new double[0, 0];

        public bool HasHub { get; set; }
    }
}
