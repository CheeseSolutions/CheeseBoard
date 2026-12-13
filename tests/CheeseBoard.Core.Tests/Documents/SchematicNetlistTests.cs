using CheeseBoard.Core.Connectivity;
using CheeseBoard.Core.Documents;
using CheeseBoard.Core.Editing;
using CheeseBoard.Core.Geometry;
using static CheeseBoard.Core.Tests.TestParts;

namespace CheeseBoard.Core.Tests.Documents;

public sealed class SchematicNetlistTests
{
    private readonly History _history = new(Project.Empty);

    private ComponentId Add(CheeseBoard.Core.Library.Part part, Point at, Rotation rotation = Rotation.R0)
    {
        var id = ComponentId.New();
        _history.Do(SchematicEdits.AddComponent(part, new Transform(at, rotation), id));
        return id;
    }

    private void Wire(Point a, Point b) => _history.Do(SchematicEdits.AddWire(a, b, ElementId.New()));

    private Netlist Nets()
    {
        _history.Do(SchematicEdits.Annotate());
        return SchematicNetlist.Compute(_history.Current);
    }

    [Fact]
    public void A_wire_joins_two_pins()
    {
        var r1 = Add(Resistor, At(0, 0));
        var r2 = Add(Resistor, At(10, 0));
        Wire(At(2, 0), At(8, 0));
        var nets = Nets();
        var net = Assert.Single(nets.Nets);
        Assert.Equal([new PinRef(r1, "2"), new PinRef(r2, "1")], net.Pins);
        Assert.Equal("Net-(R1-2)", net.Name);
        Assert.False(net.IsNamed);
        Assert.Equal([new PinRef(r1, "1"), new PinRef(r2, "2")], nets.Unconnected.OrderBy(p => p == new PinRef(r2, "2")));
    }

    [Fact]
    public void Wires_and_labels_know_their_net_and_a_dangling_wire_has_none()
    {
        Add(Resistor, At(0, 0));
        Add(Resistor, At(10, 0));
        Wire(At(2, 0), At(5, 0));
        Wire(At(5, 0), At(8, 0));
        Wire(At(30, 30), At(40, 30));
        _history.Do(SchematicEdits.AddLabel("MID", At(5, 0), Rotation.R0, ElementId.New()));
        var nets = Nets();
        var s = _history.Current.Schematic;
        Assert.Equal(["MID", "MID"], s.Wires.Take(2).Select(w => nets.ElementNets[w.Id]));
        Assert.False(nets.ElementNets.ContainsKey(s.Wires[2].Id));
        Assert.Equal("MID", nets.ElementNets[s.Labels[0].Id]);
    }

    [Fact]
    public void Pins_that_touch_connect_without_a_wire()
    {
        Add(Resistor, At(0, 0));
        Add(Resistor, At(4, 0));
        Assert.Single(Nets().Nets);
    }

    [Fact]
    public void A_wire_end_in_the_middle_of_another_wire_is_a_t_junction()
    {
        var r1 = Add(Resistor, At(0, 0));
        var r2 = Add(Resistor, At(10, 5), Rotation.R90);
        Wire(At(2, 0), At(20, 0));
        // R2 stands vertically: pin 1 at (10, 3), wired up to the middle of the first wire.
        Wire(At(10, 3), At(10, 0));
        var net = Assert.Single(Nets().Nets);
        Assert.Equal([new PinRef(r1, "2"), new PinRef(r2, "1")], net.Pins);
    }

    [Fact]
    public void Crossing_wires_do_not_connect()
    {
        Add(Resistor, At(-4, 0));
        Add(Resistor, At(0, -4), Rotation.R90);
        Wire(At(-2, 0), At(5, 0));
        Wire(At(0, -2), At(0, 5));
        var nets = Nets();
        Assert.Empty(nets.Nets.Where(n => n.Pins.Length > 1));
    }

    [Fact]
    public void Labels_with_the_same_name_join_and_name_the_net()
    {
        var r1 = Add(Resistor, At(0, 0));
        var r2 = Add(Resistor, At(20, 20));
        _history.Do(SchematicEdits.AddLabel("OUT", At(2, 0), Rotation.R0, ElementId.New()));
        _history.Do(SchematicEdits.AddLabel("OUT", At(18, 20), Rotation.R0, ElementId.New()));
        var net = Assert.Single(Nets().Nets);
        Assert.Equal("OUT", net.Name);
        Assert.True(net.IsNamed);
        Assert.Equal([new PinRef(r1, "2"), new PinRef(r2, "1")], net.Pins);
    }

    [Fact]
    public void A_power_port_name_wins_over_a_label()
    {
        Add(Resistor, At(0, 0));
        _history.Do(SchematicEdits.AddLabel("A_LABEL", At(2, 0), Rotation.R0, ElementId.New()));
        _history.Do(SchematicEdits.AddPort("GND", At(2, 0), PowerStyle.Ground, ElementId.New()));
        Assert.Equal("GND", Assert.Single(Nets().Nets).Name);
    }

    [Fact]
    public void A_pin_on_a_dangling_wire_is_a_one_pin_net_not_unconnected()
    {
        var r1 = Add(Resistor, At(0, 0));
        Wire(At(2, 0), At(5, 0));
        var nets = Nets();
        Assert.Equal([new PinRef(r1, "2")], Assert.Single(nets.Nets).Pins);
        Assert.Equal([new PinRef(r1, "1")], nets.Unconnected);
    }

    [Fact]
    public void Rotated_and_mirrored_pins_land_where_drawn()
    {
        var q = ComponentId.New();
        // Mirrored: the base points right, at (2, 0) from the origin.
        _history.Do(SchematicEdits.AddComponent(Npn, new Transform(At(0, 0), Rotation.R0, Mirrored: true), q));
        _history.Do(SchematicEdits.AddLabel("BASE", At(2, 0), Rotation.R0, ElementId.New()));
        Assert.Equal([new PinRef(q, "2")], Nets().Find("BASE")!.Pins);
    }

    [Fact]
    public void Net_names_and_pins_use_natural_order()
    {
        var ids = Enumerable.Range(0, 11).Select(i => Add(Resistor, At(i * 20, 0))).ToList();
        foreach (var i in Enumerable.Range(0, 11))
        {
            _history.Do(SchematicEdits.AddPort("GND", At(i * 20 - 2, 0), PowerStyle.Ground, ElementId.New()));
        }
        var gnd = Nets().Find("GND")!;
        Assert.Equal(ids.Select(id => new PinRef(id, "1")), gnd.Pins);
    }

    [Theory]
    [InlineData(5, 0, true)]
    [InlineData(0, 0, true)]
    [InlineData(11, 0, false)]
    [InlineData(5, 1, false)]
    public void On_segment_is_exact(long x, long y, bool expected) =>
        Assert.Equal(expected, SchematicNetlist.OnSegment(new(x, y), new(0, 0), new(10, 0)));
}
