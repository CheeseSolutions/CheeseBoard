using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using CheeseBoard.App.Schematic;
using CheeseBoard.Core.Checks;
using CheeseBoard.Core.Geometry;
using CheeseBoard.Core.Layouts;
using Point = Avalonia.Point;
using Rect = Avalonia.Rect;

namespace CheeseBoard.App.Layouts;

/// <summary>
/// Draws a <see cref="LayoutEditor"/>'s board and forwards input to it in board pitches. The board itself is drawn in
/// physical colours (tan board, copper pads, silver wire, the parts' own colours); overlays (selection, air wires,
/// problems) in theme colours. The solder side is the mirror image, with the wires in front. Middle or right drag pans,
/// the wheel zooms.
/// </summary>
public sealed class LayoutCanvas : Control
{
    public static readonly StyledProperty<LayoutEditor?> EditorProperty = AvaloniaProperty.Register<LayoutCanvas, LayoutEditor?>(nameof(Editor));

    private const double MinZoom = 4;
    private const double MaxZoom = 120;

    // The board's physical colours.
    private static readonly IBrush BoardBrush = FootprintPainter.Brush("#7b5b3a");
    private static readonly IBrush BoardEdge = FootprintPainter.Brush("#553c24");
    private static readonly IBrush CopperBrush = FootprintPainter.Brush("#c98a4f");
    private static readonly IBrush HoleBrush = FootprintPainter.Brush("#2a1c10");
    private static readonly IBrush WireBrush = FootprintPainter.Brush("#d4d7dc");
    private static readonly IBrush SolderBrush = FootprintPainter.Brush("#b8bcc2");
    private static readonly IBrush InkBrush = FootprintPainter.Brush("#f3ead9");
    private static readonly IBrush OutlineBrush = FootprintPainter.Brush("#b3f3ead9");
    private static readonly IBrush BreadBrush = FootprintPainter.Brush("#eeece4");
    private static readonly IBrush BreadEdge = FootprintPainter.Brush("#c9c6ba");
    private static readonly IBrush GrooveBrush = FootprintPainter.Brush("#d6d3c7");
    private static readonly IBrush BreadHoleBrush = FootprintPainter.Brush("#3f3f42");
    // Solder mask, the copper under it on the near and the far side, and bare pads.
    private static readonly IBrush MaskBrush = FootprintPainter.Brush("#1c5c38");
    private static readonly IBrush MaskEdge = FootprintPainter.Brush("#0f3a22");
    private static readonly IBrush NearCopper = FootprintPainter.Brush("#54b072");
    private static readonly IBrush FarCopper = FootprintPainter.Brush("#2c6f8e");
    private static readonly IBrush SilkBrush = FootprintPainter.Brush("#99ffffff");
    private static readonly IBrush PadBrush = FootprintPainter.Brush("#e3c16f");
    private static readonly IBrush MarkOnLight = FootprintPainter.Brush("#0f766e");
    private static readonly IBrush MarkFillOnLight = FootprintPainter.Brush("#400f766e");
    private static readonly IBrush MarkOnDark = FootprintPainter.Brush("#5ef2dc");
    private static readonly IBrush MarkFillOnDark = FootprintPainter.Brush("#505ef2dc");
    private static readonly IBrush PlusBrush = FootprintPainter.Brush("#d8423a");
    private static readonly IBrush MinusBrush = FootprintPainter.Brush("#2f5fb8");

    private Point _offset;
    private Point? _panFrom;
    private bool _fitted;
    private Palette? _palette;
    private Vec2? _hover;

    static LayoutCanvas()
    {
        AffectsRender<LayoutCanvas>(EditorProperty);
        FocusableProperty.OverrideDefaultValue<LayoutCanvas>(true);
        ClipToBoundsProperty.OverrideDefaultValue<LayoutCanvas>(true);
    }

    public LayoutCanvas() => ActualThemeVariantChanged += (_, _) =>
    {
        _palette = null;
        InvalidateVisual();
    };

    public LayoutEditor? Editor
    {
        get => GetValue(EditorProperty);
        set => SetValue(EditorProperty, value);
    }

    /// <summary>Pixels per hole pitch.</summary>
    public double Zoom { get; private set; } = 24;

    private bool Mirrored => Editor?.SolderSide == true;

    private int Columns => Editor?.Layout?.Board.Columns ?? 30;

    /// <summary>The board position (pitches, top view) under a point of the control.</summary>
    public Vec2 ToBoard(Point screen)
    {
        var x = (screen.X - _offset.X) / Zoom;
        return new(Mirrored ? Columns - 1 - x : x, (screen.Y - _offset.Y) / Zoom);
    }

    /// <summary>The control point of a board position.</summary>
    public Point ToScreen(Vec2 board) => new((Mirrored ? Columns - 1 - board.X : board.X) * Zoom + _offset.X, board.Y * Zoom + _offset.Y);

