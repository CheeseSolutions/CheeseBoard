using System.Collections.Immutable;
using System.Globalization;
using System.Text;
using System.Text.Json.Serialization;
using CheeseBoard.Core.Documents;
using CheeseBoard.Core.Geometry;

namespace CheeseBoard.Core.Layouts;

/// <summary>What a layout is built on.</summary>
public enum LayoutKind
{
    /// <summary>A grid of separate pads; bare wire and solder bridges below, jumpers above.</summary>
    Perfboard,

    /// <summary>
    /// Copper strips along the rows, joining their holes; cut where they must not (<see cref="TrackCut"/>), joined by wire links.
    /// </summary>
    Stripboard,

    /// <summary>A solderless breadboard (<see cref="Layouts.Breadboard"/>): half columns and rails joined inside, and jumper wires.</summary>
    Breadboard,

    /// <summary>A printed circuit board: leads on the hole grid, tracks and vias anywhere (<see cref="Layouts.PcbRules"/>).</summary>
    Pcb,
}

/// <summary>A grid board: holes at (0..Columns−1, 0..Rows−1), <see cref="Pitch"/> apart.</summary>
public sealed record BoardSpec(int Columns, int Rows, long Pitch = Units.StandardPitch)
{
    /// <summary>A common small perfboard (about 76 × 51 mm).</summary>
    public static BoardSpec Default { get; } = new(30, 20);

    /// <summary>A common stripboard (about 94 × 61 mm).</summary>
    public static BoardSpec Strips { get; } = new(37, 24);

    /// <summary>A full-size breadboard (63 columns, 830 holes).</summary>
    public static BoardSpec Bread { get; } = new(63, Breadboard.Rows);

    public bool Contains(GridPoint p) => p.X >= 0 && p.Y >= 0 && p.X < Columns && p.Y < Rows;

    /// <summary>The board's edge, half a pitch round the outer holes, in pitches.</summary>
    [JsonIgnore]
    public Rect2 Outline => new(new(-0.5, -0.5), new(Columns - 0.5, Rows - 0.5));

    /// <summary>A hole's label as printed on many boards: row letters, then the column number (C12).</summary>
    public static string HoleLabel(GridPoint p) => RowLabel(p.Y) + (p.X + 1).ToString(CultureInfo.InvariantCulture);

    /// <summary>A, B, …, Z, AA, AB, …</summary>
    public static string RowLabel(int row)
    {
        if (row < 0) return "?";
        var sb = new StringBuilder();
        for (var n = row + 1; n > 0; n = (n - 1) / 26) sb.Insert(0, (char)('A' + (n - 1) % 26));
        return sb.ToString();
    }
}

/// <summary>Where a footprint sits: its origin hole and rotation.</summary>
public readonly record struct BoardPlacement(GridPoint Position, Rotation Rotation = Rotation.R0)
{
    /// <summary>
    /// For an off-board part whose wires are not in a row: the holes of the second wire and on, from the first one's
    /// (<see cref="Position"/>), before <see cref="Rotation"/>.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ImmutableArray<GridPoint>? Leads { get; init; }

    /// <summary>The placement of an off-board part's wires in given holes.</summary>
    public static BoardPlacement OfWires(IReadOnlyList<GridPoint> holes) =>
        new(holes[0]) { Leads = holes.Count > 1 ? [.. holes.Skip(1).Select(h => h - holes[0])] : null };

    public bool Equals(BoardPlacement other) =>
        Position == other.Position && Rotation == other.Rotation && (Leads is { } mine ? other.Leads is { } theirs && mine.AsSpan().SequenceEqual(theirs.AsSpan()) : other.Leads is null);

    public override int GetHashCode() => HashCode.Combine(Position, Rotation, Leads?.Length);

    public GridPoint Apply(GridPoint local) => Position + Rotation.Apply(local);

    public Vec2 Apply(Vec2 local) => (Vec2)Position + local.Rotate(Rotation);

    public Rect2 Apply(Rect2 local) => Rect2.FromPoints(Apply(local.Min), Apply(local.Max));
}

