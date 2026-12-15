using CheeseBoard.Core.Documents;
using CheeseBoard.Core.Editing;
using CheeseBoard.Core.Geometry;
using CheeseBoard.Core.Library;

namespace CheeseBoard.App.Tests.Schematic;

/// <summary>Circuits for rendering checks.</summary>
internal static class SampleCircuits
{
    private const long G = Units.SchematicGrid;

    private static Point At(long x, long y) => new(x * G, y * G);

    /// <summary>Every built-in part in a grid, each also rotated, for a look at the symbols.</summary>
    public static Project Gallery()
    {
        var h = new History(Project.Empty with { Name = "Gallery" });
        var i = 0;
        foreach (var part in BuiltInParts.All)
        {
            var (x, y) = (i % 6 * 16, i / 6 * 14);
            h.Do(SchematicEdits.AddComponent(part, new Transform(At(x, y)), ComponentId.New()));
            h.Do(SchematicEdits.AddComponent(part, new Transform(At(x + 8, y), Rotation.R90), ComponentId.New()));
            ++i;
        }
        h.Do(SchematicEdits.Annotate());
        return h.Current;
    }

    /// <summary>Every input device across a supply, with a signal source and a battery: something to operate.</summary>
    public static Project Inputs()
    {
        var h = new History(Project.Empty with { Name = "Inputs" });
        ComponentId Add(Part part, long x, long y)
        {
            var id = ComponentId.New();
            h.Do(SchematicEdits.AddComponent(part, new Transform(At(x, y)), id));
            return id;
        }
        void Label(ComponentId id, string pin, string net)
        {
            var c = h.Current.Schematic.Find(id)!;
            var end = SchematicGeometry.PinEnds(h.Current, c).Single(e => e.Pin == pin).At;
            h.Do(SchematicEdits.AddLabel(net, end, end.X < c.Placement.Offset.X ? Rotation.R180 : Rotation.R0, ElementId.New()));
        }
        var (battery, signal) = (Add(BuiltInParts.Battery(), 0, 0), Add(BuiltInParts.SignalSource(), 0, 16));
        Label(battery, "1", "VCC");
        Label(battery, "2", "GND");
        Label(signal, "1", "SIG");
        Label(signal, "2", "GND");
        var i = 0;
        foreach (var part in BuiltInParts.All.Where(p => p.Spice?.Kind is SpiceKind.Potentiometer or SpiceKind.Switch or SpiceKind.LightResistor or SpiceKind.Thermistor && !p.Id.Contains("1x12", StringComparison.Ordinal)))
        {
            var id = Add(part, 20 + i % 5 * 20, i / 5 * 18);
            ++i;
            foreach (var pin in part.Symbol.Pins.Select((p, n) => (p.Number, Net: n == 0 ? "VCC" : $"N{i}{(char)('A' + n - 1)}"))) Label(id, pin.Number, pin.Net);
        }
        h.Do(SchematicEdits.Annotate());
        return h.Current;
    }

    /// <summary>A single-transistor class-A common-emitter stage with bias divider, bypassed emitter and coupling caps.</summary>
    public static Project ClassAStage()
    {
        var h = new History(Project.Empty with { Name = "Class A stage" });
        void Part(Part part, long x, long y, string value, Rotation rotation = Rotation.R0)
        {
            var id = ComponentId.New();
            h.Do(SchematicEdits.AddComponent(part, new Transform(At(x, y), rotation), id));
            h.Do(SchematicEdits.SetValue(id, value));
        }
        void Wire(long x1, long y1, long x2, long y2) => h.Do(SchematicEdits.AddWire(At(x1, y1), At(x2, y2), ElementId.New()));
        void Port(string net, long x, long y) =>
            h.Do(SchematicEdits.AddPort(net, At(x, y), net == "GND" ? PowerStyle.Ground : PowerStyle.Rail, ElementId.New()));

        Part(BuiltInParts.Bjt(pnp: false), 0, 0, "2N3904");
        Part(BuiltInParts.Resistor(), 2, -8, "4k7");
        Part(BuiltInParts.Resistor(), 2, 8, "1k");
        Part(BuiltInParts.Resistor(), -6, -8, "47k");
        Part(BuiltInParts.Resistor(), -6, 8, "10k");
        Part(BuiltInParts.ElectrolyticCapacitor(), 8, 8, "100u");
        Part(BuiltInParts.Capacitor(), -12, 0, "100n", Rotation.R270);
        Part(BuiltInParts.ElectrolyticCapacitor(), 6, -4, "10u", Rotation.R90);
        Part(BuiltInParts.SignalSource(), -16, 4, "sine 100mV 1kHz");
        Part(BuiltInParts.Resistor(), 14, 0, "10k");
        Wire(-4, 0, -6, 0);
        Wire(-6, -4, -6, 4);
        Wire(-8, 0, -6, 0);
        Wire(2, 4, 8, 4);
        Wire(10, -4, 14, -4);
        Port("+9V", 2, -12);
        Port("+9V", -6, -12);
        Port("GND", 2, 12);
        Port("GND", -6, 12);
        Port("GND", 8, 12);
        Port("GND", -16, 8);
        Port("GND", 14, 4);
        h.Do(SchematicEdits.AddLabel("OUT", At(14, -4), Rotation.R0, ElementId.New()));
        h.Do(SchematicEdits.Annotate());
        return h.Current;
    }
}
