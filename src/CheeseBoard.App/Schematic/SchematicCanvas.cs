using System.Collections.Immutable;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using CheeseBoard.Core.Checks;
using CheeseBoard.Core.Connectivity;
using CheeseBoard.Core.Documents;
using CheeseBoard.Core.Geometry;
using CheeseBoard.Core.Values;
using CheeseBoard.Simulation;
using static CheeseBoard.App.Schematic.SymbolPainter;
using CorePoint = CheeseBoard.Core.Geometry.Point;
using CoreRect = CheeseBoard.Core.Geometry.Rect;
using Point = Avalonia.Point;
using Rect = Avalonia.Rect;
using Transform = CheeseBoard.Core.Geometry.Transform;

namespace CheeseBoard.App.Schematic;

/// <summary>
/// Draws a <see cref="SchematicEditor"/>'s document and forwards input to it in world coordinates. The view maps
/// millimetres to pixels: <c>screen = mm × Zoom + Offset</c>. Middle or right drag pans, the wheel zooms.
/// </summary>
public sealed class SchematicCanvas : Control
{
    public static readonly StyledProperty<SchematicEditor?> EditorProperty =
        AvaloniaProperty.Register<SchematicCanvas, SchematicEditor?>(nameof(Editor));

    private const double HitPixels = 6;
    private const double MinZoom = 0.5;
    private const double MaxZoom = 200;

    private Point _offset;
    private Point? _panFrom;
    private bool _fitted;
    private Project? _netlistFor;
    private Netlist _netlist = Netlist.Empty;
    private Palette? _palette;
    private CorePoint? _hover;

    static SchematicCanvas()
    {
        AffectsRender<SchematicCanvas>(EditorProperty);
        FocusableProperty.OverrideDefaultValue<SchematicCanvas>(true);
        ClipToBoundsProperty.OverrideDefaultValue<SchematicCanvas>(true);
    }

    public SchematicCanvas() => ActualThemeVariantChanged += (_, _) =>
    {
        _palette = null;
        InvalidateVisual();
    };

    public SchematicEditor? Editor
    {
        get => GetValue(EditorProperty);
        set => SetValue(EditorProperty, value);
    }

    /// <summary>Pixels per millimetre.</summary>
    public double Zoom { get; private set; } = 6;

    /// <summary>The world position of a point on the control.</summary>
    public CorePoint ToWorld(Point screen) =>
        new(Units.FromMm((screen.X - _offset.X) / Zoom), Units.FromMm((screen.Y - _offset.Y) / Zoom));

    /// <summary>The control position of a world point.</summary>
    public Point ToScreen(CorePoint world) => new(Mm(world.X) * Zoom + _offset.X, Mm(world.Y) * Zoom + _offset.Y);

    /// <summary>Zooms and pans so that the whole drawing is visible (or the origin, for an empty one).</summary>
    public void ZoomToFit()
    {
        if (Bounds.Width <= 0 || Bounds.Height <= 0 || Editor is not { } editor) return;
        var project = editor.Project;
        var bounds = project.Schematic.Components.Select(c => SchematicGeometry.Bounds(project, c))
            .Concat(project.Schematic.Wires.Select(w => CoreRect.FromCorners(w.A, w.B)))
            .Concat(project.Schematic.Labels.Select(l => new CoreRect(l.Position, l.Position)))
            .Concat(project.Schematic.Ports.Select(o => new CoreRect(o.Position, o.Position)))
            .Aggregate((CoreRect?)null, (acc, r) => acc is { } a ? a.Union(r) : r);
        if (bounds is not { } b)
        {
            Zoom = 6;
            _offset = new Point(Bounds.Width / 2, Bounds.Height / 2);
        }
        else
        {
            var margin = Units.FromMm(10);
            b = b.Inflate(margin);
            Zoom = Math.Clamp(Math.Min(Bounds.Width / Mm(b.Width), Bounds.Height / Mm(b.Height)), MinZoom, 20);
            var center = new Point(Mm(b.Center.X), Mm(b.Center.Y));
            _offset = new Point(Bounds.Width / 2 - center.X * Zoom, Bounds.Height / 2 - center.Y * Zoom);
        }
        InvalidateVisual();
    }

