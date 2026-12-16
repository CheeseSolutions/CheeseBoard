using System.Collections.Immutable;

namespace CheeseBoard.Core.Layouts;

/// <summary>One try at routing every net, one after another.</summary>
internal sealed record RouteAttempt(List<BoardWire> Wires, List<string> Failed, double Cost);

/// <summary>The search both the strip and the breadboard router make: several orders of the nets, the best result kept.</summary>
internal static class RouteOrders
{
    public static AutorouteResult Best(IReadOnlyList<string> targets, ImmutableArray<BoardWire> kept, AutorouteOptions options, Func<IReadOnlyList<string>, RouteAttempt> run,
        IProgress<AutorouteProgress>? progress, CancellationToken cancel)
    {
        var rng = new Random(options.Seed);
        RouteAttempt? best = null;
        var (order, attempts, tried) = (targets, 0, new HashSet<string>(StringComparer.Ordinal));
        for (var i = 0; i < Math.Max(1, options.Attempts); ++i)
        {
            cancel.ThrowIfCancellationRequested();
            if (tried.Add(string.Join('\u0001', order)))
            {
                var attempt = run(order);
                ++attempts;
                if (best is null || (attempt.Failed.Count, attempt.Cost).CompareTo((best.Failed.Count, best.Cost)) < 0) best = attempt;
                progress?.Report(new(attempts, [.. kept, .. best.Wires], best.Failed.Count));
                if (best.Failed.Count == 0 && attempts >= Math.Min(6, options.Attempts)) break;
                if (attempt.Failed.Count > 0)
                {
                    var first = attempt.Failed.ToHashSet(StringComparer.Ordinal);
                    order = [.. attempt.Failed, .. order.Where(n => !first.Contains(n))];
                    continue;
                }
            }
            order = [.. order.OrderBy(_ => rng.Next())];
        }
        var failed = best!.Failed.ToHashSet(StringComparer.Ordinal);
        return new([.. kept, .. best.Wires], [.. targets.Where(t => !failed.Contains(t))], [.. best.Failed], best.Wires.Count(w => w is Jumper), attempts);
    }
}
