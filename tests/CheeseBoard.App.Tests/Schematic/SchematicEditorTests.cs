using CheeseBoard.App.Schematic;
using CheeseBoard.Core.Connectivity;
using CheeseBoard.Core.Documents;
using CheeseBoard.Core.Geometry;
using CheeseBoard.Core.Library;

namespace CheeseBoard.App.Tests.Schematic;

/// <summary>The editor's tools driven like the canvas drives them, in world coordinates.</summary>
public sealed class SchematicEditorTests
{
    private const long G = Units.SchematicGrid;
    private static readonly long Tolerance = G / 3;
    private readonly SchematicEditor _editor = new(Project.Empty);

    private static Point At(long x, long y) => new(x * G, y * G);

    private void Click(Point p, EditorModifiers modifiers = EditorModifiers.None, int clicks = 1)
    {
        _editor.PointerPressed(p, Tolerance, modifiers, clicks);
        _editor.PointerReleased(p);
    }

    private ComponentId Place(Part part, Point at)
    {
        _editor.BeginPlace(part);
        Click(at);
        _editor.Cancel();
        return _editor.Project.Schematic.Components[^1].Id;
    }

    [Fact]
    public void Placing_numbers_the_parts_and_is_one_undo_step_each()
    {
        _editor.BeginPlace(BuiltInParts.Resistor());
        Click(At(0, 0));
        Click(At(10, 0));
        Assert.Equal(["R1", "R2"], _editor.Project.Schematic.Components.Select(c => c.Designator));
        _editor.Undo();
        Assert.Equal(["R1"], _editor.Project.Schematic.Components.Select(c => c.Designator));
    }

    [Fact]
    public void Placing_snaps_to_the_grid_and_rotates_with_r()
    {
        _editor.BeginPlace(BuiltInParts.Resistor());
        _editor.KeyPressed("R", EditorModifiers.None);
        Click(At(4, 4) + new Point(G / 3, -G / 4));
        var c = _editor.Project.Schematic.Components.Single();
        Assert.Equal(new Transform(At(4, 4), Rotation.R90), c.Placement);
    }

    [Fact]
    public void Pressing_a_pin_starts_a_wire_that_ends_on_the_next_pin()
    {
        // Two vertical resistors side by side: R1 pin 2 at (0, 4), R2 pin 2 at (10, 4).
        var r1 = Place(BuiltInParts.Resistor(), At(0, 0));
        var r2 = Place(BuiltInParts.Resistor(), At(10, 0));
        Click(At(0, 4));
        Assert.Equal(SchematicTool.Wire, _editor.Tool);
        Click(At(10, 4) + new Point(G / 5, 0));
        Assert.Null(_editor.WireStart);
        var net = Assert.Single(SchematicNetlist.Compute(_editor.Project).Nets);
        Assert.Equal([new PinRef(r1, "2"), new PinRef(r2, "2")], net.Pins);
    }

    [Fact]
    public void A_wire_in_empty_space_continues_until_double_click()
    {
        _editor.SelectTool(SchematicTool.Wire);
        Click(At(0, 0));
        Click(At(4, 3));
        Assert.Equal(At(4, 3), _editor.WireStart);
        Assert.Equal(2, _editor.Project.Schematic.Wires.Length);
        Click(At(4, 3), clicks: 2);
        Assert.Null(_editor.WireStart);
    }

    [Fact]
    public void A_wire_goes_round_a_part_in_its_way()
    {
        // R1 lies between the start and the end: an L along its leads would short it.
        var r1 = Place(BuiltInParts.Resistor(), At(0, 10));
        _editor.SelectTool(SchematicTool.Wire);
        Click(At(0, 0));
        Click(At(0, 20));
        _editor.Cancel();
        Assert.DoesNotContain(SchematicNetlist.Compute(_editor.Project).Nets, n => n.Pins.Any(p => p.Component == r1));
        Assert.All(_editor.Project.Schematic.Wires, w => Assert.True(w.A.X == w.B.X || w.A.Y == w.B.Y));
        _editor.Undo();
        Assert.Empty(_editor.Project.Schematic.Wires);
    }

    [Fact]
    public void Space_takes_the_corner_as_asked_for()
    {
        Place(BuiltInParts.Resistor(), At(0, 10));
        _editor.SelectTool(SchematicTool.Wire);
        Click(At(0, 0));
        _editor.KeyPressed("Space", EditorModifiers.None);
        Assert.Equal([At(0, 0), At(0, 16), At(8, 16)], _editor.WirePath(At(0, 0), At(8, 16)));
    }

    [Theory]
    [InlineData(SchematicTool.Power, -2)]
    [InlineData(SchematicTool.Ground, 1)]
    public void A_wire_to_a_supplys_symbol_ends_on_its_connection_point(SchematicTool tool, int dy)
    {
        _editor.SelectTool(tool);
        Click(At(10, 10));
        _editor.SelectTool(SchematicTool.Wire);
        Click(At(0, 10));
        _editor.PointerMoved(At(10, 10 + dy));
        Assert.Equal(At(10, 10), _editor.Cursor);
        Click(At(10, 10 + dy));
        Assert.Null(_editor.WireStart);
        Assert.Equal(At(10, 10), Assert.Single(_editor.Project.Schematic.Wires).B);
    }