/// <summary>
/// A schematic component in a layout. Components without one are unplaced (the tray); the layout never adds or removes
/// components, the schematic does.
/// </summary>
/// <param name="Component">The schematic component.</param>
/// <param name="Footprint">The footprint id, or null for the default (<see cref="Footprints.DefaultFor"/>).</param>
/// <param name="Placement">Where it is, or null while it waits in the tray.</param>
/// <param name="Locked">Locked parts are left alone by auto layout and dragging.</param>
public sealed record LayoutPart(ComponentId Component, string? Footprint, BoardPlacement? Placement, bool Locked = false);

/// <summary>Who made a wire: the autorouter replaces only its own.</summary>
public enum WireOrigin
{
    Manual,
    Auto,
}

/// <summary>
/// A connection made on the board: every hole it touches is soldered to whatever else is there. Or one taken away, a
/// <see cref="TrackCut"/>: it is made, moved and routed like a wire.
/// </summary>
[JsonPolymorphic(TypeDiscriminatorPropertyName = "kind")]
[JsonDerivedType(typeof(Trace), "trace")]
[JsonDerivedType(typeof(Jumper), "jumper")]
[JsonDerivedType(typeof(TrackCut), "cut")]
[JsonDerivedType(typeof(PcbTrack), "track")]
[JsonDerivedType(typeof(Via), "via")]
[JsonDerivedType(typeof(MountingHole), "hole")]
public abstract record BoardWire(ElementId Id, WireOrigin Origin)
{
    /// <summary>Every hole the wire is soldered to.</summary>
    [JsonIgnore]
    public abstract IEnumerable<GridPoint> Holes { get; }

    [JsonIgnore]
    public abstract (GridPoint A, GridPoint B) Ends { get; }

    /// <summary>The wire with every hole moved.</summary>
    public abstract BoardWire Map(Func<GridPoint, GridPoint> f);
}

/// <summary>
/// Bare wire or a solder bridge on the solder side, hole to hole along a path of straight (orthogonal or 45°) segments;
/// it is soldered at every hole on the way.
/// </summary>
public sealed record Trace(ElementId Id, ImmutableArray<GridPoint> Path, WireOrigin Origin = WireOrigin.Manual) : BoardWire(Id, Origin)
{
    [JsonIgnore]
    public override IEnumerable<GridPoint> Holes
    {
        get
        {
            if (Path.Length == 1)
            {
                yield return Path[0];
                yield break;
            }
            for (var i = 0; i + 1 < Path.Length; ++i)
            {
                foreach (var p in GridPoint.Line(Path[i], Path[i + 1]))
                {
                    if (i > 0 && p == Path[i]) continue;
                    yield return p;
                }
            }
        }
    }

    [JsonIgnore]
    public override (GridPoint A, GridPoint B) Ends => (Path[0], Path[^1]);

    [JsonIgnore]
    public IEnumerable<(GridPoint A, GridPoint B)> Segments => Enumerable.Range(0, Math.Max(0, Path.Length - 1)).Select(i => (Path[i], Path[i + 1]));

    /// <summary>The length in pitches.</summary>
    [JsonIgnore]
    public double Length => Segments.Sum(s => GridPoint.Distance(s.A, s.B));

    public override BoardWire Map(Func<GridPoint, GridPoint> f) => this with { Path = [.. Path.Select(f)] };

    /// <summary>True if every segment is non-empty and orthogonal or 45°.</summary>
    public bool IsWellFormed() =>
        !Path.IsDefaultOrEmpty && Segments.All(s => s.B - s.A is var d && d != GridPoint.Zero && (d.X == 0 || d.Y == 0 || Math.Abs(d.X) == Math.Abs(d.Y)));

    /// <summary>A trace through holes in order, collinear runs merged into one segment.</summary>
    public static Trace FromHoles(ElementId id, IReadOnlyList<GridPoint> holes, WireOrigin origin = WireOrigin.Manual) => new(id, Simplify(holes), origin);

