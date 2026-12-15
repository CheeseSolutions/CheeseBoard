using System.Collections.Immutable;
using CheeseBoard.Core.Checks;
using CheeseBoard.Core.Documents;
using CheeseBoard.Core.Editing;
using CheeseBoard.Core.Geometry;
using CheeseBoard.Core.Library;
using CheeseBoard.Simulation;
using CommunityToolkit.Mvvm.ComponentModel;

namespace CheeseBoard.App.Schematic;

/// <summary>The schematic editor's tools.</summary>
public enum SchematicTool
{
    Select,
    Place,
    Wire,
    Label,
    Ground,
    Power,

    /// <summary>Click a net to put it on the scope (or take it off), while simulating.</summary>
    Probe,
}

/// <summary>Modifier keys the editor cares about.</summary>
[Flags]
public enum EditorModifiers
{
    None = 0,
    Shift = 1,
    Control = 2,
}

/// <summary>
/// The schematic editor without its pixels: the document history, the selection and the tools as a state machine. The
/// canvas forwards pointer and key input in world coordinates; everything here can be tested headless.
/// </summary>
public sealed partial class SchematicEditor : ObservableObject
{
    private Point _dragOrigin;
    private Point _dragApplied;
    private bool _dragging;
    private Point? _rubberStart;
    private bool _wireHorizontalFirst = true;
    private bool _wirePlain;

    public SchematicEditor(Project project)
    {
        History = Attach(new History(project));
        UpdateHint();
    }

    /// <summary>The side of its point the next label's text goes on (R turns it).</summary>
    public Rotation LabelRotation { get; private set; }

    /// <summary>The document's undo history; its <see cref="History.Current"/> is the document.</summary>
    public History History { get; private set; }

    public Project Project => History.Current;

    /// <summary>Raised whenever anything visible changed (the canvas redraws).</summary>
    public event EventHandler? Invalidated;

    /// <summary>Asks the view to bring a point into sight (a problem chosen in the list).</summary>
    public event EventHandler<Point>? RevealRequested;

    [ObservableProperty]
    public partial SchematicTool Tool { get; private set; } = SchematicTool.Select;

    private Project? _diagnosticsFor;
    private ImmutableArray<Diagnostic> _diagnostics = [];

    /// <summary>The electrical rules check of the current document, computed when first asked for after a change.</summary>
    public ImmutableArray<Diagnostic> Diagnostics
    {
        get
        {
            if (!ReferenceEquals(_diagnosticsFor, Project))
            {
                _diagnostics = Erc.Check(Project);
                _diagnosticsFor = Project;
            }
            return _diagnostics;
        }
    }

    /// <summary>The live simulation's newest frame while it runs (the canvas colours wires by it), or null.</summary>
    public SimulationFrame? Frame
    {
        get => field;
        set
        {
            if (ReferenceEquals(field, value)) return;
            field = value;
            Invalidate();
        }
    }

    /// <summary>Whether the canvas shows the currents as moving dots while simulating.</summary>
    public bool ShowCurrents
    {
        get => field;
        set
        {
            if (SetProperty(ref field, value)) Invalidate();
        }
    } = true;

    /// <summary>The probe tool clicked a net (by name).</summary>
    public event EventHandler<string>? NetProbed;

    /// <summary>The nets on the scope with their trace colour index: the canvas marks them in those colours.</summary>
    public IReadOnlyList<(string Net, int Colour)> ProbedNets
    {
        get => field;
        set
        {
            field = value;
            Invalidate();
        }
    } = [];

    /// <summary>The net of the pin, wire, label or port at a point, or null.</summary>
    public string? NetAt(Point world, long tolerance)
    {
        var netlist = Core.Connectivity.SchematicNetlist.Compute(Project);
        return SchematicGeometry.HitTest(Project, world, tolerance) switch
        {
            PinHit pin => netlist.NetOf(pin.Pin)?.Name,
            ElementHit element => netlist.ElementNets.GetValueOrDefault(element.Id),
            _ => null,
        };
    }

    /// <summary>The running simulation's pots and switches, operated on the canvas while it runs.</summary>
    public ILiveControls? LiveControls { get; set; }

    private (ComponentId Id, long FromY, double FromPosition)? _turning;

    /// <summary>How far to drag for a pot's whole travel.</summary>
    private const long PotTravel = 16 * Units.SchematicGrid;