    /// <summary>Shows the whole board.</summary>
    public void ZoomToFit()
    {
        if (Bounds.Width <= 0 || Bounds.Height <= 0 || Editor?.Layout is not { } layout) return;
        // With the shafts that stick out over its edge.
        var shown = Editor.Analysis?.Placed.Select(p => p.Footprint.Overhang is { } shaft ? p.Placement.Apply(shaft) : (Rect2?)null).OfType<Rect2>() ?? [];
        var outline = shown.Aggregate(layout.Board.Outline, (a, b) => a.Union(b)).Inflate(1.5);
        Zoom = Math.Clamp(Math.Min(Bounds.Width / outline.Width, Bounds.Height / outline.Height), MinZoom, MaxZoom);
        var centre = outline.Center;
        _offset = new Point(Bounds.Width / 2 - centre.X * Zoom, Bounds.Height / 2 - centre.Y * Zoom);
        InvalidateVisual();
    }

    public void ZoomBy(double factor)
    {
        var at = new Point(Bounds.Width / 2, Bounds.Height / 2);
        var zoom = Math.Clamp(Zoom * factor, MinZoom, MaxZoom);
        _offset = at - (at - _offset) * (zoom / Zoom);
        Zoom = zoom;
        InvalidateVisual();
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property != EditorProperty) return;
        if (change.OldValue is LayoutEditor old)
        {
            old.Invalidated -= OnInvalidated;
            old.RevealRequested -= OnReveal;
        }
        if (change.NewValue is LayoutEditor editor)
        {
            editor.Invalidated += OnInvalidated;
            editor.RevealRequested += OnReveal;
        }
        // Each layout keeps its own zoom and scroll; one never shown is fitted.
        if (change.OldValue is LayoutEditor leaving && _fitted) leaving.View = (Zoom, _offset.X, _offset.Y);
        _fitted = false;
        if ((change.NewValue as LayoutEditor)?.View is { } view)
        {
            (Zoom, _offset, _fitted) = (view.Zoom, new Point(view.X, view.Y), true);
            InvalidateVisual();
        }
        else if (Bounds.Width > 0)
        {
            _fitted = true;
            ZoomToFit();
        }
    }

    private void OnInvalidated(object? sender, EventArgs e) => InvalidateVisual();

    private void OnReveal(object? sender, GridPoint hole)
    {
        var at = ToScreen(hole);
        if (at.X >= 40 && at.Y >= 40 && at.X <= Bounds.Width - 40 && at.Y <= Bounds.Height - 40) return;
        _offset += new Point(Bounds.Width / 2 - at.X, Bounds.Height / 2 - at.Y);
        InvalidateVisual();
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
            editor.PointerPressed(ToBoard(point.Position), Modifiers(e.KeyModifiers), e.ClickCount);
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
        _hover = ToBoard(position);
        Editor?.PointerMoved(_hover.Value);
        InvalidateVisual();
    }

    protected override void OnPointerExited(PointerEventArgs e)
    {
        base.OnPointerExited(e);
        _hover = null;
        InvalidateVisual();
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
        if (e.InitialPressMouseButton == MouseButton.Left) Editor?.PointerReleased(ToBoard(e.GetPosition(this)), Modifiers(e.KeyModifiers));
    }

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        base.OnPointerWheelChanged(e);
        var at = e.GetPosition(this);
        var zoom = Math.Clamp(Zoom * Math.Pow(1.2, e.Delta.Y), MinZoom, MaxZoom);
        _offset = at - (at - _offset) * (zoom / Zoom);
        Zoom = zoom;
        InvalidateVisual();
        e.Handled = true;
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (Editor is not { } editor) return;
        var handled = true;
        var control = Modifiers(e.KeyModifiers).HasFlag(EditorModifiers.Control);
        var shift = e.KeyModifiers.HasFlag(KeyModifiers.Shift);
        // While a search runs only the view is for the keys, and Esc to stop it.
        if (editor.IsWorking && e.Key is not (Key.Escape or Key.Home or Key.F)) return;
        switch (e.Key)
        {
            case Key.Escape when editor.IsWorking:
                editor.StopWork();
                break;
            case Key.Escape:
                // One step back at a time: the wire or part in hand, then the tool, then the selection.
                if (editor.Tool == LayoutTool.Select) editor.ClearSelection();
                else if (editor.TracePath.IsEmpty && editor.TrackPath.IsEmpty && editor.JumperStart is null && editor.Placing is null) editor.SelectTool(LayoutTool.Select);
                else editor.Cancel();
                break;
            case Key.Enter:
                editor.FinishTrace();
                break;
            case Key.R when e.KeyModifiers == KeyModifiers.None:
                editor.Rotate();
                break;
            case Key.Delete or Key.Back:
                editor.DeleteSelection();
                break;
            case Key.L when e.KeyModifiers == KeyModifiers.None:
                editor.ToggleLock();
                break;
            case Key.T when e.KeyModifiers == KeyModifiers.None:
                editor.SelectTool(LayoutTool.Trace);
                break;
            case Key.J when e.KeyModifiers == KeyModifiers.None:
                editor.SelectTool(LayoutTool.Jumper);
                break;
            case Key.C when e.KeyModifiers == KeyModifiers.None:
                editor.SelectTool(LayoutTool.Cut);
                break;
            case Key.M when e.KeyModifiers == KeyModifiers.None:
                editor.SelectTool(LayoutTool.Screw);
                break;
            case Key.X when e.KeyModifiers == KeyModifiers.None:
                editor.SwitchLayer();
                break;
            case Key.V when e.KeyModifiers == KeyModifiers.None:
                editor.AddVia();
                break;
            case Key.F when e.KeyModifiers == KeyModifiers.None:
                editor.SolderSide = !editor.SolderSide;
                break;
            case Key.Home:
                ZoomToFit();
                break;
            case Key.Z when control && shift:
            case Key.Y when control:
                editor.Schematic.Redo();
                break;
            case Key.Z when control:
                editor.Schematic.Undo();
                break;
            case Key.A when control:
                editor.SelectAll();
                break;
            default:
                handled = false;
                break;
        }
        e.Handled = handled;
    }

    private static EditorModifiers Modifiers(KeyModifiers m) =>
        (m.HasFlag(KeyModifiers.Shift) ? EditorModifiers.Shift : 0) | (m.HasFlag(KeyModifiers.Control) || m.HasFlag(KeyModifiers.Meta) ? EditorModifiers.Control : 0);

    public override void Render(DrawingContext context)
    {
        var palette = _palette ??= Palette.Resolve(this);
        context.FillRectangle(palette.Background, new Rect(Bounds.Size));
        if (Editor is not { Shown: var (layout, analysis) } editor) return;
        var board = layout.Board;
        var mirrored = editor.SolderSide;

        // The board, its holes and pads, and the edge labels.
        var outline = new Rect(ToScreen(board.Outline.Min), ToScreen(board.Outline.Max)).Normalize();
        var bread = layout.Kind == LayoutKind.Breadboard;
        var pcb = layout.Kind == LayoutKind.Pcb;
        context.DrawRectangle(bread ? BreadBrush : pcb ? MaskBrush : BoardBrush, new Pen(bread ? BreadEdge : pcb ? MaskEdge : BoardEdge, Math.Max(1, Zoom * 0.06)), outline, Zoom * 0.25, Zoom * 0.25);
        if (bread) DrawBreadboard(context, layout, outline);
        else if (pcb) DrawPcb(context, layout, analysis.Copper!);
        else if (layout.Kind == LayoutKind.Stripboard) DrawStrips(context, layout, analysis);
        else DrawHoles(context, board, analysis);
        DrawEdgeLabels(context, layout, palette);
        foreach (var screw in layout.Wires.OfType<MountingHole>()) DrawScrewHole(context, screw, palette, pcb);

        // Back to front: the far side faintly, then the near side.
        if (mirrored)
        {
            DrawPartOutlines(context, analysis, palette);
            DrawTraces(context, layout, opacity: 1);
            foreach (var pad in pcb ? [] : analysis.Placed.SelectMany(p => p.Pads)) context.DrawEllipse(SolderBrush, null, ToScreen(pad.Hole), Zoom * 0.24, Zoom * 0.24);
            if (!pcb) DrawJumpers(context, layout, analysis, endsOnly: true);
        }
        else
        {
            DrawTraces(context, layout, opacity: 0.35);
            foreach (var part in analysis.Placed) FootprintPainter.Draw(context, part.Footprint, part.Placement, ToScreen, Zoom, part.Component.Designator, part.Component.Value);
            DrawJumpers(context, layout, analysis, endsOnly: false);
        }

        // What is marked stands out on the board, which is light or dark whatever the theme.
        palette = palette with { Selection = bread ? MarkOnLight : MarkOnDark, SelectionFill = bread ? MarkFillOnLight : MarkFillOnDark };
        DrawHoverNet(context, analysis, palette);
        DrawSelection(context, editor, layout, analysis, palette);
        DrawRatsnest(context, analysis, palette);
        DrawProblems(context, analysis, palette);
        if (!editor.IsWorking) DrawToolOverlay(context, editor, palette);
    }

    private void DrawHoles(DrawingContext dc, BoardSpec board, BoardAnalysis analysis)
    {
        var padRadius = Zoom * 0.3;
        var holeRadius = Zoom * 0.11;
        for (var y = 0; y < board.Rows; ++y)
        {
            for (var x = 0; x < board.Columns; ++x)
            {
                var at = ToScreen(new Vec2(x, y));
                dc.DrawEllipse(CopperBrush, null, at, padRadius, padRadius);
                if (!analysis.IsUsed(new(x, y))) dc.DrawEllipse(HoleBrush, null, at, holeRadius, holeRadius);
            }
        }
    }

    // The far layer shows through, the near one over it, then the pads and vias that go through both.
    private void DrawPcb(DrawingContext dc, Layout layout, PcbCopper copper)
    {
        var rules = layout.PcbRules;
        var near = Mirrored ? CopperLayer.Bottom : CopperLayer.Top;
        // A board with one copper layer has nothing on its near side from above.
        foreach (var layer in (CopperLayer[])[near == CopperLayer.Top ? CopperLayer.Bottom : CopperLayer.Top, near])
        {
            if (!rules.CopperLayers.Contains(layer)) continue;
            var brush = layer == near ? NearCopper : FarCopper;
            using var _ = layer == near ? default : dc.PushOpacity(0.75);
            if (rules.Pour(layer) is { } net) DrawPour(dc, layout, copper, layer, net, brush);
            foreach (var item in copper.Items.Where(i => i.Layer == layer)) DrawCopper(dc, item, brush, 0);
        }
        foreach (var item in copper.Items.Where(i => i.Layer is null))
        {
            DrawCopper(dc, item, item.Pad is null && item.Radius < 0.6 ? NearCopper : PadBrush, 0);
            var hole = item.Drill / 2 * PerMm;
            dc.DrawEllipse(HoleBrush, null, OnScreen(item.A), hole, hole);
        }
    }

    // The fill, less the clearance round all other copper; its own pads keep a gap with four spokes.
    private void DrawPour(DrawingContext dc, Layout layout, PcbCopper copper, CopperLayer layer, string net, IBrush brush)
    {
        var edge = (layout.Board.Pitch / 2 - PcbRules.EdgeClearance) / (double)layout.Board.Pitch;
        dc.FillRectangle(brush, new Rect(ToScreen(new Vec2(-edge, -edge)), ToScreen(new Vec2(layout.Board.Columns - 1 + edge, layout.Board.Rows - 1 + edge))).Normalize());
        foreach (var screw in copper.Screws) DrawCopper(dc, screw, MaskBrush, 0);
        var (gap, thermal) = (Units.ToMm(layout.PcbRules.Clearance), Units.ToMm(PcbRules.ThermalGap));
        for (var i = 0; i < copper.Items.Count; ++i)
        {
            var item = copper.Items[i];
            if (!item.IsOn(layer)) continue;
            var mine = copper.NetsOf(copper.Group(i)).Contains(net);
            if (!mine) DrawCopper(dc, item, MaskBrush, gap);
            else if (item.Drill > 0) DrawCopper(dc, item, MaskBrush, thermal);
        }
        for (var i = 0; i < copper.Items.Count; ++i)
        {
            var item = copper.Items[i];
            if (item.Drill <= 0 || !item.IsOn(layer) || !copper.NetsOf(copper.Group(i)).Contains(net)) continue;
            var (reach, pen) = (item.Radius + thermal - 0.05, new Pen(brush, Units.ToMm(PcbRules.SpokeWidth) * PerMm, lineCap: PenLineCap.Round));
            dc.DrawLine(pen, OnScreen(item.A - new Vec2(reach, 0)), OnScreen(item.A + new Vec2(reach, 0)));
            dc.DrawLine(pen, OnScreen(item.A - new Vec2(0, reach)), OnScreen(item.A + new Vec2(0, reach)));
        }
    }

    private double PerMm => Zoom / Units.ToMm(Units.StandardPitch);

    private Point OnScreen(Vec2 mm) => ToScreen(mm / Units.ToMm(Units.StandardPitch));

    private void DrawCopper(DrawingContext dc, CopperItem item, IBrush brush, double wider)
    {
        var radius = (item.Radius + wider) * PerMm;
        var at = OnScreen(item.A);
        if (item.IsSquare) dc.DrawRectangle(brush, null, new Rect(at.X - radius, at.Y - radius, 2 * radius, 2 * radius), wider * PerMm, wider * PerMm);
        else if (item.A == item.B) dc.DrawEllipse(brush, null, at, radius, radius);
        else dc.DrawLine(new Pen(brush, 2 * radius, lineCap: PenLineCap.Round), at, OnScreen(item.B));
    }

    // White plastic: the groove, the rails' lines and the holes.
    private void DrawBreadboard(DrawingContext dc, Layout layout, Rect outline)
    {
        var (top, bottom) = (ToScreen(new Vec2(0, Breadboard.UpperRow + Breadboard.HalfRows - 0.25)).Y, ToScreen(new Vec2(0, Breadboard.LowerRow - 0.75)).Y);
        dc.FillRectangle(GrooveBrush, new Rect(outline.X + 1, top, outline.Width - 2, bottom - top));
        foreach (var row in Breadboard.RailRows)
        {
            // Outside the + holes and the − holes of each pair.
            var y = row + (Breadboard.IsPlus(row) ? -0.4 : 0.4);
            dc.DrawLine(new Pen(Breadboard.IsPlus(row) ? PlusBrush : MinusBrush, Math.Max(1, Zoom * 0.07)), ToScreen(new Vec2(0, y)), ToScreen(new Vec2(layout.Board.Columns - 1, y)));
        }
        var half = Zoom * 0.17;
        for (var y = 0; y < layout.Board.Rows; ++y)
        {
            for (var x = 0; x < layout.Board.Columns; ++x)
            {
                if (layout.HasHole(new(x, y))) dc.FillRectangle(BreadHoleBrush, new Rect(ToScreen(new Vec2(x, y)) - new Point(half, half), new Size(2 * half, 2 * half)));
            }
        }
    }

    // Copper on the solder side, shining through the board from above; cut holes are drilled out, crossed out from above.
    private void DrawStrips(DrawingContext dc, Layout layout, BoardAnalysis analysis)
    {
        using (Mirrored ? default : dc.PushOpacity(0.45))
        {
            foreach (var strip in BoardConductors.Of(layout).Pieces)
            {
                var bar = new Rect(ToScreen(new Vec2(strip[0].X - 0.46, strip[0].Y - 0.36)), ToScreen(new Vec2(strip[^1].X + 0.46, strip[0].Y + 0.36))).Normalize();
                dc.DrawRectangle(CopperBrush, null, bar, Zoom * 0.06, Zoom * 0.06);
            }
        }
        var holeRadius = Zoom * 0.14;
        for (var y = 0; y < layout.Board.Rows; ++y)
        {
            for (var x = 0; x < layout.Board.Columns; ++x)
            {
                if (!analysis.IsUsed(new(x, y))) dc.DrawEllipse(HoleBrush, null, ToScreen(new Vec2(x, y)), holeRadius, holeRadius);
            }
        }
        foreach (var cut in layout.Wires.OfType<TrackCut>()) DrawCut(dc, cut.Hole);
    }

    // The bench shows through the hole; a dashed ring is what the screw's head covers.
    private void DrawScrewHole(DrawingContext dc, MountingHole screw, Palette palette, bool pcb)
    {
        var at = ToScreen(screw.At);
        var (hole, head) = (screw.Drill / 2 * PerMm, screw.Head / 2 * PerMm);
        dc.DrawEllipse(palette.Background, new Pen(pcb ? MaskEdge : BoardEdge, Math.Max(1, Zoom * 0.08)), at, hole, hole);
        dc.DrawEllipse(null, new Pen(pcb ? SilkBrush : OutlineBrush, 1, new DashStyle([3, 3], 0)), at, head, head);
        if (Zoom >= 14) Text(dc, screw.Name, at, Math.Clamp(Zoom * 0.4, 8, 14), palette.Muted);
    }

    private void DrawCut(DrawingContext dc, GridPoint hole)
    {
        var at = ToScreen(hole);
        if (Mirrored)
        {
            dc.DrawEllipse(BoardBrush, new Pen(BoardEdge, Math.Max(1, Zoom * 0.05)), at, Zoom * 0.48, Zoom * 0.48);
            dc.DrawEllipse(HoleBrush, null, at, Zoom * 0.14, Zoom * 0.14);
            return;
        }
        var (pen, d) = (new Pen(InkBrush, Math.Max(1.5, Zoom * 0.09), lineCap: PenLineCap.Round), Zoom * 0.27);
        dc.DrawLine(pen, at + new Point(-d, -d), at + new Point(d, d));
        dc.DrawLine(pen, at + new Point(-d, d), at + new Point(d, -d));
    }

    private void DrawEdgeLabels(DrawingContext dc, Layout layout, Palette palette)
    {
        var board = layout.Board;
        if (Zoom < 10) return;
        var size = Math.Clamp(Zoom * 0.38, 8, 13);
        for (var x = 0; x < board.Columns; ++x)
        {
            if (Zoom < 16 && x % 5 != 4 && x != 0) continue;
            Text(dc, (x + 1).ToString(CultureInfo.InvariantCulture), ToScreen(new Vec2(x, -1.05)), size, palette.Muted);
        }
        for (var y = 0; y < board.Rows; ++y)
        {
            var side = Mirrored ? board.Columns : -1.05;
            Text(dc, layout.RowLabel(y), ToScreen(new Vec2(side, y)), size, palette.Muted);
        }
    }

    private void DrawTraces(DrawingContext dc, Layout layout, double opacity)
    {
        using var _ = opacity < 1 ? dc.PushOpacity(opacity) : default;
        var pen = new Pen(WireBrush, Zoom * 0.16, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round);
        foreach (var trace in layout.Wires.OfType<Trace>())
        {
            if (trace.Path.Length == 1)
            {
                dc.DrawEllipse(SolderBrush, null, ToScreen(trace.Path[0]), Zoom * 0.28, Zoom * 0.28);
                continue;
            }
            for (var i = 1; i < trace.Path.Length; ++i) dc.DrawLine(pen, ToScreen(trace.Path[i - 1]), ToScreen(trace.Path[i]));
            foreach (var hole in trace.Holes) dc.DrawEllipse(SolderBrush, null, ToScreen(hole), Zoom * 0.2, Zoom * 0.2);
        }
    }

    private void DrawJumpers(DrawingContext dc, Layout layout, BoardAnalysis analysis, bool endsOnly)
    {
        var colours = WireColours.Of(layout, analysis);
        foreach (var jumper in layout.Wires.OfType<Jumper>())
        {
            var (a, b) = (ToScreen(jumper.A), ToScreen(jumper.B));
            if (endsOnly)
            {
                dc.DrawEllipse(SolderBrush, null, a, Zoom * 0.24, Zoom * 0.24);
                dc.DrawEllipse(SolderBrush, null, b, Zoom * 0.24, Zoom * 0.24);
                continue;
            }
            var colour = FootprintPainter.Brush(colours[jumper.Id]);
            dc.DrawLine(new Pen(FootprintPainter.Brush("#55000000"), Zoom * 0.3, lineCap: PenLineCap.Round), a + new Point(Zoom * 0.05, Zoom * 0.07), b + new Point(Zoom * 0.05, Zoom * 0.07));
            dc.DrawLine(new Pen(colour, Zoom * 0.24, lineCap: PenLineCap.Round), a, b);
            dc.DrawEllipse(WireBrush, null, a, Zoom * 0.1, Zoom * 0.1);
            dc.DrawEllipse(WireBrush, null, b, Zoom * 0.1, Zoom * 0.1);
        }
    }

    private void DrawPartOutlines(DrawingContext dc, BoardAnalysis analysis, Palette palette)
    {
        // On the board's own colour, the same in every theme: light, like a print on the board.
        _ = palette;
        var pcb = Editor?.IsPcb == true;
        var pen = new Pen(pcb ? SilkBrush : OutlineBrush, 1, new DashStyle([3, 3], 0));
        foreach (var part in analysis.Placed)
        {
            if (part.Footprint.IsWires)
            {
                // Whose wire each is, beside its hole.
                foreach (var pad in part.Pads)
                {
                    Text(dc, $"{part.Component.Designator} {FootprintGenerators.WireName(pad.Pad)}", ToScreen(pad.Hole + new Vec2(0, -0.6)), Math.Clamp(Zoom * 0.36, 8, 13), pcb ? Brushes.White : InkBrush);
                }
                continue;
            }
            var body = new Rect(ToScreen(part.Body.Min), ToScreen(part.Body.Max)).Normalize();
            dc.DrawRectangle(null, pen, body, Zoom * 0.1, Zoom * 0.1);
            // Between two rows of holes, where nothing covers it.
            var middle = part.Body.Center;
            Text(dc, part.Component.Designator, ToScreen(new Vec2(middle.X, Math.Floor(middle.Y) + 0.5)), Math.Clamp(Zoom * 0.4, 8, 14), pcb ? Brushes.White : InkBrush);
        }
    }

    // While hovering a used hole, everything connected to it lights up.
    private void DrawHoverNet(DrawingContext dc, BoardAnalysis analysis, Palette palette)
    {
        if (_hover is not { } hover || Editor is not { Tool: LayoutTool.Select } editor || editor.RubberBand is not null) return;
        // On a PCB its tracks light up too, also when the pointer is on one.
        int? group = null;
        if (analysis.Copper is { } copper && copper.At(hover * Units.ToMm(Units.StandardPitch)) is { } hit)
        {
            group = copper.Group(hit);
            var glow = palette.SelectionFill;
            for (var i = 0; i < copper.Items.Count; ++i)
            {
                if (copper.Group(i) == group) DrawCopper(dc, copper.Items[i], glow, 0.15);
            }
        }
        var hole = hover.Round();
        // Over a part: which one it is (the board shows values and colour bands, not designators).
        var part = editor.HitTest(hover) as PlacedPart;
        var name = part is null ? null : part.Component.Value.Length > 0 ? $"{part.Component.Designator}  {part.Component.Value}" : part.Component.Designator;
        if (((Vec2)hole - hover).Length <= 0.45 && analysis.IsUsed(hole))
        {
            var ring = new Pen(palette.Selection, Math.Max(1.5, Zoom * 0.07));
            foreach (var h in analysis.ConnectedHoles(hole)) dc.DrawEllipse(null, ring, ToScreen(h), Zoom * 0.36, Zoom * 0.36);
            var nets = analysis.NetsAt(hole);
            if (nets.Count > 0) name = (name is null ? "" : name + " · ") + string.Join(" + ", nets);
        }
        else if (group is { } g && analysis.Copper!.NetsOf(g) is { Count: > 0 } reached)
        {
            name = string.Join(" + ", reached.Order(StringComparer.Ordinal));
        }
        if (name is not null) Label(dc, name, ToScreen(hover) + new Point(14, -30), palette);
    }

    private void DrawSelection(DrawingContext dc, LayoutEditor editor, Layout layout, BoardAnalysis analysis, Palette palette)
    {
        var pen = new Pen(palette.Selection, Math.Max(1.5, Zoom * 0.06));
        foreach (var part in analysis.Placed)
        {
            var locked = layout.Find(part.Component.Id)?.Locked == true;
            var bodies = part.Bodies.Select(b => new Rect(ToScreen(b.Min), ToScreen(b.Max)).Normalize()).ToList();
            if (editor.SelectedParts.Contains(part.Component.Id))
            {
                foreach (var body in bodies) dc.DrawRectangle(null, pen, body.Inflate(Zoom * 0.12), Zoom * 0.15, Zoom * 0.15);
                // Which wires belong together.
                for (var i = 1; i < bodies.Count; ++i) dc.DrawLine(new Pen(palette.Selection, 1, new DashStyle([3, 3], 0)), bodies[i - 1].Center, bodies[i].Center);
            }
            if (locked) Padlock(dc, bodies[0].TopRight, Math.Clamp(Zoom * 0.3, 7, 11), palette);
        }
        foreach (var wire in layout.Wires.Where(w => editor.SelectedWires.Contains(w.Id)))
        {
            if (wire is TrackCut cut)
            {
                dc.DrawEllipse(palette.SelectionFill, pen, ToScreen(cut.Hole), Zoom * 0.45, Zoom * 0.45);
                continue;
            }
            if (wire is MountingHole screw)
            {
                dc.DrawEllipse(palette.SelectionFill, pen, ToScreen(screw.At), screw.Drill / 2 * PerMm, screw.Drill / 2 * PerMm);
                continue;
            }
            if (wire is Via via)
            {
                dc.DrawEllipse(palette.SelectionFill, pen, ToScreen(LayoutEditor.InPitches(via.At)), Zoom * 0.28, Zoom * 0.28);
                continue;
            }
            var holes = wire is PcbTrack k ? k.Path.Select(p => ToScreen(LayoutEditor.InPitches(p))).ToList() : wire is Trace t ? t.Path.Select(p => ToScreen(p)).ToList() : [ToScreen(wire.Ends.A), ToScreen(wire.Ends.B)];
            var glow = new Pen(palette.SelectionFill, Zoom * 0.45, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round);
            for (var i = 1; i < holes.Count; ++i) dc.DrawLine(glow, holes[i - 1], holes[i]);
            for (var i = 1; i < holes.Count; ++i) dc.DrawLine(pen, holes[i - 1], holes[i]);
        }
    }

    private void DrawRatsnest(DrawingContext dc, BoardAnalysis analysis, Palette palette)
    {
        var pen = new Pen(palette.Warning, Math.Max(1, Zoom * 0.05), new DashStyle([4, 3], 0));
        foreach (var line in analysis.Ratsnest) dc.DrawLine(pen, ToScreen(line.A), ToScreen(line.B));
    }

    private void DrawProblems(DrawingContext dc, BoardAnalysis analysis, Palette palette)
    {
        foreach (var problem in analysis.Problems.Where(p => p.Severity != Severity.Info && p.Code != "DRC011").Reverse())
        {
            var pen = new Pen(problem.Severity == Severity.Error ? palette.Error : palette.Warning, Math.Max(1.5, Zoom * 0.08));
            foreach (var hole in problem.Holes) dc.DrawEllipse(null, pen, ToScreen(hole), Zoom * 0.48, Zoom * 0.48);
        }
    }

    private void DrawToolOverlay(DrawingContext dc, LayoutEditor editor, Palette palette)
    {
        var cursor = editor.Cursor;
        var accent = new Pen(palette.Selection, Math.Max(1.5, Zoom * 0.07));
        switch (editor.Tool)
        {
            case LayoutTool.Place when editor.Placing is { } id && editor.Project.Schematic.Find(id) is { } c && editor.Layout is { } layout:
                if (BoardAnalysis.FootprintOf(editor.Project, layout, c) is { } footprint)
                {
                    // An off-board part's wires go down one after the other.
                    var holes = footprint.IsWires ? [.. editor.PlacingHoles, cursor] : (GridPoint[])[cursor];
                    var at = footprint.IsWires ? BoardPlacement.OfWires(holes) : new BoardPlacement(cursor, editor.PlacingRotation);
                    var shown = footprint.IsWires ? (footprint with { Pads = [.. footprint.Pads.Take(holes.Length)] }).At(at) : footprint;
                    FootprintPainter.Draw(dc, shown, at, ToScreen, Zoom, c.Designator, c.Value, opacity: 0.6);
                }
                break;
            case LayoutTool.Trace when editor.IsPcb:
                var corners = editor.TrackPath.IsEmpty ? [] : editor.TrackPath.Concat(LayoutEditor.RouteTrack(editor.TrackPath[^1], editor.FineCursor).Skip(1)).ToList();
                var width = Units.ToMm(editor.Layout!.PcbRules.TrackWidth) * PerMm;
                var near = editor.Layer == (Mirrored ? CopperLayer.Bottom : CopperLayer.Top);
                using (dc.PushOpacity(0.85))
                {
                    var track = new Pen(near ? NearCopper : FarCopper, width, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round);
                    for (var i = 1; i < corners.Count; ++i) dc.DrawLine(track, ToScreen(LayoutEditor.InPitches(corners[i - 1])), ToScreen(LayoutEditor.InPitches(corners[i])));
                }
                dc.DrawEllipse(null, accent, ToScreen(LayoutEditor.InPitches(editor.FineCursor)), Math.Max(4, width), Math.Max(4, width));
                break;
            case LayoutTool.Trace:
                var preview = new Pen(WireBrush, Zoom * 0.16, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round);
                var path = editor.TracePath.IsEmpty ? [] : editor.TracePath.Concat(LayoutEditor.Route(editor.TracePath[^1], cursor).Skip(1)).ToList();
                using (dc.PushOpacity(0.8))
                {
                    for (var i = 1; i < path.Count; ++i) dc.DrawLine(preview, ToScreen(path[i - 1]), ToScreen(path[i]));
                }
                break;
            case LayoutTool.Cut:
                using (dc.PushOpacity(0.6)) DrawCut(dc, cursor);
                break;
            case LayoutTool.Screw:
                using (dc.PushOpacity(0.6)) DrawScrewHole(dc, new(default, cursor, editor.Screw), palette, editor.IsPcb);
                break;
            case LayoutTool.Jumper when editor.JumperStart is { } start:
                dc.DrawLine(new Pen(FootprintPainter.Brush(WireColours.At(0)), Zoom * 0.24, lineCap: PenLineCap.Round), ToScreen(start), ToScreen(cursor));
                break;
        }
        if ((editor.Tool is LayoutTool.Trace && !editor.IsPcb) || editor.Tool is LayoutTool.Jumper or LayoutTool.Place or LayoutTool.Cut) dc.DrawEllipse(null, accent, ToScreen(cursor), Zoom * 0.4, Zoom * 0.4);
        if (editor.RubberBand is { } band)
        {
            var r = new Rect(ToScreen(band.A), ToScreen(band.B)).Normalize();
            dc.DrawRectangle(palette.SelectionFill, new Pen(palette.Selection, 1), r);
        }
    }

    // A locked part's mark: a small padlock on a disc, readable on any part colour.
    private static void Padlock(DrawingContext dc, Point centre, double size, Palette palette)
    {
        dc.DrawEllipse(palette.Background, new Pen(palette.Muted, 1), centre, size * 0.95, size * 0.95);
        var body = new Rect(centre.X - size * 0.42, centre.Y - size * 0.1, size * 0.84, size * 0.6);
        dc.DrawRectangle(palette.Text, null, body, size * 0.1, size * 0.1);
        var shackle = new StreamGeometry();
        using (var g = shackle.Open())
        {
            g.BeginFigure(new Point(centre.X - size * 0.26, body.Top), false);
            g.LineTo(new Point(centre.X - size * 0.26, centre.Y - size * 0.3));
            g.ArcTo(new Point(centre.X + size * 0.26, centre.Y - size * 0.3), new Size(size * 0.26, size * 0.26), 0, false, SweepDirection.Clockwise);
            g.LineTo(new Point(centre.X + size * 0.26, body.Top));
            g.EndFigure(false);
        }
        dc.DrawGeometry(null, new Pen(palette.Text, Math.Max(1, size * 0.16)), shackle);
    }

    private static void Text(DrawingContext dc, string text, Point centre, double size, IBrush brush)
    {
        var formatted = new FormattedText(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, Typeface.Default, size, brush);
        dc.DrawText(formatted, new Point(centre.X - formatted.Width / 2, centre.Y - formatted.Height / 2));
    }

    private void Label(DrawingContext dc, string text, Point at, Palette palette)
    {
        var formatted = new FormattedText(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, Typeface.Default, 12, palette.Text);
        // Kept inside the view.
        var (width, height) = (formatted.Width + 12, formatted.Height + 6);
        var x = Math.Clamp(at.X, 4, Math.Max(4, Bounds.Width - width - 4));
        var y = Math.Clamp(at.Y, 4, Math.Max(4, Bounds.Height - height - 4));
        dc.DrawRectangle(palette.Background, new Pen(palette.Selection, 1), new Rect(x, y, width, height), 4, 4);
        dc.DrawText(formatted, new Point(x + 6, y + 3));
    }
}
