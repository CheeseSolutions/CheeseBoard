using System.Collections.Immutable;
using CheeseBoard.App.Schematic;
using CheeseBoard.Core.Documents;
using CheeseBoard.Core.Geometry;
using CheeseBoard.Core.Layouts;
using CommunityToolkit.Mvvm.ComponentModel;

namespace CheeseBoard.App.Layouts;

/// <summary>The tools of the layout editor.</summary>
public enum LayoutTool
{
    Select,

    /// <summary>Put a part from the tray on the board.</summary>
    Place,

    /// <summary>Bare wire on the solder side, hole to hole.</summary>
    Trace,

    /// <summary>An insulated jumper on the component side.</summary>
    Jumper,

    /// <summary>Cut a stripboard's strip at a hole, or close the cut again.</summary>
    Cut,

    /// <summary>Drill a hole for a screw, or close one again.</summary>
    Screw,
}

/// <summary>
/// One layout's editor without its pixels: the selection and the tools, over the schematic editor's history (one undo
/// for the whole project). Positions are in hole pitches from the board's first hole (top view); the canvas mirrors
/// them for the solder side.
/// </summary>
public sealed partial class LayoutEditor : ObservableObject
{
    private Project? _analysedFor;
    private BoardAnalysis? _analysis;
    private GridPoint _dragOrigin;
    private GridPoint _dragApplied;
    private bool _dragging;
    // The wire of an off-board part in hand: it moves alone.
    private (ComponentId Part, int Lead)? _dragLead;

    public LayoutEditor(SchematicEditor schematic, ElementId layoutId)
    {
        Schematic = schematic;
        LayoutId = layoutId;
        schematic.PropertyChanged += OnSchematicChanged;
        UpdateHint();
    }

    /// <summary>The canvas's zoom and scroll for this layout, kept while another tab is open (null until first shown).</summary>
    public (double Zoom, double X, double Y)? View { get; set; }

    /// <summary>Stops following the project (its tab is gone).</summary>
    public void Detach() => Schematic.PropertyChanged -= OnSchematicChanged;