    private ComponentId? _held;

    /// <summary>
    /// The wheel over an input device while simulating: turns a pot by <paramref name="delta"/>, puts a switch in its next
    /// or previous position, changes a signal source's frequency. False if it is nothing the wheel operates.
    /// </summary>
    public bool Turn(ComponentId component, double delta)
    {
        if (Frame is null || LiveControls?.Find(component) is not { } control) return false;
        if (control.Device is not { } device) LiveControls.Tune(component, delta);
        else if (device.Kind == InputKind.Button) return false;
        else LiveControls.Operate(component, device.Step(control.Position, delta));
        return true;
    }

    /// <summary>Whether a press at the point would operate a pot or switch (the running simulation's).</summary>
    public bool IsControlAt(Point world, long tolerance) =>
        Frame is not null && Tool == SchematicTool.Select && LiveControls is { } live
        && SchematicGeometry.HitTest(Project, world, tolerance) is ComponentHit hit && live.Find(hit.Id) is not null;

    /// <summary>Whether the canvas marks the problems.</summary>
    [ObservableProperty]
    public partial bool ShowDiagnostics { get; set; }

    partial void OnShowDiagnosticsChanged(bool value) => Invalidate();

    /// <summary>Selects what a problem is about and asks the view to show where it is.</summary>
    public void Reveal(Diagnostic diagnostic)
    {
        if (Tool != SchematicTool.Select) SelectTool(SchematicTool.Select);
        Selection = new([.. diagnostic.Components], [.. diagnostic.Elements]);
        if (diagnostic.At is { } at) RevealRequested?.Invoke(this, at);
        Invalidate();
    }

    [ObservableProperty]
    public partial Selection Selection { get; private set; } = Selection.Empty;

    /// <summary>The part the place tool puts down, with the rotation and mirroring it will get.</summary>
    public Part? PlacingPart { get; private set; }

    public Rotation PlacingRotation { get; private set; }

    public bool PlacingMirrored { get; private set; }

    /// <summary>The snapped cursor position in the world.</summary>
    public Point Cursor { get; private set; }

    /// <summary>The start of the wire being drawn, or null.</summary>
    public Point? WireStart { get; private set; }

    /// <summary>The rubber band being dragged, or null.</summary>
    public Rect? RubberBand => _rubberStart is { } start ? Rect.FromCorners(start, Cursor) : null;

    /// <summary>The net name the label tool puts down.</summary>
    [ObservableProperty]
    public partial string LabelName { get; set; } = "OUT";

    /// <summary>The supply name the power tool puts down.</summary>
    [ObservableProperty]
    public partial string PowerName { get; set; } = "+9V";

    /// <summary>A hint for the status bar.</summary>
    [ObservableProperty]
    public partial string Hint { get; private set; } = "";

    /// <summary>The grid everything snaps to.</summary>
    public long Grid { get; set; } = Units.SchematicGrid;

    /// <summary>Starts over with another document (New, Open).</summary>
    public void Load(Project project)
    {
        History.Changed -= OnHistoryChanged;
        History = Attach(new History(project));
        Selection = Selection.Empty;
        Cancel();
        OnPropertyChanged(nameof(History));
        OnHistoryChanged(this, EventArgs.Empty);
    }

    public void SelectTool(SchematicTool tool)
    {
        WireStart = null;
        _rubberStart = null;
        if (tool != SchematicTool.Place) PlacingPart = null;
        Tool = tool;
        UpdateHint();
        Invalidate();
    }

    /// <summary>Picks a part for the place tool.</summary>
    public void BeginPlace(Part part)
    {
        PlacingPart = part;
        PlacingRotation = Rotation.R0;
        PlacingMirrored = false;
        Selection = Selection.Empty;
        SelectTool(SchematicTool.Place);
    }

