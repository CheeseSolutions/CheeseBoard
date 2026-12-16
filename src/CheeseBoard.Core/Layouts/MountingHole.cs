using System.Collections.Immutable;
using System.Text.Json.Serialization;
using CheeseBoard.Core.Documents;
using CheeseBoard.Core.Geometry;

namespace CheeseBoard.Core.Layouts;

/// <summary>The metric screws a board is held by.</summary>
public enum ScrewSize
{
    M3,
    M25,
    M4,
}

/// <summary>
/// A hole drilled for a screw, centred on a hole of the grid. Nothing is soldered to it: it takes the holes under the
/// screw's head or washer out of use. Like a <see cref="TrackCut"/> it is made, moved and deleted like a wire.
/// </summary>
public sealed record MountingHole(ElementId Id, GridPoint At, ScrewSize Size = ScrewSize.M3) : BoardWire(Id, WireOrigin.Manual)
{
    private const double Pitch = Units.StandardPitch / 1e6;

    // A hole of the grid this near to the drill's edge (mm) goes with it.
    private const double LeadHole = 0.5;

    /// <summary>The drill's diameter in millimetres: a close clearance fit, with a little room (ISO 273: 2.7, 3.2, 4.3).</summary>
    [JsonIgnore]
    public double Drill => Size switch { ScrewSize.M25 => 2.7, ScrewSize.M4 => 4.3, _ => 3.2 };

    /// <summary>The diameter in millimetres that a head or washer covers (ISO 7089: 6, 7, 9).</summary>
    [JsonIgnore]
    public double Head => Size switch { ScrewSize.M25 => 6, ScrewSize.M4 => 9, _ => 7 };

    /// <summary>"M3", "M2.5".</summary>
    [JsonIgnore]
    public string Name => NameOf(Size);

    public static string NameOf(ScrewSize size) => size switch { ScrewSize.M25 => "M2.5", ScrewSize.M4 => "M4", _ => "M3" };

    /// <summary>How many holes in from the outer ones it goes in a corner, for its head to stay on the board.</summary>
    public static int Inset(ScrewSize size) => size == ScrewSize.M4 ? 2 : 1;

    /// <summary>The holes under the head: none of them can be used.</summary>
    [JsonIgnore]
    public override IEnumerable<GridPoint> Holes => Within(Head / 2);

    /// <summary>The holes the drill takes away.</summary>
    [JsonIgnore]
    public IEnumerable<GridPoint> Drilled => Within((Drill / 2) + LeadHole);

    [JsonIgnore]
    public override (GridPoint A, GridPoint B) Ends => (At, At);

    private IEnumerable<GridPoint> Within(double radius)
    {
        var reach = (int)(radius / Pitch);
        for (var y = -reach; y <= reach; ++y)
        {
            for (var x = -reach; x <= reach; ++x)
            {
                if (Math.Sqrt((x * x) + (y * y)) * Pitch < radius) yield return At + new GridPoint(x, y);
            }
        }
    }

    /// <summary>Whether a rectangle (in pitches) gets under the head.</summary>
    public bool IsUnder(Rect2 r)
    {
        var (x, y) = (Math.Clamp(At.X, r.Min.X, r.Max.X) - At.X, Math.Clamp(At.Y, r.Min.Y, r.Max.Y) - At.Y);
        return Math.Sqrt((x * x) + (y * y)) * Pitch < (Head / 2) - 1e-6;
    }

    /// <summary>How far a straight wire between two holes passes from the middle, in millimetres.</summary>
    public double DistanceTo(GridPoint a, GridPoint b) => CopperItem.ToSegment(At, a, b) * Pitch;

    /// <summary>The drill's edge and the board's, in millimetres; below 0 the hole breaks out of the board.</summary>
    public double Margin(BoardSpec board) =>
        ((Math.Min(Math.Min(At.X, board.Columns - 1 - At.X), Math.Min(At.Y, board.Rows - 1 - At.Y)) + 0.5) * Pitch) - (Drill / 2);

    public override BoardWire Map(Func<GridPoint, GridPoint> f) => this with { At = f(At) };

    /// <summary>The four corner positions for a size of screw.</summary>
    public static ImmutableArray<GridPoint> Corners(BoardSpec board, ScrewSize size)
    {
        var i = Inset(size);
        return [new(i, i), new(board.Columns - 1 - i, i), new(i, board.Rows - 1 - i), new(board.Columns - 1 - i, board.Rows - 1 - i)];
    }

    /// <summary>The four holes in a board's corners if it has them, all of one size; else none.</summary>
    public static ImmutableArray<MountingHole> InCorners(Layout layout)
    {
        foreach (var group in layout.Wires.OfType<MountingHole>().GroupBy(h => h.Size))
        {
            var corners = Corners(layout.Board, group.Key).Distinct().Select(c => group.FirstOrDefault(h => h.At == c)).ToList();
            if (corners.Count == 4 && corners.All(h => h is not null)) return [.. corners.OfType<MountingHole>()];
        }
        return [];
    }
}