    private void OnSchematicChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(SchematicEditor.Project) or nameof(SchematicEditor.History)) ProjectChanged();
    }

    public SchematicEditor Schematic { get; }

    public ElementId LayoutId { get; }

    public Project Project => Schematic.Project;

    /// <summary>The layout, or null once it is gone (deleted, or undone).</summary>
    public Layout? Layout => Project.FindLayout(LayoutId);

    /// <summary>The layout's connectivity, ratsnest and DRC, computed when first asked for after a change.</summary>
    public BoardAnalysis? Analysis
    {
        get
        {
            if (!ReferenceEquals(_analysedFor, Project))
            {
                _analysis = Layout is { } layout ? BoardAnalysis.Analyze(Project, layout) : null;
                _analysedFor = Project;
            }
            return _analysis;
        }
    }

    private Action? _stopWork;
    private Layout? _preview;
    private BoardAnalysis? _previewAnalysis;

    /// <summary>Whether an automatic step is at work on this layout: the tools wait until it is done.</summary>
    public bool IsWorking => _stopWork is not null;

    /// <summary>What the canvas shows: the best board so far of a running search, else the layout.</summary>
    public (Layout Layout, BoardAnalysis Analysis)? Shown =>
        _preview is { } preview ? (preview, _previewAnalysis ??= BoardAnalysis.Analyze(Project, preview))
        : Layout is { } layout && Analysis is { } analysis ? (layout, analysis) : null;

    /// <summary>An automatic step begins; <paramref name="stop"/> is what Esc does meanwhile.</summary>
    public void BeginWork(Action stop)
    {
        Cancel();
        _stopWork = stop;
    }

    /// <summary>Shows a board without putting it into the project.</summary>
    public void ShowPreview(Layout layout)
    {
        if (!IsWorking || ReferenceEquals(_preview, layout)) return;
        (_preview, _previewAnalysis) = (layout, null);
        Invalidate();
    }

    public void StopWork() => _stopWork?.Invoke();

    public void EndWork()
    {
        (_stopWork, _preview, _previewAnalysis) = (null, null, null);
        Invalidate();
    }

    /// <summary>Raised whenever anything visible changed.</summary>
    public event EventHandler? Invalidated;

    /// <summary>Asks the view to bring a hole into sight (a problem chosen in the list).</summary>
    public event EventHandler<GridPoint>? RevealRequested;

    [ObservableProperty]
    public partial LayoutTool Tool { get; private set; } = LayoutTool.Select;

    public bool IsSelectTool => Tool == LayoutTool.Select;

    public bool IsTraceTool => Tool == LayoutTool.Trace;

    public bool IsJumperTool => Tool == LayoutTool.Jumper;

    public bool IsCutTool => Tool == LayoutTool.Cut;

    public bool IsScrewTool => Tool == LayoutTool.Screw;

    /// <summary>The screw that new holes are for.</summary>
    public ScrewSize Screw { get; set; } = ScrewSize.M3;

    /// <summary>Whether the board is wired along its face: bare wire on a perfboard, tracks on a PCB.</summary>
    public bool HasTraces => Layout?.Kind is null or LayoutKind.Perfboard or LayoutKind.Pcb;

    public bool IsPcb => Layout?.Kind == LayoutKind.Pcb;

    public bool IsBreadboard => Layout?.Kind == LayoutKind.Breadboard;

    /// <summary>Whether the board has strips: links and cuts make its wiring, not bare wire.</summary>
    public bool IsStripboard => Layout?.Kind == LayoutKind.Stripboard;

    partial void OnToolChanged(LayoutTool value)
    {
        OnPropertyChanged(nameof(IsSelectTool));
        OnPropertyChanged(nameof(IsTraceTool));
        OnPropertyChanged(nameof(IsJumperTool));
        OnPropertyChanged(nameof(IsCutTool));
        OnPropertyChanged(nameof(IsScrewTool));
    }

    public ImmutableHashSet<ComponentId> SelectedParts { get; private set; } = [];

    public ImmutableHashSet<ElementId> SelectedWires { get; private set; } = [];

    /// <summary>The one selected part, for the properties panel, or null.</summary>
    public PlacedPart? SelectedPart => SelectedParts.Count == 1 && SelectedWires.IsEmpty
        ? Analysis?.Placed.FirstOrDefault(p => p.Component.Id == SelectedParts.First())
        : null;

    /// <summary>The part the place tool is putting down.</summary>
    public ComponentId? Placing { get; private set; }

    public Rotation PlacingRotation { get; private set; }

    /// <summary>The holes chosen so far for the wires of the off-board part being placed.</summary>
    public ImmutableArray<GridPoint> PlacingHoles { get; private set; } = [];

    // The footprint of the part being placed.
    private Footprint? PlacingFootprint => Placing is { } id && Layout is { } layout && Project.Schematic.Find(id) is { } c ? BoardAnalysis.FootprintOf(Project, layout, c) : null;

    /// <summary>The trace being drawn: its holes so far (the first is where it started).</summary>
    public ImmutableArray<GridPoint> TracePath { get; private set; } = [];

    /// <summary>The PCB track being drawn: its corners so far, on <see cref="Layer"/>.</summary>
    public ImmutableArray<Point> TrackPath { get; private set; } = [];

    /// <summary>The place under the pointer that a PCB's tracks and vias snap to: a quarter of a pitch.</summary>
    public Point FineCursor { get; private set; }

    private const long FineGrid = Units.StandardPitch / 4;

    /// <summary>The copper layer new tracks go on.</summary>
    [ObservableProperty]
    public partial CopperLayer Layer { get; private set; } = CopperLayer.Bottom;

    public bool IsTopLayer => Layer == CopperLayer.Top;

    partial void OnLayerChanged(CopperLayer value) => OnPropertyChanged(nameof(IsTopLayer));

    /// <summary>Where the jumper being drawn starts.</summary>
    public GridPoint? JumperStart { get; private set; }

    /// <summary>The hole under the pointer.</summary>
    public GridPoint Cursor { get; private set; }

    /// <summary>The rubber band being dragged (board pitches), or null.</summary>
    public (Vec2 A, Vec2 B)? RubberBand { get; private set; }

    /// <summary>Whether the canvas shows the solder side (mirrored, traces in front).</summary>
    [ObservableProperty]
    public partial bool SolderSide { get; set; }

    partial void OnSolderSideChanged(bool value)
    {
        // Nothing to see under a breadboard.
        if (value && IsBreadboard) SolderSide = false;
        else Invalidate();
    }

    /// <summary>What the current tool does, for the status bar.</summary>
    [ObservableProperty]
    public partial string Hint { get; private set; } = "";

    public void SelectTool(LayoutTool tool)
    {
        if ((tool == LayoutTool.Trace && !HasTraces) || (tool == LayoutTool.Cut && !IsStripboard) || (tool == LayoutTool.Screw && IsBreadboard)) return;
        Cancel();
        Tool = tool;
        UpdateHint();
        Invalidate();
    }

    /// <summary>Starts putting a part from the tray on the board: it follows the pointer until a click.</summary>
    public void BeginPlace(ComponentId component)
    {
        Cancel();
        Placing = component;
        PlacingRotation = Rotation.R0;
        Tool = LayoutTool.Place;
        UpdateHint();
        Invalidate();
    }

    /// <summary>Drops a tool's work in progress (a trace, a jumper, a part being placed); Select stays.</summary>
    public void Cancel()
    {
        TracePath = [];
        TrackPath = [];
        JumperStart = null;
        Placing = null;
        PlacingHoles = [];
        RubberBand = null;
        _dragging = false;
        _dragLead = null;
        if (Tool == LayoutTool.Place) Tool = LayoutTool.Select;
        UpdateHint();
        Invalidate();
    }

    /// <summary>A button press at a board position (pitches); <paramref name="clicks"/> counts double clicks.</summary>
    public void PointerPressed(Vec2 at, EditorModifiers modifiers, int clicks = 1)
    {
        if (Layout is not { } layout || IsWorking) return;
        Track(at);
        switch (Tool)
        {
            case LayoutTool.Select:
                PressSelect(at, modifiers);
                break;
            case LayoutTool.Place when Placing is { } component:
                var placement = new BoardPlacement(Cursor, PlacingRotation);
                if (PlacingFootprint is { IsWires: true } wires)
                {
                    if (PlacingHoles.Contains(Cursor)) break;
                    PlacingHoles = PlacingHoles.Add(Cursor);
                    if (PlacingHoles.Length < wires.Pads.Length)
                    {
                        UpdateHint();
                        break;
                    }
                    placement = BoardPlacement.OfWires(PlacingHoles);
                }
                Schematic.Do(LayoutEdits.Place(layout.Id, component, placement));
                Placing = null;
                PlacingHoles = [];
                Tool = LayoutTool.Select;
                Select([component], [], add: false);
                UpdateHint();
                break;
            case LayoutTool.Trace when IsPcb:
                PressTrack(clicks);
                break;
            case LayoutTool.Trace:
                PressTrace(clicks);
                break;
            case LayoutTool.Cut:
                if (layout.Wires.OfType<TrackCut>().FirstOrDefault(c => c.Hole == Cursor) is { } there) Schematic.Do(LayoutEdits.RemoveWires(layout.Id, [there.Id]));
                else if (layout.Board.Contains(Cursor)) Schematic.Do(LayoutEdits.AddWire(layout.Id, new TrackCut(ElementId.New(), Cursor)));
                break;
            case LayoutTool.Screw:
                if (layout.Wires.OfType<MountingHole>().FirstOrDefault(h => DistanceTo(h, at) < 0.3) is { } screw) Schematic.Do(LayoutEdits.RemoveWires(layout.Id, [screw.Id]));
                else if (layout.Board.Contains(Cursor)) Schematic.Do(LayoutEdits.AddWire(layout.Id, new MountingHole(ElementId.New(), Cursor, Screw)));
                break;
            case LayoutTool.Jumper when JumperStart is { } start:
                if (start != Cursor) Schematic.Do(LayoutEdits.AddWire(layout.Id, new Jumper(ElementId.New(), start, Cursor)));
                JumperStart = null;
                UpdateHint();
                break;
            case LayoutTool.Jumper:
                JumperStart = Cursor;
                UpdateHint();
                break;
        }
        Invalidate();
    }

    private void Track(Vec2 at)
    {
        Cursor = at.Round();
        FineCursor = new Point((long)(at.X * Units.StandardPitch), (long)(at.Y * Units.StandardPitch)).Snap(FineGrid);
    }

    public void PointerMoved(Vec2 at)
    {
        Track(at);
        if (_dragging && _dragLead is var (part, lead) && Layout is { } board)
        {
            if (board.HasHole(Cursor)) Schematic.Do(LayoutEdits.MoveLead(board.Id, part, lead, Cursor));
        }
        else if (_dragging && Layout is { } layout)
        {
            var delta = Cursor - _dragOrigin - _dragApplied;
            if (delta != GridPoint.Zero && Schematic.Do(LayoutEdits.Move(layout.Id, SelectedParts, SelectedWires, delta))) _dragApplied += delta;
        }
        if (RubberBand is { } band) RubberBand = (band.A, at);
        Invalidate();
    }

    public void PointerReleased(Vec2 at, EditorModifiers modifiers = EditorModifiers.None)
    {
        Track(at);
        if (_dragging)
        {
            _dragging = false;
            _dragLead = null;
            Schematic.History.Seal();
        }
        if (RubberBand is { } band && Analysis is { } analysis && Layout is { } layout)
        {
            var area = Rect2.FromPoints(band.A, band.B);
            var parts = analysis.Placed.Where(p => p.Footprint.IsWires ? p.Pads.All(pad => area.Contains(pad.Hole)) : area.Contains(p.Body.Center)).Select(p => p.Component.Id);
            var wires = layout.Wires.Where(w => w.Holes.All(h => area.Contains(h))).Select(w => w.Id);
            // With Shift the area adds to the selection.
            if (modifiers.HasFlag(EditorModifiers.Shift)) Select(parts.Except(SelectedParts), wires.Except(SelectedWires), add: true);
            else Select(parts, wires, add: false);
            RubberBand = null;
        }
        Invalidate();
    }

    /// <summary>Finishes the trace being drawn (Enter, or a double click).</summary>
    public void FinishTrace()
    {
        if (IsPcb)
        {
            FinishTrack();
            return;
        }
        if (Layout is { } layout && TracePath.Length >= 2)
        {
            Schematic.Do(LayoutEdits.AddWire(layout.Id, Trace.FromHoles(ElementId.New(), TracePath)));
        }
        TracePath = [];
        UpdateHint();
        Invalidate();
    }

    private void FinishTrack()
    {
        if (Layout is { } layout && TrackPath.Length >= 2) Schematic.Do(LayoutEdits.AddWire(layout.Id, new PcbTrack(ElementId.New(), Layer, TrackPath, layout.PcbRules.TrackWidth)));
        TrackPath = [];
        UpdateHint();
        Invalidate();
    }

    /// <summary>The corners from one place to another on a PCB: diagonal first, then straight.</summary>
    public static IReadOnlyList<Point> RouteTrack(Point from, Point to) =>
        [.. Route(GridPoint.Nearest(from, FineGrid), GridPoint.Nearest(to, FineGrid)).Select(p => p.ToPoint(FineGrid))];

    private void PressTrack(int clicks)
    {
        if (TrackPath.IsEmpty)
        {
            TrackPath = [FineCursor];
            UpdateHint();
            return;
        }
        if (FineCursor == TrackPath[^1])
        {
            if (clicks >= 2 || TrackPath.Length >= 2) FinishTrack();
            return;
        }
        TrackPath = [.. TrackPath, .. RouteTrack(TrackPath[^1], FineCursor).Skip(1)];
        // On other copper of this layer it has arrived.
        if (clicks >= 2 || Analysis?.Copper?.At(new(Units.ToMm(FineCursor.X), Units.ToMm(FineCursor.Y)), Layer) is not null) FinishTrack();
        UpdateHint();
    }

    /// <summary>Puts new tracks on the other copper layer.</summary>
    public void SwitchLayer()
    {
        if (Layout is not { Kind: LayoutKind.Pcb } layout) return;
        Layer = Layer == CopperLayer.Bottom && layout.PcbRules.Layers > 1 ? CopperLayer.Top : CopperLayer.Bottom;
        UpdateHint();
        Invalidate();
    }

    /// <summary>
    /// A via at the pointer. The track being drawn goes to it and on from there on the other layer, all one undo step.
    /// </summary>
    public void AddVia()
    {
        if (Layout is not { Kind: LayoutKind.Pcb } layout || layout.PcbRules.Layers < 2) return;
        var at = FineCursor;
        var via = LayoutEdits.AddWire(layout.Id, new Via(ElementId.New(), at));
        if (Tool != LayoutTool.Trace || TrackPath.IsEmpty)
        {
            Schematic.Do(via);
            return;
        }
        var path = at == TrackPath[^1] ? TrackPath : [.. TrackPath, .. RouteTrack(TrackPath[^1], at).Skip(1)];
        Schematic.Do(path.Length < 2 ? via : SchematicEditor.Combine("Add track and via",
            LayoutEdits.AddWire(layout.Id, new PcbTrack(ElementId.New(), Layer, path, layout.PcbRules.TrackWidth)), via));
        TrackPath = [at];
        SwitchLayer();
    }

    /// <summary>Turns the part being placed, or the selection, a quarter turn clockwise.</summary>
    public void Rotate()
    {
        if (Placing is not null)
        {
            PlacingRotation = PlacingRotation.Clockwise();
        }
        else if (Layout is { } layout && (!SelectedParts.IsEmpty || !SelectedWires.IsEmpty))
        {
            Schematic.Do(LayoutEdits.Rotate(layout.Id, SelectedParts, SelectedWires));
        }
        Invalidate();
    }

    /// <summary>Takes the selected parts off the board (back to the tray) and deletes the selected wires.</summary>
    public void DeleteSelection()
    {
        if (Layout is not { } layout || (SelectedParts.IsEmpty && SelectedWires.IsEmpty)) return;
        Schematic.Do(LayoutEdits.Delete(layout.Id, SelectedParts, SelectedWires));
        Select([], [], add: false);
    }

    /// <summary>Locks the selected parts, or unlocks them if they all are locked.</summary>
    public void ToggleLock()
    {
        if (Layout is not { } layout || SelectedParts.IsEmpty) return;
        var allLocked = SelectedParts.All(id => layout.Find(id)?.Locked == true);
        Schematic.Do(LayoutEdits.SetLocked(layout.Id, SelectedParts, !allLocked));
    }

    /// <summary>Selects nothing.</summary>
    public void ClearSelection() => Select([], [], add: false);

    /// <summary>Selects everything on the board.</summary>
    public void SelectAll()
    {
        if (Layout is not { } layout || Analysis is not { } analysis) return;
        Select(analysis.Placed.Select(p => p.Component.Id), layout.Wires.Select(w => w.Id), add: false);
    }

    /// <summary>Selects a problem's parts and wires and brings its first hole into view.</summary>
    public void Reveal(Core.Checks.Diagnostic problem)
    {
        Select(problem.Components, problem.Elements, add: false);
        if (!problem.Holes.IsEmpty)
        {
            RevealRequested?.Invoke(this, problem.Holes[0]);
        }
        else if (problem.Components.FirstOrDefault() is var id && Analysis?.Placed.FirstOrDefault(p => p.Component.Id == id) is { } part)
        {
            RevealRequested?.Invoke(this, part.Placement.Position);
        }
    }

    /// <summary>What is under a board position: a wire, a part (pad or body), or nothing.</summary>
    public object? HitTest(Vec2 at)
    {
        if (Layout is not { } layout || Analysis is not { } analysis) return null;
        // On the solder side wires are in front; on the component side, jumpers and parts.
        var wireHit = layout.Wires.LastOrDefault(w => DistanceTo(w, at) < 0.3);
        var partHit = analysis.Placed.LastOrDefault(p => p.Pads.Any(pad => ((Vec2)pad.Hole - at).Length < 0.45))
            ?? analysis.Placed.LastOrDefault(p => p.Bodies.Any(b => b.Contains(at)));
        if (SolderSide) return (object?)wireHit ?? partHit;
        if (wireHit is Jumper) return wireHit;
        return (object?)partHit ?? wireHit;
    }

    /// <summary>A position in hole pitches.</summary>
    public static Vec2 InPitches(Point p) => new((double)p.X / Units.StandardPitch, (double)p.Y / Units.StandardPitch);

    private static double DistanceTo(BoardWire wire, Vec2 at)
    {
        var points = wire switch
        {
            Trace t => t.Path.Select(p => (Vec2)p).ToList(),
            Jumper j => [j.A, j.B],
            TrackCut c => [c.Hole],
            MountingHole h => [h.At],
            PcbTrack t => [.. t.Path.Select(InPitches)],
            Via v => [InPitches(v.At)],
            _ => [],
        };
        // Anywhere in a screw's hole is on it.
        var within = wire is MountingHole screw ? (screw.Drill / 2 / Units.ToMm(Units.StandardPitch)) - 0.3 : 0;
        if (points.Count == 1) return Math.Max(0, (points[0] - at).Length - within);
        var best = double.MaxValue;
        for (var i = 1; i < points.Count; ++i)
        {
            var (a, b) = (points[i - 1], points[i]);
            var ab = b - a;
            var t = Math.Clamp(((at.X - a.X) * ab.X + (at.Y - a.Y) * ab.Y) / Math.Max(ab.X * ab.X + ab.Y * ab.Y, 1e-9), 0, 1);
            best = Math.Min(best, (a + ab * t - at).Length);
        }
        return best;
    }

    private void PressSelect(Vec2 at, EditorModifiers modifiers)
    {
        var add = modifiers.HasFlag(EditorModifiers.Shift);
        switch (HitTest(at))
        {
            case PlacedPart part:
                if (!SelectedParts.Contains(part.Component.Id) || add) Select([part.Component.Id], [], add);
                // Alone, an off-board part moves wire by wire; in a bigger selection it goes along whole.
                if (!add && part.Footprint.IsWires && SelectedParts.Count == 1 && SelectedWires.IsEmpty)
                {
                    _dragLead = (part.Component.Id, part.Pads.Select((pad, i) => (i, Distance: ((Vec2)pad.Hole - at).Length)).MinBy(x => x.Distance).i);
                }
                break;
            case BoardWire wire:
                if (!SelectedWires.Contains(wire.Id) || add) Select([], [wire.Id], add);
                break;
            default:
                if (!add) Select([], [], add: false);
                RubberBand = (at, at);
                return;
        }
        _dragging = true;
        _dragOrigin = Cursor;
        _dragApplied = GridPoint.Zero;
        Schematic.History.Seal();
    }

    // A click on an empty hole adds a bend; a click on a used hole (a lead, a wire) or a double click ends the trace.
    private void PressTrace(int clicks)
    {
        if (TracePath.IsEmpty)
        {
            TracePath = [Cursor];
            UpdateHint();
            return;
        }
        if (Cursor == TracePath[^1])
        {
            if (clicks >= 2 || TracePath.Length >= 2) FinishTrace();
            return;
        }
        TracePath = [.. TracePath, .. Route(TracePath[^1], Cursor).Skip(1)];
        if (clicks >= 2 || Analysis?.IsUsed(Cursor) == true) FinishTrace();
        UpdateHint();
    }

    /// <summary>
    /// The holes from one hole to another along at most two straight segments: diagonal first, then straight (bare wire
    /// on perfboard runs along the grid or at 45°).
    /// </summary>
    public static IReadOnlyList<GridPoint> Route(GridPoint from, GridPoint to)
    {
        var d = to - from;
        var diagonal = Math.Min(Math.Abs(d.X), Math.Abs(d.Y));
        var corner = from + new GridPoint(Math.Sign(d.X) * diagonal, Math.Sign(d.Y) * diagonal);
        return corner == from || corner == to ? [from, to] : [from, corner, to];
    }

    private void Select(IEnumerable<ComponentId> parts, IEnumerable<ElementId> wires, bool add)
    {
        if (add)
        {
            SelectedParts = SelectedParts.SymmetricExcept(parts);
            SelectedWires = SelectedWires.SymmetricExcept(wires);
        }
        else
        {
            SelectedParts = [.. parts];
            SelectedWires = [.. wires];
        }
        OnPropertyChanged(nameof(SelectedPart));
        Invalidate();
    }

    private void ProjectChanged()
    {
        // Undo can take parts and wires away: keep only what is still there.
        if (Layout is { } layout)
        {
            var parts = SelectedParts.Where(id => layout.Find(id)?.Placement is not null).ToImmutableHashSet();
            var wires = SelectedWires.Where(id => layout.Wires.Any(w => w.Id == id)).ToImmutableHashSet();
            if (parts.Count != SelectedParts.Count || wires.Count != SelectedWires.Count)
            {
                (SelectedParts, SelectedWires) = (parts, wires);
            }
        }
        OnPropertyChanged(nameof(Layout));
        OnPropertyChanged(nameof(Analysis));
        OnPropertyChanged(nameof(SelectedPart));
        Invalidate();
    }

    private void UpdateHint() => Hint = Tool switch
    {
        LayoutTool.Place when PlacingFootprint is { IsWires: true, Pads.Length: > 1 } wires && Placing is { } id =>
            $"Click the hole for {Project.Schematic.Find(id)?.Designator}'s {FootprintGenerators.WireName(wires.Pads[PlacingHoles.Length])} wire ({PlacingHoles.Length + 1} of {wires.Pads.Length}) · Esc cancel",
        LayoutTool.Place => "Click a hole to put the part there · R rotate · Esc cancel",
        LayoutTool.Trace when IsPcb => (TrackPath.IsEmpty ? "Click where the track starts" : "Click for a corner; click copper (or double-click) to finish · Esc drop it")
            + $" · {Layer.ToString().ToLowerInvariant()} layer" + (Layout?.PcbRules.Layers > 1 ? " · X other layer · V via" : ""),
        LayoutTool.Trace when TracePath.IsEmpty => "Click a hole to start bare wire (solder side)",
        LayoutTool.Trace => "Click holes to bend; click a lead or wire (or double-click) to finish · Enter finish · Esc drop it",
        LayoutTool.Cut => "Click a hole to cut the strip there; click a cut to close it · Esc done",
        LayoutTool.Screw => $"Click where an {MountingHole.NameOf(Screw)} screw goes; click a screw hole to close it · Esc done",
        LayoutTool.Jumper when JumperStart is null => $"Click the hole where the {(IsStripboard || IsPcb ? "link" : IsBreadboard ? "wire" : "jumper")} starts",
        LayoutTool.Jumper => "Click the hole where it ends · Esc cancel",
        _ when IsPcb => "Drag parts and tracks · R rotate · Del back to the tray · L lock · T track · X layer · F flip the board",
        _ when IsBreadboard => "Drag parts and wires · R rotate · Del back to the tray · L lock · J wire",
        _ when IsStripboard => "Drag parts, links and cuts · R rotate · Del back to the tray · L lock · J link · C cut · F flip to the strips",
        _ => "Drag parts and wires · R rotate · Del back to the tray · L lock · T wire · J jumper · F flip to the solder side",
    };

    private void Invalidate() => Invalidated?.Invoke(this, EventArgs.Empty);
}