    /// <summary>
    /// A button press at a world position. <paramref name="tolerance"/> is the hit distance (a few pixels in the world);
    /// <paramref name="clicks"/> counts double clicks.
    /// </summary>
    public void PointerPressed(Point world, long tolerance, EditorModifiers modifiers, int clicks = 1)
    {
        Cursor = world.Snap(Grid);
        switch (Tool)
        {
            case SchematicTool.Select:
                PressSelect(world, tolerance, modifiers);
                break;
            case SchematicTool.Place when PlacingPart is { } part:
                var id = ComponentId.New();
                var placement = new Transform(Cursor, PlacingRotation, PlacingMirrored);
                Do(Combine($"Add {part.Name}", SchematicEdits.AddComponent(part, placement, id), SchematicEdits.Annotate()));
                break;
            case SchematicTool.Wire:
                PressWire(world, tolerance, clicks);
                break;
            case SchematicTool.Label:
                if (LabelName.Trim().Length > 0) Do(SchematicEdits.AddLabel(LabelName.Trim(), Cursor, LabelRotation, ElementId.New()));
                break;
            case SchematicTool.Ground:
                Do(SchematicEdits.AddPort("GND", Cursor, PowerStyle.Ground, ElementId.New()));
                break;
            case SchematicTool.Power:
                if (PowerName.Trim().Length > 0) Do(SchematicEdits.AddPort(PowerName.Trim(), Cursor, PowerStyle.Rail, ElementId.New()));
                break;
            case SchematicTool.Probe when NetAt(world, tolerance * 2) is { } net:
                NetProbed?.Invoke(this, net);
                break;
        }
        Invalidate();
    }

    public void PointerMoved(Point world)
    {
        // The wire's preview ends where the click would put it.
        Cursor = (Tool == SchematicTool.Wire ? SchematicGeometry.ConnectionAt(Project, world, Grid / 2) : null) ?? world.Snap(Grid);
        if (_turning is { } turning && LiveControls is { } live)
        {
            // Dragging up turns it up, like the slider; world y grows downwards.
            live.Operate(turning.Id, Math.Clamp(turning.FromPosition + (double)(turning.FromY - world.Y) / PotTravel, 0, 1));
            return;
        }
        if (_dragging)
        {
            var delta = Cursor - _dragOrigin - _dragApplied;
            if (delta != Point.Zero && History.Do(SchematicEdits.Drag(Selection, delta))) _dragApplied += delta;
        }
        Invalidate();
    }

    public void PointerReleased(Point world, EditorModifiers modifiers = EditorModifiers.None)
    {
        Cursor = world.Snap(Grid);
        _turning = null;
        if (_held is { } held)
        {
            _held = null;
            LiveControls?.Operate(held, 0);
        }
        if (_dragging)
        {
            _dragging = false;
            History.Seal();
        }
        if (_rubberStart is { } start)
        {
            _rubberStart = null;
            // A rubber band uses the raw position: it selects what is inside, nothing snaps.
            // With Shift it adds to the selection.
            var inside = SchematicGeometry.ItemsInside(Project, Rect.FromCorners(start, world));
            Selection = modifiers.HasFlag(EditorModifiers.Shift)
                ? new Selection(Selection.Components.Union(inside.Components), Selection.Elements.Union(inside.Elements))
                : inside;
        }
        Invalidate();
    }

    /// <summary>The selection as clipboard text (<see cref="SchematicClipboard"/>), or null if nothing is selected.</summary>
    public string? CopySelection() => SchematicClipboard.Copy(Project, Selection);

    /// <summary>Copies the selection and deletes it.</summary>
    public string? CutSelection()
    {
        var text = CopySelection();
        if (text is not null) DeleteSelection();
        return text;
    }

    /// <summary>
    /// Pastes clipboard text centred on a point (the cursor, or the middle of the view) and selects what it added, so it
    /// can be dragged into place. False if the text is not a CheeseBoard copy.
    /// </summary>
    public bool Paste(string? text, Point at)
    {
        var edit = SchematicClipboard.Paste(text, at, Grid, out var pasted);
        if (edit is null) return false;
        if (Tool != SchematicTool.Select) SelectTool(SchematicTool.Select);
        if (!History.Do(edit)) return false;
        Selection = pasted;
        Invalidate();
        return true;
    }

    /// <summary>Puts a snippet near a point, where the drawing has room, and selects it.</summary>
    public bool Insert(Project snippet, Point near)
    {
        var edit = Snippets.Insert(Project, snippet, near, out var added);
        if (Tool != SchematicTool.Select) SelectTool(SchematicTool.Select);
        if (!History.Do(edit)) return false;
        Selection = added;
        Invalidate();
        return true;
    }