    [Fact]
    public void Dragging_moves_the_selection_in_one_undo_step()
    {
        var r = Place(BuiltInParts.Resistor(), At(0, 0));
        _editor.PointerPressed(At(0, 0), Tolerance, EditorModifiers.None);
        _editor.PointerMoved(At(1, 0));
        _editor.PointerMoved(At(3, 1));
        _editor.PointerReleased(At(3, 1));
        Assert.Equal(At(3, 1), _editor.Project.Schematic.Find(r)!.Placement.Offset);
        _editor.Undo();
        Assert.Equal(At(0, 0), _editor.Project.Schematic.Find(r)!.Placement.Offset);
    }

    [Fact]
    public void A_rubber_band_selects_and_delete_removes()
    {
        Place(BuiltInParts.Resistor(), At(0, 0));
        Place(BuiltInParts.Capacitor(), At(20, 0));
        _editor.PointerPressed(At(-5, -5), Tolerance, EditorModifiers.None);
        _editor.PointerMoved(At(5, 5));
        _editor.PointerReleased(At(5, 5));
        Assert.Single(_editor.Selection.Components);
        Assert.True(_editor.KeyPressed("Delete", EditorModifiers.None));
        Assert.Equal(["C1"], _editor.Project.Schematic.Components.Select(c => c.Designator));
    }

    [Fact]
    public void Escape_backs_out_one_level_at_a_time()
    {
        _editor.SelectTool(SchematicTool.Wire);
        Click(At(0, 0));
        _editor.KeyPressed("Escape", EditorModifiers.None);
        Assert.Equal(SchematicTool.Wire, _editor.Tool);
        Assert.Null(_editor.WireStart);
        _editor.KeyPressed("Escape", EditorModifiers.None);
        Assert.Equal(SchematicTool.Select, _editor.Tool);
    }

    [Fact]
    public void Undo_drops_vanished_items_from_the_selection()
    {
        var r = Place(BuiltInParts.Resistor(), At(0, 0));
        Click(At(0, 0));
        Assert.True(_editor.Selection.Contains(r));
        _editor.Undo();
        Assert.True(_editor.Selection.IsEmpty);
    }

    [Fact]
    public void Copy_and_paste_adds_a_renumbered_copy_at_the_point_and_selects_it()
    {
        var editor = new SchematicEditor(SampleCircuits.ClassAStage());
        editor.KeyPressed("A", EditorModifiers.Control);
        var count = editor.Project.Schematic.Components.Length;
        var text = editor.CopySelection();
        Assert.NotNull(text);
        var far = new CheeseBoard.Core.Geometry.Point(CheeseBoard.Core.Geometry.Units.FromMm(500), 0);
        Assert.True(editor.Paste(text, far));
        Assert.Equal(count * 2, editor.Project.Schematic.Components.Length);
        Assert.Equal(count, editor.Selection.Components.Count);
        var designators = editor.Project.Schematic.Components.Select(c => c.Designator).ToList();
        Assert.Equal(designators.Count, designators.Distinct().Count());
        Assert.False(editor.Paste("just text", far));

        editor.Undo();
        Assert.Equal(count, editor.Project.Schematic.Components.Length);
        editor.KeyPressed("A", EditorModifiers.Control);
        Assert.NotNull(editor.CutSelection());
        Assert.Empty(editor.Project.Schematic.Components);
    }

    [Fact]
    public void R_turns_a_label_being_placed_and_a_selected_one()
    {
        Assert.Contains("Drag to move", _editor.Hint, StringComparison.Ordinal);
        _editor.SelectTool(SchematicTool.Label);
        _editor.KeyPressed("R", EditorModifiers.None);
        Click(At(4, 4));
        var label = _editor.Project.Schematic.Labels.Single();
        Assert.Equal(Rotation.R90, label.Rotation);
        _editor.Cancel();
        _editor.SelectTool(SchematicTool.Select);
        Click(At(4, 4));
        Assert.True(_editor.Selection.Contains(label.Id));
        _editor.RotateOrMirror(mirror: false);
        Assert.Equal(Rotation.R180, _editor.Project.Schematic.Labels.Single().Rotation);
    }

    [Fact]
    public void Shift_dragging_an_area_adds_to_the_selection()
    {
        var r1 = Place(BuiltInParts.Resistor(), At(0, 0));
        var r2 = Place(BuiltInParts.Resistor(), At(30, 0));
        _editor.SelectTool(SchematicTool.Select);
        Click(At(0, 0));
        Assert.True(_editor.Selection.Contains(r1));
        _editor.PointerPressed(At(20, -10), Tolerance, EditorModifiers.Shift);
        _editor.PointerMoved(At(40, 10));
        _editor.PointerReleased(At(40, 10), EditorModifiers.Shift);
        Assert.True(_editor.Selection.Contains(r1));
        Assert.True(_editor.Selection.Contains(r2));
    }
}
