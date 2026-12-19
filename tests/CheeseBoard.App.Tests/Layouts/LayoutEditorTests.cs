using CheeseBoard.App.Layouts;
using CheeseBoard.App.Schematic;
using CheeseBoard.Core.Documents;
using CheeseBoard.Core.Geometry;
using CheeseBoard.Core.Layouts;

namespace CheeseBoard.App.Tests.Layouts;

/// <summary>The layout editor's tools driven like the canvas drives them, in board pitches.</summary>
public sealed class LayoutEditorTests
{
    private readonly SchematicEditor _schematic = new(Example.All.Single(e => e.File == "starter.cheeseboard").Load() with { Layouts = [] });
    private readonly LayoutsViewModel _layouts;

    public LayoutEditorTests()
    {
        _layouts = new LayoutsViewModel(_schematic);
        _layouts.AddLayout();
    }

    private LayoutEditor Editor => _layouts.Editor!;

    private Layout Layout => Editor.Layout!;

    private void Click(double x, double y, int clicks = 1)
    {
        Editor.PointerPressed(new Vec2(x, y), EditorModifiers.None, clicks);
        Editor.PointerReleased(new Vec2(x, y));
    }

    private ComponentId PlaceFirst(int x, int y)
    {
        var item = _layouts.Tray[0];
        _layouts.PlaceCommand.Execute(item);
        Click(x, y);
        return item.Component;
    }

    [Fact]
    public async Task Auto_layout_shows_its_best_board_while_it_searches_and_keeps_it_when_stopped()
    {
        var before = _schematic.Project;
        var running = _layouts.AutoLayoutAsync();
        Assert.True(_layouts.IsBusy);
        while (Editor.Shown?.Layout.Wires.IsEmpty != false) await Task.Delay(20, TestContext.Current.CancellationToken);

        // Only on the canvas: the project is as it was, and the tools wait.
        Assert.True(_layouts.ShowsWork);
        Assert.Contains("Best so far", _layouts.WorkDetail, StringComparison.Ordinal);
        Assert.Same(before, _schematic.Project);
        Assert.False(_layouts.CanEditBoard);
        Editor.SelectTool(LayoutTool.Jumper);
        Click(1, 1);
        Assert.Null(Editor.JumperStart);

        Editor.StopWork();
        await running;
        Assert.False(_layouts.ShowsWork || _layouts.IsBusy || Editor.IsWorking);
        Assert.NotEmpty(Layout.Wires);
        Assert.Same(Layout, Editor.Shown!.Value.Layout);
        _schematic.Undo();
        Assert.Same(before, _schematic.Project);
    }

    [Fact]
    public async Task Auto_layout_stops_when_the_project_changes()
    {
        // It would search for an hour. The wait is long too: next to the script tests this one may get no thread for seconds.
        var layouts = new LayoutsViewModel(_schematic) { AutoLayoutTime = TimeSpan.FromHours(1) };
        layouts.Selected = layouts.Views[^1];
        var running = layouts.AutoLayoutAsync();
        layouts.BoardColumns = 41;
        await running.WaitAsync(TimeSpan.FromMinutes(2), TestContext.Current.CancellationToken);
        Assert.Contains("the project changed", layouts.AutoStatus, StringComparison.Ordinal);
        Assert.Empty(Layout.Wires);
        Assert.Equal(41, Layout.Board.Columns);
    }