    /// <summary>A key press; returns true if the editor used it.</summary>
    public bool KeyPressed(string key, EditorModifiers modifiers)
    {
        var control = modifiers.HasFlag(EditorModifiers.Control);
        switch (key)
        {
            case "Escape":
                Cancel();
                return true;
            case "Delete" or "Back" when !Selection.IsEmpty:
                DeleteSelection();
                return true;
            case "A" when control:
                SelectAll();
                return true;
            case "R" when !control:
                RotateOrMirror(mirror: false);
                return true;
            case "X" when !control:
                RotateOrMirror(mirror: true);
                return true;
            case "W" when !control:
                SelectTool(SchematicTool.Wire);
                return true;
            case "L" when !control:
                SelectTool(SchematicTool.Label);
                return true;
            case "G" when !control:
                SelectTool(SchematicTool.Ground);
                return true;
            case "P" when !control:
                SelectTool(SchematicTool.Power);
                return true;
            case "Space" or "OemQuestion" when Tool == SchematicTool.Wire:
                // The first flip takes the corner as it is asked for, even over something.
                _wireHorizontalFirst = !_wireHorizontalFirst;
                _wirePlain = true;
                Invalidate();
                return true;
            case "Z" when control && modifiers.HasFlag(EditorModifiers.Shift):
            case "Y" when control:
                Redo();
                return true;
            case "Z" when control:
                Undo();
                return true;
            case "A" when control:
                Selection = new([.. Project.Schematic.Components.Select(c => c.Id)],
                    [.. Project.Schematic.Wires.Select(w => w.Id), .. Project.Schematic.Labels.Select(l => l.Id), .. Project.Schematic.Ports.Select(o => o.Id)]);
                Invalidate();
                return true;
            default:
                return false;
        }
    }

    /// <summary>Leaves the current action: a wire in progress, then the tool, then the selection.</summary>
    public void Cancel()
    {
        if (WireStart is not null)
        {
            WireStart = null;
        }
        else if (Tool != SchematicTool.Select)
        {
            SelectTool(SchematicTool.Select);
        }
        else
        {
            Selection = Selection.Empty;
        }
        _dragging = false;
        _rubberStart = null;
        UpdateHint();
        Invalidate();
    }

    public void Undo()
    {
        Cancel();
        History.Undo();
    }

    public void Redo()
    {
        Cancel();
        History.Redo();
    }

    public void DeleteSelection()
    {
        if (Selection.IsEmpty) return;
        Do(SchematicEdits.Delete(Selection));
        Selection = Selection.Empty;
    }

    public void SelectAll()
    {
        if (Tool != SchematicTool.Select) SelectTool(SchematicTool.Select);
        var s = Project.Schematic;
        Selection = new([.. s.Components.Select(c => c.Id)], [.. s.Wires.Select(w => w.Id), .. s.Labels.Select(l => l.Id), .. s.Ports.Select(p => p.Id)]);
    }

    /// <summary>Draws the whole schematic anew from its nets (one undo step).</summary>
    public void Redraw()
    {
        Selection = Selection.Empty;
        Do(SchematicDrafter.Redraw());
    }

    /// <summary>R/X: turns the part being placed, or the selected components.</summary>
    public void RotateOrMirror(bool mirror)
    {
        if (Tool == SchematicTool.Place)
        {
            if (mirror) PlacingMirrored = !PlacingMirrored;
            else PlacingRotation = PlacingRotation.Clockwise();
            Invalidate();
            return;
        }
        if (Tool == SchematicTool.Label && !mirror)
        {
            LabelRotation = LabelRotation.Clockwise();
            Invalidate();
            return;
        }
        // Labels turn with the selection (their text moves to the next side of the point); mirroring leaves them.
        var labels = Selection.Elements.Where(id => Project.Schematic.Labels.Any(l => l.Id == id)).ToHashSet();
        if (Selection.Components.IsEmpty && (mirror || labels.Count == 0)) return;
        if (mirror) Do(SchematicEdits.Mirror(Selection.Components));
        else if (labels.Count == 0) Do(SchematicEdits.Rotate(Selection.Components));
        else if (Selection.Components.IsEmpty) Do(SchematicEdits.RotateLabels(labels));
        else Do(Combine("Rotate", SchematicEdits.Rotate(Selection.Components), SchematicEdits.RotateLabels(labels)));
    }

