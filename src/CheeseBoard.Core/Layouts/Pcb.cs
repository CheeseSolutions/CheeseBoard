using System.Collections.Immutable;
using System.Text.Json.Serialization;
using CheeseBoard.Core.Documents;
using CheeseBoard.Core.Geometry;

namespace CheeseBoard.Core.Layouts;

/// <summary>A copper layer of a PCB. Leads and vias go through both.</summary>
public enum CopperLayer
{
    /// <summary>The solder side.</summary>
    Bottom,

    /// <summary>The component side.</summary>
    Top,
}

/// <summary>How a PCB is made: its layers, the sizes of its copper, and the nets that fill what is left of a layer.</summary>
public sealed record PcbRules
{
    /// <summary>1 (copper underneath only; wire links on top) or 2.</summary>
    public int Layers { get; init; } = 2;

    /// <summary>The width of new tracks.</summary>
    public long TrackWidth { get; init; } = 400_000;

    /// <summary>The least distance between copper of different nets.</summary>
    public long Clearance { get; init; } = 250_000;

    public long ViaDiameter { get; init; } = 900_000;

    public long ViaDrill { get; init; } = 400_000;

    /// <summary>The copper round a lead's hole.</summary>
    public long PadRing { get; init; } = 400_000;

    /// <summary>The net that fills the free part of a layer (ground, usually), or null.</summary>
    public string? BottomPour { get; init; }

    public string? TopPour { get; init; }

    /// <summary>How far filled copper stays from the board's edge.</summary>
    [JsonIgnore]
    public static long EdgeClearance => 300_000;

    /// <summary>The gap round a pad in its own net's fill, bridged by four spokes so that it can be soldered.</summary>
    [JsonIgnore]
    public static long ThermalGap => 300_000;

    [JsonIgnore]
    public static long SpokeWidth => 400_000;

    public string? Pour(CopperLayer layer) => layer == CopperLayer.Top ? (Layers > 1 ? TopPour : null) : BottomPour;

    /// <summary>The copper layers the board has.</summary>
    [JsonIgnore]
    public ImmutableArray<CopperLayer> CopperLayers => Layers > 1 ? [CopperLayer.Bottom, CopperLayer.Top] : [CopperLayer.Bottom];

    /// <summary>The hole for a footprint's leads, in nanometres: thicker for terminals, power parts and wires.</summary>
    public static long DrillOf(Footprint footprint)
    {
        var id = footprint.Id;
        bool Is(string start) => id.StartsWith(start, StringComparison.Ordinal);
        if (Is("terminal") || Is("tube") || Is("transformer") || Is("wires") || Is("toggle") || Is("rotary")) return 1_300_000;
        if (Is("to220") || Is("pot-") || Is("axial-d") || Is("pin") || Is("header") || Is("tactile") || Is("switch")) return 1_000_000;
        return 800_000;
    }
}

/// <summary>A copper track on one layer of a PCB, along straight pieces in any direction. Positions are from the first hole.</summary>
public sealed record PcbTrack(ElementId Id, CopperLayer Layer, ImmutableArray<Point> Path, long Width, WireOrigin Origin = WireOrigin.Manual) : BoardWire(Id, Origin)
{
    /// <summary>The holes nearest to its corners (a track is not bound to holes).</summary>
    [JsonIgnore]
    public override IEnumerable<GridPoint> Holes => Path.Select(p => GridPoint.Nearest(p, Units.StandardPitch)).Distinct();

    [JsonIgnore]
    public override (GridPoint A, GridPoint B) Ends => (GridPoint.Nearest(Path[0], Units.StandardPitch), GridPoint.Nearest(Path[^1], Units.StandardPitch));

    [JsonIgnore]
    public IEnumerable<(Point A, Point B)> Segments => Enumerable.Range(0, Math.Max(0, Path.Length - 1)).Select(i => (Path[i], Path[i + 1]));

    /// <summary>The length in pitches.</summary>
    [JsonIgnore]
    public double Length => Segments.Sum(s => Point.Distance(s.A, s.B)) / Units.StandardPitch;

    public override BoardWire Map(Func<GridPoint, GridPoint> f) => this with { Path = [.. Path.Select(p => Off(f, p))] };

    // A move or quarter turn given for holes, applied to a position between them: the turn as it is, the shift in pitches.
    internal static Point Off(Func<GridPoint, GridPoint> f, Point p)
    {
        var (shift, turned) = (f(GridPoint.Zero), f(new(checked((int)p.X), checked((int)p.Y))));
        return new(turned.X - shift.X + (shift.X * Units.StandardPitch), turned.Y - shift.Y + (shift.Y * Units.StandardPitch));
    }
}

/// <summary>A plated hole that takes a track from one layer of a PCB to the other.</summary>
public sealed record Via(ElementId Id, Point At, WireOrigin Origin = WireOrigin.Manual) : BoardWire(Id, Origin)
{
    [JsonIgnore]
    public override IEnumerable<GridPoint> Holes => [GridPoint.Nearest(At, Units.StandardPitch)];

    [JsonIgnore]
    public override (GridPoint A, GridPoint B) Ends => (GridPoint.Nearest(At, Units.StandardPitch), GridPoint.Nearest(At, Units.StandardPitch));

    public override BoardWire Map(Func<GridPoint, GridPoint> f) => this with { At = PcbTrack.Off(f, At) };
}