    /// <summary>The world position in the middle of the view.</summary>
    public CorePoint Middle => ToWorld(new Point(Bounds.Width / 2, Bounds.Height / 2));

    /// <summary>Shows the whole drawing if a part of the selection is out of view.</summary>
    public void ShowSelection()
    {
        if (Editor is not { } editor) return;
        var view = CoreRect.FromCorners(ToWorld(default), ToWorld(new Point(Bounds.Width, Bounds.Height)));
        var outside = editor.Project.Schematic.Components.Where(c => editor.Selection.Contains(c.Id))
            .Select(c => SchematicGeometry.Bounds(editor.Project, c)).Any(b => !view.Contains(b.Min) || !view.Contains(b.Max));
        if (outside) ZoomToFit();
    }

    /// <summary>Zooms by a factor around the middle of the view.</summary>
    public void ZoomBy(double factor)
    {
        var at = new Point(Bounds.Width / 2, Bounds.Height / 2);
        var zoom = Math.Clamp(Zoom * factor, MinZoom, MaxZoom);
        _offset = at - (at - _offset) * (zoom / Zoom);
        Zoom = zoom;
        InvalidateVisual();
    }

    // A newly loaded document (New, Open, an example) is shown whole.
    private void OnEditorPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(SchematicEditor.History)) ZoomToFit();
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == EditorProperty)
        {
            if (change.OldValue is SchematicEditor old)
            {
                old.Invalidated -= OnEditorInvalidated;
                old.RevealRequested -= OnRevealRequested;
                old.PropertyChanged -= OnEditorPropertyChanged;
            }
            if (change.NewValue is SchematicEditor editor)
            {
                editor.Invalidated += OnEditorInvalidated;
                editor.RevealRequested += OnRevealRequested;
                editor.PropertyChanged += OnEditorPropertyChanged;
            }
            _fitted = false;
        }
    }

    protected override void OnSizeChanged(SizeChangedEventArgs e)
    {
        base.OnSizeChanged(e);
        if (!_fitted && e.NewSize.Width > 0)
        {
            _fitted = true;
            ZoomToFit();
        }
    }

    private void OnEditorInvalidated(object? sender, EventArgs e) => InvalidateVisual();

    // Pans a point into the middle of the view if it is outside or near the edge (zoom stays).
    private void OnRevealRequested(object? sender, CorePoint world)
    {
        var at = ToScreen(world);
        var margin = Math.Min(60, Math.Min(Bounds.Width, Bounds.Height) / 4);
        if (at.X >= margin && at.Y >= margin && at.X <= Bounds.Width - margin && at.Y <= Bounds.Height - margin) return;
        _offset += new Point(Bounds.Width / 2 - at.X, Bounds.Height / 2 - at.Y);
        InvalidateVisual();
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        Focus();
        var point = e.GetCurrentPoint(this);
        if (point.Properties.IsMiddleButtonPressed || point.Properties.IsRightButtonPressed)
        {
            _panFrom = point.Position;
            e.Pointer.Capture(this);
            return;
        }
        if (point.Properties.IsLeftButtonPressed && Editor is { } editor)
        {
            e.Pointer.Capture(this);
            editor.PointerPressed(ToWorld(point.Position), Tolerance, Modifiers(e.KeyModifiers), e.ClickCount);
        }
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        var position = e.GetPosition(this);
        if (_panFrom is { } from)
        {
            _offset += position - from;
            _panFrom = position;
            InvalidateVisual();
            return;
        }
        _hover = ToWorld(position);
        Editor?.PointerMoved(ToWorld(position));
        // A hand over what the simulation lets you operate.
        var operable = Editor?.IsControlAt(ToWorld(position), Tolerance) == true;
        if (operable != _overControl)
        {
            _overControl = operable;
            Cursor = operable ? new Cursor(StandardCursorType.Hand) : Cursor.Default;
        }
        if (Editor?.Frame is not null) InvalidateVisual();
    }

    protected override void OnPointerExited(PointerEventArgs e)
    {
        base.OnPointerExited(e);
        _hover = null;
        if (Editor?.Frame is not null) InvalidateVisual();
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        e.Pointer.Capture(null);
        if (_panFrom is not null)
        {
            _panFrom = null;
            return;
        }
        if (e.InitialPressMouseButton == MouseButton.Left) Editor?.PointerReleased(ToWorld(e.GetPosition(this)), Modifiers(e.KeyModifiers));
    }

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        base.OnPointerWheelChanged(e);
        var at = e.GetPosition(this);
        // While simulating, the wheel over a pot turns it, over a switch moves it and over a signal source tunes it.
        if (Editor is { Frame: not null } editor
            && SchematicGeometry.HitTest(editor.Project, ToWorld(at), Tolerance) is ComponentHit hit && editor.Turn(hit.Id, e.Delta.Y * 0.05))
        {
            e.Handled = true;
            return;
        }
        var factor = Math.Pow(1.2, e.Delta.Y);
        var zoom = Math.Clamp(Zoom * factor, MinZoom, MaxZoom);
        // Keep the point under the pointer where it is.
        _offset = at - (at - _offset) * (zoom / Zoom);
        Zoom = zoom;
        InvalidateVisual();
        e.Handled = true;
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Key == Key.Home || (e.Key == Key.F && e.KeyModifiers == KeyModifiers.None))
        {
            ZoomToFit();
            e.Handled = true;
            return;
        }
        if (Editor is not { } editor) return;
        if (e.KeyModifiers is KeyModifiers.Control or KeyModifiers.Meta && e.Key is Key.C or Key.X or Key.V)
        {
            e.Handled = true;
            _ = ClipboardAsync(editor, e.Key);
            return;
        }
        if (editor.KeyPressed(e.Key.ToString(), Modifiers(e.KeyModifiers))) e.Handled = true;
    }

    /// <summary>Copy, cut or paste through the system clipboard; a paste lands at the pointer, or mid-view.</summary>
    public async Task ClipboardAsync(SchematicEditor editor, Key key)
    {
        if (TopLevel.GetTopLevel(this)?.Clipboard is not { } clipboard) return;
        switch (key)
        {
            case Key.C when editor.CopySelection() is { } copied:
                await clipboard.SetTextAsync(copied);
                break;
            case Key.X when editor.CutSelection() is { } cut:
                await clipboard.SetTextAsync(cut);
                break;
            case Key.V:
                var text = await clipboard.TryGetTextAsync();
                var at = IsPointerOver ? editor.Cursor : ToWorld(new Point(Bounds.Width / 2, Bounds.Height / 2));
                editor.Paste(text, at);
                break;
        }
    }

    private long Tolerance => Units.FromMm(HitPixels / Zoom);

    private static EditorModifiers Modifiers(KeyModifiers m) =>
        (m.HasFlag(KeyModifiers.Shift) ? EditorModifiers.Shift : 0) | (m.HasFlag(KeyModifiers.Control) || m.HasFlag(KeyModifiers.Meta) ? EditorModifiers.Control : 0);

    public override void Render(DrawingContext context)
    {
        var palette = _palette ??= Palette.Resolve(this);
        context.FillRectangle(palette.Background, new Rect(Bounds.Size));
        DrawGrid(context, palette);
        if (Editor is not { } editor) return;
        var project = editor.Project;
        if (!ReferenceEquals(project, _netlistFor))
        {
            _netlist = SchematicNetlist.Compute(project);
            _netlistFor = project;
        }

        using (context.PushTransform(new Matrix(Zoom, 0, 0, Zoom, _offset.X, _offset.Y)))
        {
            DrawDocument(context, editor, project, palette);
            if (editor.Frame is { } running && editor.ShowCurrents) DrawCurrents(context, running, palette);
            DrawToolOverlay(context, editor, palette);
            if (editor.ShowDiagnostics) DrawDiagnostics(context, editor, palette);
            DrawProbes(context, editor, project);
        }
        if (editor.Frame is { } frame && _hover is { } hover) DrawReadout(context, project, frame, hover, palette);
        if (editor.RubberBand is { } band)
        {
            var r = new Rect(ToScreen(band.Min), ToScreen(band.Max));
            context.DrawRectangle(palette.SelectionFill, new Pen(palette.Selection, 1), r);
        }
    }

    private void DrawGrid(DrawingContext dc, Palette palette)
    {
        // Dots every 0.1" (two grid steps), thinned out when they would crowd.
        var stepMm = Mm(2 * Units.SchematicGrid);
        while (stepMm * Zoom < 10)
        {
            stepMm *= 5;
        }
        var step = stepMm * Zoom;
        var x0 = _offset.X % step;
        var y0 = _offset.Y % step;
        for (var x = x0; x < Bounds.Width; x += step)
        {
            for (var y = y0; y < Bounds.Height; y += step)
            {
                dc.FillRectangle(palette.Grid, new Rect(Math.Round(x), Math.Round(y), 1, 1));
            }
        }
    }

    private void DrawDocument(DrawingContext dc, SchematicEditor editor, Project project, Palette palette)
    {
        var s = project.Schematic;
        var selection = editor.Selection;
        var wirePen = new Pen(palette.Wire, 0.25, lineCap: PenLineCap.Round);
        var selectedWirePen = new Pen(palette.Selection, 0.45, lineCap: PenLineCap.Round);
        var voltages = editor.Frame is { } frame ? VoltageColours(frame, palette, Swings(frame)) : null;
        var voltagePens = voltages is null ? null : VoltagePens(voltages);
        foreach (var w in s.Wires)
        {
            var pen = selection.Contains(w.Id) ? selectedWirePen
                : voltagePens is not null && _netlist.ElementNets.TryGetValue(w.Id, out var net) ? voltagePens(net) : wirePen;
            dc.DrawLine(pen, Mm(w.A), Mm(w.B));
        }
        foreach (var j in SchematicGeometry.Junctions(project))
        {
            // While it runs a junction has its wires' colour, not the accent's.
            var brush = voltages is not null && s.Wires.FirstOrDefault(w => w.A == j || w.B == j) is { } at && _netlist.ElementNets.TryGetValue(at.Id, out var net)
                ? new ImmutableSolidColorBrush(voltages(net))
                : palette.Wire;
            dc.DrawEllipse(brush, null, Mm(j), 0.5, 0.5);
        }

        foreach (var c in s.Components)
        {
            var part = project.FindPart(c.PartId);
            if (part is null) continue;
            var selected = selection.Contains(c.Id);
            if (selected)
            {
                var body = SchematicGeometry.Bounds(project, c).Inflate(Units.FromMm(0.6));
                dc.DrawRectangle(palette.SelectionFill, null, new Rect(Mm(body.Min), Mm(body.Max)), 0.5, 0.5);
            }
            // While it runs, pins and two-pin bodies show their voltages like the wires do (a selected part its selection).
            Func<Core.Library.SymbolPin, Color?>? pinColour = voltages is null || selected ? null
                : pin => _netlist.NetOf(new PinRef(c.Id, pin.Number))?.Name is { } net ? voltages(net) : null;
            // An input device is drawn in its position: where it is while it runs, else where it starts.
            var (symbol, value) = (part.Symbol, c.Value);
            var live = editor.Frame is null ? null : editor.LiveControls?.Find(c.Id);
            if (live is { Device: null } signal) value = signal.Text;
            if (Core.Library.InputDevice.Of(project, c) is { } device)
            {
                if (Core.Library.BuiltInParts.ShapesAt(part.Id, device, live?.Position ?? device.Start) is { } shapes) symbol = symbol with { Shapes = shapes };
                if (live is { } now && device.Positions == 0) value = $"{c.Value}  {now.Text}";
            }
            DrawSymbol(dc, symbol, c.Placement, selected ? palette.Selection : palette.Line, palette.Body, palette.Muted, pinColour: pinColour,
                conduction: pinColour is null || editor.Frame is not { } current ? null : Conduction(current, c, part));
            DrawComponentTexts(dc, c with { Value = value }, c.Placement.Apply(part.Symbol.Body), SchematicGeometry.Bounds(project, c),
                [.. SchematicGeometry.PinEnds(project, c).Select(e => e.At)], palette);
        }

        var unconnectedPen = new Pen(palette.Unconnected, 0.15);
        foreach (var pin in _netlist.Unconnected)
        {
            var c = s.Find(pin.Component);
            if (c is null) continue;
            var at = SchematicGeometry.PinEnds(project, c).FirstOrDefault(e => e.Pin == pin.Pin).At;
            var p = Mm(at);
            dc.DrawLine(unconnectedPen, p + new Point(-0.4, -0.4), p + new Point(0.4, 0.4));
            dc.DrawLine(unconnectedPen, p + new Point(-0.4, 0.4), p + new Point(0.4, -0.4));
        }

        foreach (var l in s.Labels)
        {
            DrawLabel(dc, l, selection.Contains(l.Id) ? palette.Selection : palette.Label);
        }
        foreach (var o in s.Ports)
        {
            // A supply or ground symbol shows its voltage too: the rail is the brightest thing on the drawing.
            var brush = selection.Contains(o.Id) ? palette.Selection
                : voltages is not null && _netlist.ElementNets.TryGetValue(o.Id, out var net) ? new ImmutableSolidColorBrush(voltages(net))
                : palette.Line;
            DrawPort(dc, o.Net, o.Position, o.Style, brush);
        }
    }

    private static void DrawComponentTexts(DrawingContext dc, SchematicComponent c, CoreRect body, CoreRect bounds, IReadOnlyList<CorePoint> pins, Palette palette)
    {
        var size = TextSize;
        // Pins leaving at the top or bottom (an upright part, a transistor) put the text at the side; pins only at the
        // sides (a part lying down) put it above and below.
        var upright = pins.Any(p => p.Y < body.Min.Y || p.Y > body.Max.Y) || (pins.Count == 0 && body.Height >= body.Width);
        if (upright && pins.Any(p => p.X >= body.Max.X && Math.Abs(p.Y - body.Center.Y) < Units.FromMm(p.X > body.Max.X ? 3 : 1)) && body.Width > Units.FromMm(4))
        {
            // Pins on every side (an IC box, an op-amp with its supplies): at the right corners, clear of them all.
            var x = Mm(body.Max.X) + 0.2;
            DrawText(dc, c.Designator, new Point(x, Mm(body.Min.Y) - 0.2), size, palette.Text, TextAnchor.BottomLeft);
            DrawText(dc, c.Value, new Point(x, Mm(body.Max.Y) + 0.2), size, palette.Muted, TextAnchor.TopLeft);
        }
        else if (upright)
        {
            // Designator and value to the right of the body, clear of pins sticking out that side.
            var x = Mm(Math.Max(body.Max.X, Math.Min(bounds.Max.X, body.Max.X + Units.FromMm(1.3)))) + 0.6;
            var y = Mm(body.Center.Y);
            DrawText(dc, c.Designator, new Point(x, y - 0.1), size, palette.Text, TextAnchor.BottomLeft);
            DrawText(dc, c.Value, new Point(x, y + 0.1), size, palette.Muted, TextAnchor.TopLeft);
        }
        else
        {
            var x = Mm(body.Center.X);
            DrawText(dc, c.Designator, new Point(x, Mm(body.Min.Y) - 0.4), size, palette.Text, TextAnchor.Bottom);
            DrawText(dc, c.Value, new Point(x, Mm(body.Max.Y) + 0.4), size, palette.Muted, TextAnchor.Top);
        }
    }

    private static void DrawLabel(DrawingContext dc, NetLabel label, IBrush brush)
    {
        var p = Mm(label.Position);
        var pen = new Pen(brush, 0.2);
        var anchor = label.Rotation switch
        {
            Rotation.R180 => TextAnchor.Right,
            Rotation.R90 => TextAnchor.Top,
            Rotation.R270 => TextAnchor.Bottom,
            _ => TextAnchor.Left,
        };
        dc.DrawEllipse(null, pen, p, 0.3, 0.3);
        var offset = anchor switch
        {
            TextAnchor.Right => new Point(-0.5, -0.9),
            TextAnchor.Top => new Point(0, 0.5),
            TextAnchor.Bottom => new Point(0, -0.5),
            _ => new Point(0.5, -0.9),
        };
        DrawText(dc, label.Name, p + offset, TextSize, brush, anchor);
    }

    private static void DrawPort(DrawingContext dc, string net, CorePoint position, PowerStyle style, IBrush brush)
    {
        var p = Mm(position);
        var pen = new Pen(brush, 0.25, lineCap: PenLineCap.Round);
        if (style == PowerStyle.Ground)
        {
            dc.DrawLine(pen, p, p + new Point(0, 1.27));
            dc.DrawLine(pen, p + new Point(-1.3, 1.27), p + new Point(1.3, 1.27));
            dc.DrawLine(pen, p + new Point(-0.8, 1.8), p + new Point(0.8, 1.8));
            dc.DrawLine(pen, p + new Point(-0.3, 2.33), p + new Point(0.3, 2.33));
            // A ground renamed to another net (AGND) says so; plain GND needs no words.
            if (!string.Equals(net, "GND", StringComparison.OrdinalIgnoreCase)) DrawText(dc, net, p + new Point(0, 2.7), TextSize, brush, TextAnchor.Top);
        }
        else
        {
            dc.DrawLine(pen, p, p + new Point(0, -1.27));
            dc.DrawLine(pen, p + new Point(-1.3, -1.27), p + new Point(1.3, -1.27));
            DrawText(dc, net, p + new Point(0, -1.6), TextSize, brush, TextAnchor.Bottom);
        }
    }

    // How open a transistor is, for its symbol: from the resistance it presents between collector and emitter (drain
    // and source) right now, on a scale of decades: 30 Ω or less is fully open, 1 MΩ or more is shut. A class-A stage
    // sits about half way; a switch jumps between the ends. Null for anything but a transistor.
    private (string First, string Second, double Open)? Conduction(SimulationFrame frame, SchematicComponent c, Core.Library.Part part)
    {
        if (part.Spice is not { Kind: Core.Library.SpiceKind.Bjt or Core.Library.SpiceKind.Jfet or Core.Library.SpiceKind.Mosfet, Pins.Length: >= 3 } spice) return null;
        var (first, second) = (spice.Pins[0], spice.Pins[2]);
        double? Voltage(string name) => part.Symbol.Pins.FirstOrDefault(p => p.Name == name) is { } pin
            && _netlist.NetOf(new PinRef(c.Id, pin.Number))?.Name is { } net && double.IsFinite(frame.Voltage(net)) ? frame.Voltage(net) : null;
        if (Voltage(first) is not { } v1 || Voltage(second) is not { } v2
            || part.Symbol.Pins.FirstOrDefault(p => p.Name == first) is not { } through
            || !frame.PinCurrents.TryGetValue(new PinRef(c.Id, through.Number), out var current))
        {
            return null;
        }
        var amps = Math.Abs(current);
        if (amps < 1e-9) return (first, second, 0);
        var ohms = Math.Max(Math.Abs(v1 - v2), 1e-6) / amps;
        return (first, second, Math.Clamp((6 - Math.Log10(ohms)) / (6 - Math.Log10(30)), 0, 1));
    }

    // Each net's recent lowest and highest voltage, followed from frame to frame: what its signal swings between.
    private readonly Dictionary<string, (double Low, double High)> _swings = new(StringComparer.Ordinal);
    private SimulationFrame? _swingsAt;

    private Dictionary<string, (double Low, double High)> Swings(SimulationFrame frame)
    {
        if (ReferenceEquals(frame, _swingsAt)) return _swings;
        // A new run (or its warm-up, while the capacitors charge) starts over.
        if (frame.WarmingUp || _swingsAt is null || frame.Time < _swingsAt.Time) _swings.Clear();
        _swingsAt = frame;
        foreach (var (net, v) in frame.Voltages)
        {
            if (!double.IsFinite(v)) continue;
            if (!_swings.TryGetValue(net, out var range))
            {
                _swings[net] = (v, v);
                continue;
            }
            // The range closes in slowly, so it follows a signal that fades or a bias that settles.
            var shrink = (range.High - range.Low) * 0.015;
            _swings[net] = (Math.Min(v, range.Low + shrink), Math.Max(v, range.High - shrink));
        }
        return _swings;
    }

    // What the colours say while the circuit runs. A net that carries a signal shows the signal: green while it is
    // above the middle of its own swing, red while below, however small the swing is beside the supply (so a 10 mV
    // input and the 1 V output it becomes both show, and an inverting stage shows as opposite colours). A steady net
    // shows its voltage as Falstad does: neutral at 0 V, green toward the most positive voltage of the circuit, red
    // toward the most negative.
    private static Func<string, Color> VoltageColours(SimulationFrame frame, Palette palette, Dictionary<string, (double Low, double High)> swings)
    {
        var scale = Math.Max(1, frame.Voltages.Values.Where(double.IsFinite).Select(Math.Abs).DefaultIfEmpty(0).Max());
        var neutral = Colour(palette.Muted);
        var (positive, negative) = (Colour(palette.Positive), Colour(palette.Unconnected));
        var colours = new Dictionary<string, Color>();
        return net =>
        {
            if (colours.TryGetValue(net, out var colour)) return colour;
            var v = frame.Voltage(net);
            if (!double.IsFinite(v))
            {
                colour = neutral;
            }
            else if (swings.TryGetValue(net, out var range) && range.High - range.Low > scale * 2e-5)
            {
                var side = Math.Clamp((2 * v - range.High - range.Low) / (range.High - range.Low), -1, 1);
                colour = Lerp(neutral, side >= 0 ? positive : negative, Math.Pow(Math.Abs(side), 0.6));
            }
            else
            {
                colour = Lerp(neutral, v >= 0 ? positive : negative, Math.Pow(Math.Min(1, Math.Abs(v) / scale), 0.4));
            }
            colours[net] = colour;
            return colour;
        };
    }

    private static Func<string, IPen> VoltagePens(Func<string, Color> colours)
    {
        var pens = new Dictionary<string, IPen>();
        return net =>
        {
            if (!pens.TryGetValue(net, out var pen)) pens[net] = pen = new ImmutablePen(new ImmutableSolidColorBrush(colours(net)), 0.3, lineCap: PenLineCap.Round);
            return pen;
        };
    }

    private static Color Colour(IBrush brush) => brush is ISolidColorBrush solid ? solid.Color : Colors.Gray;

    private static Color Lerp(Color a, Color b, double t) => Color.FromArgb(
        (byte)(a.A + (b.A - a.A) * t), (byte)(a.R + (b.R - a.R) * t), (byte)(a.G + (b.G - a.G) * t), (byte)(a.B + (b.B - a.B) * t));

    // The voltage of the net under the pointer, in a small box beside it.
    private void DrawReadout(DrawingContext dc, Project project, SimulationFrame frame, CorePoint hover, Palette palette)
    {
        var net = SchematicGeometry.HitTest(project, hover, Tolerance * 2) switch
        {
            PinHit pin => _netlist.NetOf(pin.Pin)?.Name,
            ElementHit element => _netlist.ElementNets.GetValueOrDefault(element.Id),
            _ => null,
        };
        if (net is null || !double.IsFinite(frame.Voltage(net))) return;
        var text = $"{net}  {ValueText.Format(frame.Voltage(net), Unit.Volt)}";
        var at = ToScreen(hover) + new Point(14, -10);
        var formatted = new FormattedText(text, System.Globalization.CultureInfo.InvariantCulture, FlowDirection.LeftToRight, Typeface.Default, 12, palette.Text);
        var box = new Rect(at.X - 6, at.Y - formatted.Height - 3, formatted.Width + 12, formatted.Height + 6);
        dc.DrawRectangle(palette.Body, new Pen(palette.Grid, 1), box, 4, 4);
        dc.DrawText(formatted, new Point(at.X, at.Y - formatted.Height));
    }

    private bool _overControl;

    private readonly System.Diagnostics.Stopwatch _dotClock = System.Diagnostics.Stopwatch.StartNew();
    private ImmutableArray<WireSegment> _dotSegments;
    private double[] _dotPhase = [];
    private double _dotWall;
    private double _dotTime = double.NaN;

    /// <summary>The dots' spacing along a wire, in millimetres.</summary>
    private const double DotSpacing = 2.54;

    // Falstad-style current dots: they move along each wire piece the way its current flows, faster for more current
    // (on a log scale, so microamps and amps both read), and stand still while paused.
    private void DrawCurrents(DrawingContext dc, SimulationFrame frame, Palette palette)
    {
        if (frame.Segments.IsEmpty || frame.Currents.Length != frame.Segments.Length) return;
        if (_dotSegments != frame.Segments)
        {
            _dotSegments = frame.Segments;
            _dotPhase = new double[frame.Segments.Length];
        }
        var now = _dotClock.Elapsed.TotalSeconds;
        var dt = frame.Time != _dotTime ? Math.Min(now - _dotWall, 0.1) : 0;
        (_dotWall, _dotTime) = (now, frame.Time);
        for (var k = 0; k < frame.Segments.Length; ++k)
        {
            var amps = frame.Currents[k];
            var magnitude = Math.Abs(amps);
            if (!(magnitude >= 1e-6)) continue;
            var speed = 3 * (1 + Math.Log10(magnitude / 1e-6));
            var phase = (_dotPhase[k] + Math.Sign(amps) * speed * dt) % DotSpacing;
            if (phase < 0) phase += DotSpacing;
            _dotPhase[k] = phase;
            var (a, b) = (Mm(frame.Segments[k].A), Mm(frame.Segments[k].B));
            var length = Math.Sqrt((b.X - a.X) * (b.X - a.X) + (b.Y - a.Y) * (b.Y - a.Y));
            for (var d = phase; d < length; d += DotSpacing)
            {
                dc.DrawEllipse(palette.Text, null, a + (b - a) * (d / length), 0.3, 0.3);
            }
        }
    }

    // A dot in its trace colour on the middle of the longest wire of each probed net (or on its label).
    private void DrawProbes(DrawingContext dc, SchematicEditor editor, Project project)
    {
        foreach (var (net, colour) in editor.ProbedNets)
        {
            var brush = this.TryFindResource(ScopeView.ColourKey(colour), ActualThemeVariant, out var v) && v is IBrush b ? b : Brushes.Gray;
            var wire = project.Schematic.Wires.Where(w => _netlist.ElementNets.GetValueOrDefault(w.Id) == net)
                .OrderByDescending(w => Math.Abs(w.B.X - w.A.X) + Math.Abs(w.B.Y - w.A.Y)).FirstOrDefault();
            var at = wire is not null ? new CorePoint((wire.A.X + wire.B.X) / 2, (wire.A.Y + wire.B.Y) / 2)
                : project.Schematic.Labels.FirstOrDefault(l => l.Name == net)?.Position;
            if (at is null) continue;
            dc.DrawEllipse(brush, new Pen(Palette.Resolve(this).Background, 0.25), Mm(at.Value), 0.8, 0.8);
        }
    }

    // A ring at each problem, coloured by severity, with the worst on top.
    private static void DrawDiagnostics(DrawingContext dc, SchematicEditor editor, Palette palette)
    {
        foreach (var d in editor.Diagnostics.Reverse())
        {
            if (d.At is not { } at) continue;
            var brush = d.Severity switch
            {
                Severity.Error => palette.Error,
                Severity.Warning => palette.Warning,
                _ => palette.Info,
            };
            dc.DrawEllipse(null, new Pen(brush, 0.3), Mm(at), 1.1, 1.1);
        }
    }

    private void DrawToolOverlay(DrawingContext dc, SchematicEditor editor, Palette palette)
    {
        var cursor = editor.Cursor;
        switch (editor.Tool)
        {
            case SchematicTool.Place when editor.PlacingPart is { } part:
                DrawSymbol(dc, part.Symbol, new Transform(cursor, editor.PlacingRotation, editor.PlacingMirrored), palette.Ghost, palette.Body, palette.Ghost);
                break;
            case SchematicTool.Wire:
                if (editor.WireStart is { } start)
                {
                    var corner = editor.WireCorner(start, cursor);
                    var pen = new Pen(palette.Wire, 0.25, dashStyle: new DashStyle([2, 2], 0), lineCap: PenLineCap.Round);
                    dc.DrawLine(pen, Mm(start), Mm(corner));
                    dc.DrawLine(pen, Mm(corner), Mm(cursor));
                }
                DrawCross(dc, cursor, palette.Wire);
                break;
            case SchematicTool.Label:
                DrawLabel(dc, new NetLabel(default, editor.LabelName, cursor, editor.LabelRotation), palette.Ghost);
                break;
            case SchematicTool.Ground:
                DrawPort(dc, "GND", cursor, PowerStyle.Ground, palette.Ghost);
                break;
            case SchematicTool.Power:
                DrawPort(dc, editor.PowerName, cursor, PowerStyle.Rail, palette.Ghost);
                break;
        }
    }

    private void DrawCross(DrawingContext dc, CorePoint at, IBrush brush)
    {
        var p = Mm(at);
        var pen = new Pen(brush, 1 / Zoom);
        var size = 6 / Zoom;
        dc.DrawLine(pen, p + new Point(-size, 0), p + new Point(size, 0));
        dc.DrawLine(pen, p + new Point(0, -size), p + new Point(0, size));
    }
}