    /// <summary>The points of the wire from its start to the cursor: an L, round what is in its way unless its corner was flipped by hand.</summary>
    public ImmutableArray<Point> WirePath(Point start, Point end) =>
        _wirePlain ? WirePaths.Corner(start, end, _wireHorizontalFirst) : WirePaths.Find(Project, start, end, _wireHorizontalFirst, Grid);

    /// <summary>The single selected component, or null.</summary>
    public SchematicComponent? SelectedComponent =>
        Selection.Components.Count == 1 && Selection.Elements.IsEmpty ? Project.Schematic.Find(Selection.Components.First()) : null;

    /// <summary>Applies an edit to the document.</summary>
    public bool Do(Edit edit) => History.Do(edit);

    /// <summary>The single selected net label or supply port (its id, name and kind), or null.</summary>
    public (ElementId Id, string Name, string Kind)? SelectedNet
    {
        get
        {
            if (Selection.Elements.Count != 1 || !Selection.Components.IsEmpty) return null;
            var id = Selection.Elements.First();
            var s = Project.Schematic;
            if (s.Labels.FirstOrDefault(l => l.Id == id) is { } label) return (id, label.Name, "Net label");
            if (s.Ports.FirstOrDefault(o => o.Id == id) is { } port) return (id, port.Net, port.Style == PowerStyle.Ground ? "Ground" : "Supply");
            return null;
        }
    }

    partial void OnSelectionChanged(Selection value)
    {
        OnPropertyChanged(nameof(SelectedComponent));
        OnPropertyChanged(nameof(SelectedNet));
    }

    partial void OnToolChanged(SchematicTool value)
    {
        OnPropertyChanged(nameof(IsSelectTool));
        OnPropertyChanged(nameof(IsWireTool));
        OnPropertyChanged(nameof(IsLabelTool));
        OnPropertyChanged(nameof(IsGroundTool));
        OnPropertyChanged(nameof(IsPowerTool));
        OnPropertyChanged(nameof(IsProbeTool));
    }

    public bool IsSelectTool => Tool == SchematicTool.Select;

    public bool IsWireTool => Tool == SchematicTool.Wire;

    public bool IsLabelTool => Tool == SchematicTool.Label;

    public bool IsGroundTool => Tool == SchematicTool.Ground;

    public bool IsPowerTool => Tool == SchematicTool.Power;

    public bool IsProbeTool => Tool == SchematicTool.Probe;

    private void PressSelect(Point world, long tolerance, EditorModifiers modifiers)
    {
        var hit = SchematicGeometry.HitTest(Project, world, tolerance);
        // While simulating, a click flips a switch, a press holds a button and a drag turns a pot; Ctrl+click selects
        // them as usual. A signal source is selected too: its settings are in the panel.
        if (Frame is not null && LiveControls is { } live && !modifiers.HasFlag(EditorModifiers.Control)
            && hit is ComponentHit operated && live.Find(operated.Id) is { } control)
        {
            switch (control.Device?.Kind)
            {
                case InputKind.Switch:
                    live.Operate(operated.Id, control.Device.Next(control.Position));
                    break;
                case InputKind.Button:
                    _held = operated.Id;
                    live.Operate(operated.Id, 1);
                    break;
                default:
                    if (control.Device is null) Selection = Selection.Empty.Add(operated.Id);
                    _turning = (operated.Id, world.Y, control.Position);
                    break;
            }
            return;
        }
        var shift = modifiers.HasFlag(EditorModifiers.Shift);
        switch (hit)
        {
            case PinHit pin:
                // Pressing a pin end starts a wire there.
                SelectTool(SchematicTool.Wire);
                WireStart = pin.At;
                _wirePlain = false;
                Cursor = pin.At;
                UpdateHint();
                return;
            case ComponentHit c:
                Select(Selection.Empty.Add(c.Id), shift, Selection.Contains(c.Id));
                break;
            case ElementHit e:
                Select(Selection.Empty.Add(e.Id), shift, Selection.Contains(e.Id));
                break;
            default:
                if (!shift) Selection = Selection.Empty;
                _rubberStart = world;
                return;
        }
        _dragging = true;
        _dragOrigin = Cursor;
        _dragApplied = Point.Zero;
        History.Seal();
    }

    private void Select(Selection hit, bool add, bool alreadySelected)
    {
        if (add)
        {
            Selection = new(Selection.Components.SymmetricExcept(hit.Components), Selection.Elements.SymmetricExcept(hit.Elements));
        }
        else if (!alreadySelected)
        {
            Selection = hit;
        }
    }

