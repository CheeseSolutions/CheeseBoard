using CheeseBoard.Core.Documents;
using CheeseBoard.Core.Editing;
using CheeseBoard.Core.Geometry;
using static CheeseBoard.Core.Tests.TestParts;

namespace CheeseBoard.Core.Tests.Documents;

public sealed class SchematicGeometryTests
{
    private readonly History _h = new(Project.Empty);
    private readonly ComponentId _r = ComponentId.New();
    private readonly ElementId _wire = ElementId.New();

    public SchematicGeometryTests()
    {
        _h.Do(SchematicEdits.AddComponent(Resistor, new Transform(At(0, 0)), _r));
        _h.Do(SchematicEdits.AddWire(At(2, 0), At(8, 0), _wire));
    }

    [Fact]
    public void Pins_win_over_wires_and_bodies()
    {
        var hit = SchematicGeometry.HitTest(_h.Current, At(2, 0) + new Point(G / 10, 0), G / 4);
        Assert.Equal(new PinHit(new(_r, "2"), At(2, 0)), hit);
        Assert.Equal(new ElementHit(_wire), SchematicGeometry.HitTest(_h.Current, At(5, 0) + new Point(0, G / 5), G / 4));
        Assert.Equal(new ComponentHit(_r), SchematicGeometry.HitTest(_h.Current, At(0, 0), G / 4));
        Assert.Null(SchematicGeometry.HitTest(_h.Current, At(5, 5), G / 4));
    }

    [Fact]
    public void A_rubber_band_takes_only_what_is_inside()
    {
        var sel = SchematicGeometry.ItemsInside(_h.Current, new Rect(At(-3, -3), At(3, 3)));
        Assert.Equal([_r], sel.Components);
        Assert.Empty(sel.Elements);
    }

    [Fact]
    public void Dragging_a_component_stretches_its_wires()
    {
        _h.Do(SchematicEdits.Drag(Selection.Of(_r), At(0, 2)));
        var wire = _h.Current.Schematic.Wires.Single();
        Assert.Equal((At(2, 2), At(8, 0)), (wire.A, wire.B));
    }

    [Fact]
    public void Junctions_are_drawn_at_t_joints_and_three_way_meets()
    {
        _h.Do(SchematicEdits.AddWire(At(5, 0), At(5, 5), ElementId.New()));
        _h.Do(SchematicEdits.AddWire(At(8, 0), At(8, 5), ElementId.New()));
        _h.Do(SchematicEdits.AddWire(At(8, 0), At(12, 0), ElementId.New()));
        Assert.Equal([At(5, 0), At(8, 0)], SchematicGeometry.Junctions(_h.Current));
    }

    [Fact]
    public void A_wire_end_on_a_pin_is_no_junction() => Assert.Empty(SchematicGeometry.Junctions(_h.Current));
}