    [Fact]
    public void Screw_holes_go_in_the_corners_or_where_one_clicks()
    {
        _layouts.CornerHolesCommand.Execute(ScrewSize.M4);
        Assert.Equal(4, Layout.Wires.OfType<MountingHole>().Count());
        // The tool goes on with the same size; a click anywhere in a hole closes it.
        _layouts.ScrewToolCommand.Execute(null);
        Click(15, 10);
        Assert.Equal(new(15, 10), Assert.IsType<MountingHole>(Layout.Wires[^1]).At);
        Assert.Equal(ScrewSize.M4, ((MountingHole)Layout.Wires[^1]).Size);
        Click(15.6, 10.4);
        Assert.Equal(4, Layout.Wires.Length);

        // Dragged like anything else.
        Editor.SelectTool(LayoutTool.Select);
        Editor.PointerPressed(new Vec2(2, 2), EditorModifiers.None);
        Editor.PointerMoved(new Vec2(5, 4));
        Editor.PointerReleased(new Vec2(5, 4));
        Assert.Contains(Layout.Wires.OfType<MountingHole>(), h => h.At == new GridPoint(5, 4));
        _layouts.RemoveScrewHolesCommand.Execute(null);
        Assert.Empty(Layout.Wires);
        _schematic.Undo();
        Assert.Equal(4, Layout.Wires.Length);
    }

    [Fact]
    public void A_new_layout_opens_a_tab_with_every_part_in_the_tray()
    {
        Assert.Equal(["Schematic", "Perfboard 1"], _layouts.Views.Select(v => v.Name));
        Assert.True(_layouts.IsLayout);
        Assert.Equal(_schematic.Project.Schematic.Components.Length, _layouts.Tray.Count);
    }

    [Fact]
    public void Placing_takes_the_part_from_the_tray_and_selects_it()
    {
        var count = _layouts.Tray.Count;
        var id = PlaceFirst(5, 5);
        Assert.Equal(count - 1, _layouts.Tray.Count);
        Assert.Equal(new GridPoint(5, 5), Layout.Find(id)!.Placement!.Value.Position);
        Assert.Equal(id, Editor.SelectedPart!.Component.Id);
        Assert.Equal(LayoutTool.Select, Editor.Tool);
    }

    [Fact]
    public void Dragging_moves_the_part_in_one_undo_step()
    {
        var id = PlaceFirst(5, 5);
        Editor.PointerPressed(new Vec2(5, 5), EditorModifiers.None);
        Editor.PointerMoved(new Vec2(6, 5));
        Editor.PointerMoved(new Vec2(8, 7));
        Editor.PointerReleased(new Vec2(8, 7));
        Assert.Equal(new GridPoint(8, 7), Layout.Find(id)!.Placement!.Value.Position);
        _schematic.Undo();
        Assert.Equal(new GridPoint(5, 5), Layout.Find(id)!.Placement!.Value.Position);
    }

    [Fact]
    public void Rotate_and_delete_send_it_back_to_the_tray()
    {
        var id = PlaceFirst(5, 5);
        Editor.Rotate();
        Assert.Equal(Rotation.R90, Layout.Find(id)!.Placement!.Value.Rotation);
        Editor.DeleteSelection();
        Assert.Null(Layout.Find(id)?.Placement);
        Assert.Contains(_layouts.Tray, t => t.Component == id);
    }

    [Fact]
    public void The_trace_tool_bends_at_45_degrees_and_ends_on_a_double_click()
    {
        _layouts.ToolCommand.Execute(LayoutTool.Trace);
        Click(2, 2);
        Click(6, 4, clicks: 2);
        var trace = Assert.IsType<Trace>(Assert.Single(Layout.Wires));
        Assert.Equal([new(2, 2), new(4, 4), new(6, 4)], trace.Path);
        Assert.Empty(Editor.TracePath);
    }

    [Fact]
    public void A_trace_ends_on_a_lead()
    {
        var id = PlaceFirst(5, 5);
        var pad = Editor.Analysis!.Placed.Single(p => p.Component.Id == id).Pads.First().Hole;
        _layouts.ToolCommand.Execute(LayoutTool.Trace);
        Click(pad.X, pad.Y + 3);
        Click(pad.X, pad.Y);
        Assert.Single(Layout.Wires);
        Assert.Empty(Editor.TracePath);
    }