    private void PressWire(Point world, long tolerance, int clicks)
    {
        if (WireStart is not { } start)
        {
            WireStart = SchematicGeometry.ConnectionAt(Project, world, tolerance) ?? Cursor;
            _wirePlain = false;
            UpdateHint();
            return;
        }
        var end = SchematicGeometry.ConnectionAt(Project, world, tolerance) ?? Cursor;
        if (end == start)
        {
            if (clicks > 1) WireStart = null;
            UpdateHint();
            return;
        }
        var path = WirePath(start, end);
        Do(Combine("Add wire", [.. path.Skip(1).Select((to, i) => SchematicEdits.AddWire(path[i], to, ElementId.New()))]));
        _wirePlain = false;
        // A wire ends by itself on anything it connects to (a pin, a wire, a label); otherwise it continues.
        WireStart = clicks > 1 || EndsOnSomething(end, start) ? null : end;
        UpdateHint();
    }

    private bool EndsOnSomething(Point end, Point start)
    {
        var s = Project.Schematic;
        if (s.Components.Any(c => SchematicGeometry.PinEnds(Project, c).Any(e => e.At == end))) return true;
        if (s.Labels.Any(l => l.Position == end) || s.Ports.Any(o => o.Position == end)) return true;
        // Another wire's end or middle, not counting the segment just drawn.
        return s.Wires.Count(w => w.A == end || w.B == end || Core.Connectivity.SchematicNetlist.OnSegment(end, w.A, w.B)) > 1;
    }

    public static Edit Combine(string description, params Edit[] edits) =>
        new(description, p => edits.Aggregate(p, (current, e) => e.Apply(current)));

    private History Attach(History history)
    {
        history.Changed += OnHistoryChanged;
        return history;
    }

    private void OnHistoryChanged(object? sender, EventArgs e)
    {
        // Drop selected items that no longer exist (undo of an add, delete).
        var s = Project.Schematic;
        var elements = s.Wires.Select(w => w.Id).Concat(s.Labels.Select(l => l.Id)).Concat(s.Ports.Select(o => o.Id)).ToHashSet();
        var kept = new Selection(
            Selection.Components.Where(id => s.Find(id) is not null).ToImmutableHashSet(),
            Selection.Elements.Where(elements.Contains).ToImmutableHashSet());
        if (kept.Components.Count != Selection.Components.Count || kept.Elements.Count != Selection.Elements.Count) Selection = kept;
        OnPropertyChanged(nameof(Project));
        OnPropertyChanged(nameof(SelectedComponent));
        Invalidate();
    }

    private void UpdateHint() => Hint = Tool switch
    {
        SchematicTool.Place => "Click to place · R rotate · X mirror · Esc done",
        SchematicTool.Wire when WireStart is null => "Click to start a wire · Esc done",
        SchematicTool.Wire => "Click to add a corner · ends on a pin or wire · Space flips the corner · double-click or Esc ends",
        SchematicTool.Label => "Click to place the label · R moves its text to another side · Esc done",
        SchematicTool.Ground => "Click to place ground · Esc done",
        SchematicTool.Power => "Click to place the supply · Esc done",
        SchematicTool.Probe => "Click a wire, pin or label to put its net on the scope; click it again to take it off · Esc done",
        _ => "Drag to move · drag empty space to select · press a pin to start a wire · W wire · L label · G ground · P power",
    };

    private void Invalidate() => Invalidated?.Invoke(this, EventArgs.Empty);
}

/// <summary>An input device of the running simulation and where it is, or a signal source (no device) and its level.</summary>
/// <param name="Position">0 to 1.</param>
/// <param name="Device">The input device; null for a signal source.</param>
/// <param name="Text">What it is set to, for the drawing.</param>
public readonly record struct LiveControl(double Position, InputDevice? Device, string Text);

/// <summary>The running simulation's input devices and signal sources, as the canvas operates them.</summary>
public interface ILiveControls
{
    /// <summary>What a component is set to; null if it is nothing to operate.</summary>
    LiveControl? Find(ComponentId component);

    /// <summary>Puts an input device in a position, or a signal source at a level (0 to 1).</summary>
    void Operate(ComponentId component, double position);

    /// <summary>Moves a signal source's frequency by a part of its whole range.</summary>
    void Tune(ComponentId component, double delta);
}
