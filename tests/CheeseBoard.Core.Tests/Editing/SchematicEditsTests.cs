using CheeseBoard.Core.Documents;
using CheeseBoard.Core.Editing;
using CheeseBoard.Core.Geometry;
using static CheeseBoard.Core.Tests.TestParts;

namespace CheeseBoard.Core.Tests.Editing;

public sealed class SchematicEditsTests
{
    [Fact]
    public void Annotate_numbers_in_reading_order_and_skips_taken_numbers()
    {
        var h = new History(Project.Empty);
        var bottom = ComponentId.New();
        var topRight = ComponentId.New();
        var topLeft = ComponentId.New();
        var fixedOne = ComponentId.New();
        h.Do(SchematicEdits.AddComponent(Resistor, new Transform(At(0, 10)), bottom));
        h.Do(SchematicEdits.AddComponent(Resistor, new Transform(At(10, 0)), topRight));
        h.Do(SchematicEdits.AddComponent(Resistor, new Transform(At(0, 0)), topLeft));
        h.Do(SchematicEdits.AddComponent(Resistor, new Transform(At(20, 20)), fixedOne));
        h.Do(SchematicEdits.SetDesignator(fixedOne, "R2"));
        h.Do(SchematicEdits.Annotate());
        var s = h.Current.Schematic;
        Assert.Equal("R1", s.Find(topLeft)!.Designator);
        Assert.Equal("R3", s.Find(topRight)!.Designator);
        Assert.Equal("R4", s.Find(bottom)!.Designator);
    }

    [Fact]
    public void Adding_parts_embeds_each_once_and_deleting_the_last_use_removes_it()
    {
        var h = new History(Project.Empty);
        var a = ComponentId.New();
        var b = ComponentId.New();
        h.Do(SchematicEdits.AddComponent(Resistor, new Transform(At(0, 0)), a));
        h.Do(SchematicEdits.AddComponent(Resistor, new Transform(At(5, 0)), b));
        Assert.Single(h.Current.Library);
        h.Do(SchematicEdits.Delete(Selection.Of(a)));
        Assert.Single(h.Current.Library);
        h.Do(SchematicEdits.Delete(Selection.Of(b)));
        Assert.Empty(h.Current.Library);
    }

    [Fact]
    public void Move_takes_wires_labels_and_ports_along()
    {
        var h = new History(Project.Empty);
        var wire = ElementId.New();
        var label = ElementId.New();
        h.Do(SchematicEdits.AddWire(At(0, 0), At(2, 0), wire));
        h.Do(SchematicEdits.AddLabel("X", At(2, 0), Rotation.R0, label));
        h.Do(SchematicEdits.Move(Selection.Of(wire, label), At(0, 3)));
        var s = h.Current.Schematic;
        Assert.Equal((At(0, 3), At(2, 3)), (s.Wires[0].A, s.Wires[0].B));
        Assert.Equal(At(2, 3), s.Labels[0].Position);
    }

    [Fact]
    public void Properties_are_set_and_removed()
    {
        var h = new History(Project.Empty);
        var id = ComponentId.New();
        h.Do(SchematicEdits.AddComponent(Resistor, new Transform(At(0, 0)), id));
        h.Do(SchematicEdits.SetProperty(id, "Tolerance", "1%"));
        Assert.Equal("1%", h.Current.Schematic.Find(id)!.Properties["Tolerance"]);
        h.Do(SchematicEdits.SetProperty(id, "Tolerance", ""));
        Assert.Empty(h.Current.Schematic.Find(id)!.Properties);
    }

    [Fact]
    public void Labels_and_ports_are_renamed()
    {
        var h = new History(Project.Empty);
        var label = ElementId.New();
        var port = ElementId.New();
        h.Do(SchematicEdits.AddLabel("X", At(0, 0), Rotation.R0, label));
        h.Do(SchematicEdits.AddPort("+9V", At(4, 0), PowerStyle.Rail, port));
        h.Do(SchematicEdits.RenameNet(label, " OUT "));
        h.Do(SchematicEdits.RenameNet(port, "+12V"));
        Assert.Equal("OUT", h.Current.Schematic.Labels[0].Name);
        Assert.Equal("+12V", h.Current.Schematic.Ports[0].Net);
        Assert.False(h.Do(SchematicEdits.RenameNet(port, "  ")));
    }
}