    [Fact]
    public void The_jumper_tool_takes_two_holes()
    {
        _layouts.ToolCommand.Execute(LayoutTool.Jumper);
        Click(1, 1);
        Click(1, 6);
        var jumper = Assert.IsType<Jumper>(Assert.Single(Layout.Wires));
        Assert.Equal((new GridPoint(1, 1), new GridPoint(1, 6)), (jumper.A, jumper.B));
    }

    [Fact]
    public void Lock_toggles()
    {
        var id = PlaceFirst(5, 5);
        Editor.ToggleLock();
        Assert.True(Layout.Find(id)!.Locked);
        Assert.True(_layouts.SelectedPartLocked);
        Editor.ToggleLock();
        Assert.False(Layout.Find(id)!.Locked);
    }

    [Fact]
    public void The_footprint_choices_fit_the_part_and_a_choice_is_kept()
    {
        var resistor = _layouts.Tray.First(t => t.Designator.StartsWith('R'));
        _layouts.PlaceCommand.Execute(resistor);
        Click(5, 5);
        var choices = _layouts.FootprintChoices;
        Assert.Null(choices[0].Id);
        var wide = choices.First(c => c.Id == "axial-r-6");
        _layouts.SelectedFootprint = wide;
        Assert.Equal("axial-r-6", Layout.Find(resistor.Component)!.Footprint);
        Assert.Equal(wide, _layouts.SelectedFootprint);
    }

    [Fact]
    public void Board_size_and_name_are_edits()
    {
        _layouts.BoardColumns = 40;
        _layouts.LayoutName = "Main board";
        Assert.Equal(40, Layout.Board.Columns);
        Assert.Equal("Main board", _layouts.Selected.Name);
        _schematic.Undo();
        Assert.Equal("Perfboard 1", _layouts.Selected.Name);
    }

    [Fact]
    public void Undoing_the_new_layout_closes_its_tab()
    {
        _schematic.Undo();
        Assert.Equal(["Schematic"], _layouts.Views.Select(v => v.Name));
        Assert.True(_layouts.IsSchematic);
        _schematic.Redo();
        Assert.Equal(2, _layouts.Views.Count);
    }

    [Fact]
    public void A_closed_tab_stops_following_the_project()
    {
        var closed = Editor;
        var redraws = 0;
        closed.Invalidated += (_, _) => ++redraws;
        _schematic.Undo();
        redraws = 0;
        _layouts.AddLayout();
        Assert.Equal(0, redraws);
    }

    [Fact]
    public void A_tab_deletes_its_own_layout_after_asking_and_undo_brings_it_back()
    {
        _layouts.AddLayout();
        Assert.Equal(["Schematic", "Perfboard 1", "Perfboard 2"], _layouts.Views.Select(v => v.Name));
        Assert.False(_layouts.Views[0].DeleteCommand.CanExecute(null));
        // It asks first, naming the layout; No keeps it.
        var asked = new List<string>();
        _layouts.ConfirmDelete = name =>
        {
            asked.Add(name);
            return Task.FromResult(asked.Count > 1);
        };
        _layouts.Views[1].DeleteCommand.Execute(null);
        Assert.Equal(["Perfboard 1"], asked);
        Assert.Equal(2, _schematic.Project.Layouts.Length);
        // Yes: the first board's tab goes while the second is open.
        _layouts.Views[1].DeleteCommand.Execute(null);
        Assert.Equal(["Perfboard 2"], _schematic.Project.Layouts.Select(l => l.Name));
        Assert.Equal(["Schematic", "Perfboard 2"], _layouts.Views.Select(v => v.Name));
        _schematic.Undo();
        Assert.Equal(["Perfboard 1", "Perfboard 2"], _schematic.Project.Layouts.Select(l => l.Name));
    }

    [Fact]
    public void Opening_another_document_resets_the_tabs()
    {
        _schematic.Load(Project.Empty);
        Assert.Equal(["Schematic"], _layouts.Views.Select(v => v.Name));
    }

