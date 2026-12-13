using CheeseBoard.Core.Documents;
using CheeseBoard.Core.Editing;
using CheeseBoard.Core.Geometry;
using static CheeseBoard.Core.Tests.TestParts;

namespace CheeseBoard.Core.Tests.Editing;

public sealed class HistoryTests
{
    [Fact]
    public void Undo_and_redo_restore_snapshots()
    {
        var h = new History(Project.Empty);
        var id = ComponentId.New();
        h.Do(SchematicEdits.AddComponent(Resistor, new Transform(At(0, 0)), id));
        var added = h.Current;
        Assert.Equal("Add Resistor", h.NextUndo!.Description);
        Assert.True(h.Undo());
        Assert.Same(Project.Empty, h.Current);
        Assert.True(h.Redo());
        Assert.Same(added, h.Current);
        Assert.False(h.Redo());
    }

    [Fact]
    public void An_edit_that_changes_nothing_is_not_an_undo_step()
    {
        var h = new History(Project.Empty);
        Assert.False(h.Do(SchematicEdits.Move(Selection.Empty, At(1, 1))));
        Assert.False(h.Do(SchematicEdits.AddWire(At(1, 1), At(1, 1), ElementId.New())));
        Assert.False(h.CanUndo);
    }

    [Fact]
    public void A_drag_is_one_undo_step_until_sealed()
    {
        var h = new History(Project.Empty);
        var id = ComponentId.New();
        h.Do(SchematicEdits.AddComponent(Resistor, new Transform(At(0, 0)), id));
        var beforeDrag = h.Current;
        for (var i = 0; i < 5; ++i)
        {
            h.Do(SchematicEdits.Move(Selection.Of(id), At(1, 0)));
        }
        Assert.Equal(At(5, 0), h.Current.Schematic.Find(id)!.Placement.Offset);
        h.Undo();
        Assert.Same(beforeDrag, h.Current);

        h.Redo();
        h.Seal();
        h.Do(SchematicEdits.Move(Selection.Of(id), At(1, 0)));
        h.Undo();
        Assert.Equal(At(5, 0), h.Current.Schematic.Find(id)!.Placement.Offset);
    }

    [Fact]
    public void A_new_edit_clears_redo()
    {
        var h = new History(Project.Empty);
        h.Do(SchematicEdits.AddWire(At(0, 0), At(1, 0), ElementId.New()));
        h.Undo();
        h.Do(SchematicEdits.AddWire(At(0, 0), At(2, 0), ElementId.New()));
        Assert.False(h.CanRedo);
    }

    [Fact]
    public void Dirty_tracks_the_saved_snapshot()
    {
        var h = new History(Project.Empty);
        Assert.False(h.IsDirty);
        h.Do(SchematicEdits.AddWire(At(0, 0), At(1, 0), ElementId.New()));
        Assert.True(h.IsDirty);
        h.MarkSaved();
        Assert.False(h.IsDirty);
        h.Undo();
        Assert.True(h.IsDirty);
        h.Redo();
        Assert.False(h.IsDirty);
        // Undo below the save point and branch off: the saved snapshot is gone for good.
        h.Undo();
        h.Do(SchematicEdits.AddWire(At(0, 0), At(3, 0), ElementId.New()));
        h.Undo();
        h.Do(SchematicEdits.AddWire(At(0, 0), At(1, 0), ElementId.New()));
        Assert.True(h.IsDirty);
    }

    [Fact]
    public void A_drag_after_saving_does_not_merge_into_the_saved_step()
    {
        var h = new History(Project.Empty);
        var id = ComponentId.New();
        h.Do(SchematicEdits.AddComponent(Resistor, new Transform(At(0, 0)), id));
        h.Do(SchematicEdits.Move(Selection.Of(id), At(1, 0)));
        h.MarkSaved();
        h.Do(SchematicEdits.Move(Selection.Of(id), At(1, 0)));
        Assert.True(h.IsDirty);
        h.Undo();
        Assert.False(h.IsDirty);
    }
}