    /// <summary>Drops repeated and collinear middle points.</summary>
    public static ImmutableArray<GridPoint> Simplify(IReadOnlyList<GridPoint> points)
    {
        var result = new List<GridPoint>();
        foreach (var p in points)
        {
            if (result.Count > 0 && result[^1] == p) continue;
            if (result.Count >= 2 && Direction(result[^1] - result[^2]) == Direction(p - result[^1]))
            {
                result[^1] = p;
                continue;
            }
            result.Add(p);
        }
        return [.. result];

        static GridPoint Direction(GridPoint d) => new(Math.Sign(d.X), Math.Sign(d.Y));
    }
}

/// <summary>An insulated wire on the component side between two holes: it connects only at its ends and crosses anything.</summary>
public sealed record Jumper(ElementId Id, GridPoint A, GridPoint B, WireOrigin Origin = WireOrigin.Manual) : BoardWire(Id, Origin)
{
    [JsonIgnore]
    public override IEnumerable<GridPoint> Holes => A == B ? [A] : [A, B];

    [JsonIgnore]
    public override (GridPoint A, GridPoint B) Ends => (A, B);

    [JsonIgnore]
    public double Length => GridPoint.Distance(A, B);

    public override BoardWire Map(Func<GridPoint, GridPoint> f) => this with { A = f(A), B = f(B) };
}

/// <summary>A stripboard's strip drilled away at a hole: what is left of it and right of it are apart, and nothing fits in the hole.</summary>
public sealed record TrackCut(ElementId Id, GridPoint Hole, WireOrigin Origin = WireOrigin.Manual) : BoardWire(Id, Origin)
{
    [JsonIgnore]
    public override IEnumerable<GridPoint> Holes => [Hole];

    [JsonIgnore]
    public override (GridPoint A, GridPoint B) Ends => (Hole, Hole);

    public override BoardWire Map(Func<GridPoint, GridPoint> f) => this with { Hole = f(Hole) };
}

/// <summary>
/// A physical layout of the schematic. A project has any number (several perfboard versions of one circuit); each owns
/// only physical facts and refers to the schematic's components by id.
/// </summary>
public sealed record Layout(ElementId Id, string Name, LayoutKind Kind, BoardSpec Board, ImmutableArray<LayoutPart> Parts, ImmutableArray<BoardWire> Wires)
{
    /// <summary>A PCB's rules; null on other boards.</summary>
    public PcbRules? Pcb { get; init; }

    /// <summary>The rules, or the usual ones if the layout has none of its own.</summary>
    [JsonIgnore]
    public PcbRules PcbRules => Pcb ?? DefaultRules;

    private static readonly PcbRules DefaultRules = new();

    public static Layout Create(string name, BoardSpec? board = null, LayoutKind kind = LayoutKind.Perfboard) =>
        new(ElementId.New(), name, kind, board ?? kind switch { LayoutKind.Stripboard => BoardSpec.Strips, LayoutKind.Breadboard => BoardSpec.Bread, _ => BoardSpec.Default }, [], []) { Pcb = kind == LayoutKind.Pcb ? new() : null };

    /// <summary>Whether the board has a hole there (a breadboard has none in its gaps).</summary>
    public bool HasHole(GridPoint hole) => Board.Contains(hole) && (Kind != LayoutKind.Breadboard || Breadboard.HasHole(Board.Columns, hole));

    /// <summary>A row's name on this kind of board.</summary>
    public string RowLabel(int row) => Kind == LayoutKind.Breadboard ? Breadboard.RowLabel(row) : BoardSpec.RowLabel(row);

    /// <summary>A hole's name on this kind of board: row, then column (C12, or e12 on a breadboard).</summary>
    public string HoleLabel(GridPoint hole) => RowLabel(hole.Y) + (hole.X + 1).ToString(CultureInfo.InvariantCulture);

    /// <summary>The layout's record of a component, or null if it has none (unplaced, default footprint).</summary>
    public LayoutPart? Find(ComponentId component)
    {
        foreach (var p in Parts)
        {
            if (p.Component == component) return p;
        }
        return null;
    }

    /// <summary>The layout with a component's record replaced (or added).</summary>
    public Layout WithPart(LayoutPart part)
    {
        for (var i = 0; i < Parts.Length; ++i)
        {
            if (Parts[i].Component == part.Component) return this with { Parts = Parts.SetItem(i, part) };
        }
        return this with { Parts = Parts.Add(part) };
    }
}