    [Fact]
    public void Problems_follow_the_open_tab()
    {
        var document = new DocumentViewModel("test");
        document.Editor.Load(Example.All.Single(e => e.File == "starter.cheeseboard").Load());
        var schematicProblems = document.Problems;
        document.Layouts.AddLayout();
        Assert.Contains(document.Problems, p => p.Code == "DRC012");
        Assert.DoesNotContain(schematicProblems, p => p.Code.StartsWith("DRC", StringComparison.Ordinal));
    }

    [Fact]
    public void Route_goes_diagonal_first() =>
        Assert.Equal([new(0, 0), new(3, 3), new(7, 3)], LayoutEditor.Route(new(0, 0), new(7, 3)));

    [Fact]
    public void Shift_dragging_an_area_adds_to_the_selection()
    {
        var first = PlaceFirst(3, 3);
        var second = PlaceFirst(12, 9);
        Click(3, 3);
        Assert.Equal([first], Editor.SelectedParts);
        // An area round the second part, starting on empty board.
        Editor.PointerPressed(new Vec2(9.4, 6.4), EditorModifiers.Shift);
        Editor.PointerMoved(new Vec2(17.6, 12.6));
        Editor.PointerReleased(new Vec2(17.6, 12.6), EditorModifiers.Shift);
        Assert.Equal(new[] { first, second }.ToHashSet(), Editor.SelectedParts.ToHashSet());
        Editor.ClearSelection();
        Assert.Empty(Editor.SelectedParts);
    }

    [Fact]
    public void The_3d_view_takes_the_board_away_and_placing_a_part_brings_it_back()
    {
        Assert.True(_layouts.IsBoard);
        Assert.Contains("Drag parts", _layouts.EditorHint, StringComparison.Ordinal);
        _layouts.Show3D = true;
        Assert.False(_layouts.IsBoard);
        Assert.NotNull(_layouts.Scene);
        Assert.Contains("turn the board", _layouts.EditorHint, StringComparison.Ordinal);
        _layouts.PlaceCommand.Execute(_layouts.Tray[0]);
        Assert.False(_layouts.Show3D);
        Assert.Equal(LayoutTool.Place, Editor.Tool);
    }

    [Fact]
    public void A_tab_is_always_open()
    {
        var layout = _layouts.Selected;
        _layouts.Selected = null!;
        Assert.Same(layout, _layouts.Selected);
    }

    [Fact]
    public void The_cut_tool_cuts_a_strip_and_closes_it_again()
    {
        Editor.SelectTool(LayoutTool.Cut);
        Assert.Equal(LayoutTool.Select, Editor.Tool); // a perfboard has no strips

        _layouts.AddLayout(LayoutKind.Stripboard);
        Assert.Equal("Stripboard 1", _layouts.Selected.Name);
        Assert.True(_layouts.IsStripboard);
        Editor.SelectTool(LayoutTool.Trace);
        Assert.Equal(LayoutTool.Select, Editor.Tool);
        Editor.SelectTool(LayoutTool.Cut);
        Click(4, 3);
        Click(60, 3); // off the board
        Assert.Equal(new GridPoint(4, 3), Assert.IsType<TrackCut>(Assert.Single(Layout.Wires)).Hole);
        Click(4, 3);
        Assert.Empty(Layout.Wires);
        _schematic.Undo();
        Assert.Single(Layout.Wires);

        // A cut is picked and moved like a wire.
        Editor.SelectTool(LayoutTool.Select);
        Editor.PointerPressed(new Vec2(4, 3), EditorModifiers.None);
        Editor.PointerMoved(new Vec2(6, 5));
        Editor.PointerReleased(new Vec2(6, 5));
        Assert.Equal(new GridPoint(6, 5), Assert.IsType<TrackCut>(Assert.Single(Layout.Wires)).Hole);
        Editor.DeleteSelection();
        Assert.Empty(Layout.Wires);
    }

    [Fact]
    public void Tracks_on_a_pcb_snap_between_holes_and_change_layers_at_a_via()
    {
        _layouts.AddLayout(LayoutKind.Pcb);
        Assert.Equal("PCB 1", _layouts.Selected.Name);
        Editor.SelectTool(LayoutTool.Trace);
        Click(2.1, 2.1);
        Click(5.3, 2.1);
        Editor.PointerMoved(new Vec2(5.25, 6));
        Editor.AddVia();
        Assert.Equal(CopperLayer.Top, Editor.Layer);
        Click(9, 6);
        Click(9, 6);
        Assert.Equal(3, Layout.Wires.Length);
        const long p = Units.StandardPitch;
        var first = Assert.IsType<PcbTrack>(Layout.Wires[0]);
        Assert.Equal(CopperLayer.Bottom, first.Layer);
        Assert.Equal([new Point(2 * p, 2 * p), new Point((5 * p) + (p / 4), 2 * p), new Point((5 * p) + (p / 4), 6 * p)], first.Path);
        Assert.Equal(first.Path[^1], Assert.IsType<Via>(Layout.Wires[1]).At);
        Assert.Equal(CopperLayer.Top, Assert.IsType<PcbTrack>(Layout.Wires[2]).Layer);
        // The track and its via are one step.
        _schematic.Undo();
        _schematic.Undo();
        Assert.Empty(Layout.Wires);
    }

    [Fact]
    public void Pcb_rules_and_track_widths_are_set_in_the_panel()
    {
        _layouts.AddLayout(LayoutKind.Pcb);
        _layouts.TrackWidth = 0.6m;
        _layouts.Clearance = 0.3m;
        _layouts.BottomFill = "GND";
        Assert.Contains("GND", _layouts.FillChoices);
        Assert.Equal((600_000, 300_000, "GND"), (Layout.PcbRules.TrackWidth, Layout.PcbRules.Clearance, Layout.PcbRules.BottomPour));
        Editor.SelectTool(LayoutTool.Trace);
        Click(2, 2);
        Click(6, 2, clicks: 2);
        Editor.SelectTool(LayoutTool.Select);
        Click(4, 2);
        _layouts.TrackWidth = 1.2m;
        Assert.Equal(1_200_000, Assert.IsType<PcbTrack>(Assert.Single(Layout.Wires)).Width);
        Assert.Equal(600_000, Layout.PcbRules.TrackWidth);
        _layouts.LayerChoice = 0;
        Assert.False(_layouts.HasTwoLayers);
        Assert.True(_layouts.HasLinks);
        _layouts.BottomFill = "Nothing";
        Assert.Null(Layout.PcbRules.BottomPour);
    }

    [Fact]
    public void A_pcb_exports_its_files_and_takes_an_autorouters_tracks()
    {
        _layouts.AddLayout(LayoutKind.Pcb);
        var folder = Directory.CreateTempSubdirectory("cheeseboard-pcb").FullName;
        try
        {
            Assert.True(_layouts.ExportGerber(Path.Combine(folder, "a.zip")));
            Assert.Contains("do not order it yet", _layouts.AutoStatus, StringComparison.Ordinal);
            Assert.True(_layouts.ExportDesign(Path.Combine(folder, "a.dsn")));
            var session = Path.Combine(folder, "a.ses");
            File.WriteAllText(session, "(session x (routes (resolution um 10) (network_out (net GND (wire (path B.Cu 4000 0 0 25400 0))))))");
            Assert.True(_layouts.ImportSession(session));
            Assert.Equal(WireOrigin.Auto, Assert.IsType<PcbTrack>(Assert.Single(Layout.Wires)).Origin);
            File.WriteAllText(session, "nonsense");
            Assert.False(_layouts.ImportSession(session));
            Assert.StartsWith("Could not import a.ses", _layouts.AutoStatus, StringComparison.Ordinal);
            Assert.Single(Layout.Wires);
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    private PlacedPart Part(string designator) => Editor.Analysis!.Placed.Single(p => p.Component.Designator == designator);

    private ComponentId Place(string designator)
    {
        var item = _layouts.Tray.Single(t => _schematic.Project.Schematic.Find(t.Component)!.Designator == designator);
        _layouts.PlaceCommand.Execute(item);
        return item.Component;
    }

    [Fact]
    public void An_off_board_parts_wires_are_placed_one_by_one_and_dragged_one_by_one()
    {
        Place("V1");
        Assert.Contains("V1's + wire (1 of 2)", Editor.Hint, StringComparison.Ordinal);
        Click(3, 3);
        // The same hole does not take both.
        Click(3, 3);
        Assert.Contains("V1's - wire (2 of 2)", Editor.Hint, StringComparison.Ordinal);
        Assert.DoesNotContain(Editor.Analysis!.Placed, p => p.Component.Designator == "V1");
        Click(20, 12);
        Assert.Equal([new(3, 3), new(20, 12)], Part("V1").Pads.Select(p => p.Hole));

        // Between the wires there is nothing to take hold of.
        Click(1, 1);
        Click(11, 7);
        Assert.Empty(Editor.SelectedParts);

        Editor.PointerPressed(new Vec2(20, 12), EditorModifiers.None, 1);
        Editor.PointerMoved(new Vec2(22, 10));
        Editor.PointerMoved(new Vec2(25, 4));
        Editor.PointerReleased(new Vec2(25, 4));
        Assert.Equal([new(3, 3), new(25, 4)], Part("V1").Pads.Select(p => p.Hole));
        _schematic.Undo();
        Assert.Equal([new(3, 3), new(20, 12)], Part("V1").Pads.Select(p => p.Hole));
    }

    [Fact]
    public void Escape_forgets_the_wires_placed_so_far()
    {
        Place("V1");
        Click(3, 3);
        Editor.Cancel();
        Assert.Empty(Editor.PlacingHoles);
        Assert.DoesNotContain(Editor.Analysis!.Placed, p => p.Component.Designator == "V1");
    }

    [Fact]
    public void Several_parts_are_mounted_another_way_at_once()
    {
        var r1 = Place("R1");
        Click(5, 3);
        var r2 = Place("R2");
        Click(5, 6);
        // From the tray, before it is on the board.
        var r3 = _layouts.Tray.Single(t => _schematic.Project.Schematic.Find(t.Component)!.Designator == "R3").Component;
        _layouts.Mount([r3], "Standing up");
        Assert.Equal("Standing up", _layouts.MountingOf(r3));

        Click(7, 3);
        Editor.PointerPressed(new Vec2(7, 6), EditorModifiers.Shift, 1);
        Editor.PointerReleased(new Vec2(7, 6));
        Assert.Equal([r1, r2], Editor.SelectedParts.OrderBy(id => id == r1 ? 0 : 1));
        Assert.Equal(["Lying flat", "Standing up", Mounting.OffBoardName], _layouts.MountingChoices);
        Assert.Equal("Lying flat", _layouts.SelectedMounting);
        _layouts.SelectedMounting = "Standing up";
        Assert.All(Editor.Analysis!.Placed, p => Assert.Equal("axial-r-standing-1", p.Footprint.Id));
        _schematic.Undo();
        Assert.All(Editor.Analysis!.Placed, p => Assert.Equal("axial-r-4", p.Footprint.Id));

        // Off the board each lead becomes a wire in the same hole.
        _layouts.SelectedMounting = Mounting.OffBoardName;
        Assert.Equal([new(5, 3), new(9, 3)], Part("R1").Pads.Select(p => p.Hole));
        // Back to the usual way: nothing is stored.
        _layouts.SelectedMounting = "Lying flat";
        Assert.Null(Layout.Find(r1)!.Footprint);
    }
}
