using CheeseBoard.Core.Documents;
using CheeseBoard.Core.Editing;
using CheeseBoard.Core.Geometry;
using CheeseBoard.Core.Layouts;
using CheeseBoard.Core.Library;

namespace CheeseBoard.Core.Tests.Samples;

/// <summary>
/// The sample circuits in the repo's <c>samples/</c> folder (the app's Examples menu), drawn in code so they can be
/// rebuilt when the format changes: <c>CHEESEBOARD_WRITE_SAMPLES=1 dotnet test</c> rewrites the files. Positions are in
/// schematic grid steps (50 mil); pins are found by name, so a wire ends exactly on its pin.
/// </summary>
internal static class SampleProjects
{
    /// <summary>File name, project, and the pins each net must join ("R1.1"), net by net.</summary>
    public static IEnumerable<(string File, Project Project, string[][] Nets)> All()
    {
        yield return ("starter.cheeseboard", Starter(), [
            ["V1.+", "R1.1", "R3.1"], ["R1.2", "R2.1"], ["R3.2", "D1.A"], ["V1.-", "R2.2", "D1.K"]]);
        yield return ("class-a-transistor.cheeseboard", ClassATransistor(), [
            ["Q1.B", "R3.2", "R4.1", "C1.2"], ["Q1.C", "R1.2", "C3.+"], ["Q1.E", "R2.1", "C2.+"], ["C1.1", "V1.+"], ["C3.-", "R5.1"],
            ["R1.1", "R3.1"], ["R2.2", "R4.2", "C2.-", "V1.-", "R5.2"]]);
        yield return ("class-a-tube.cheeseboard", ClassATube(), [
            ["V2.P", "R1.2", "C3.1"], ["V2.G", "R2.1", "C1.2"], ["V2.K", "R3.1", "C2.+"], ["V1.+", "C1.1"], ["C3.2", "R4.1"],
            ["R1.1"], ["V1.-", "R2.2", "R3.2", "C2.-", "R4.2"]]);
        yield return ("vibrato.cheeseboard", Vibrato(), [
            // The LFO: a phase-shift oscillator.
            ["Q1.B", "R1.2", "R2.1", "C3.2"], ["Q1.C", "R3.2", "C1.1", "C7.+"], ["Q1.E", "R4.1", "R21.1"], ["R21.2", "C2.+"], ["C1.2", "R5.1", "C4.1"],
            ["C4.2", "RV1.1", "C3.1"], ["C7.-", "RV2.1"], ["RV2.W", "R6.1"], ["RV3.W", "R7.1"], ["R6.2", "R7.2", "R12.2", "R13.2"],
            // The phase-shift stages.
            ["V1.+", "C5.1"], ["C5.2", "R8.2", "R9.1", "Q2.B"], ["Q2.C", "R10.2", "J1.D", "R19.2"], ["Q2.E", "R11.1", "C6.1"], ["J1.G", "R12.1"],
            ["J1.S", "C6.2", "C10.1", "R19.1"], ["C10.2", "R17.2", "R18.1", "Q3.B"], ["Q3.C", "R14.2", "J2.D", "R20.2"], ["Q3.E", "R15.1", "C8.1"], ["J2.G", "R13.1"],
            ["J2.S", "C8.2", "C9.1", "R20.1"], ["C9.2", "R16.1"],
            ["R1.1", "R3.1", "RV3.1", "R8.1", "R10.1", "R14.1", "R17.1"],
            ["R2.2", "R4.2", "C2.-", "R5.2", "RV1.W", "RV1.3", "RV2.3", "RV3.3", "V1.-", "R9.2", "R11.2", "R15.2", "R18.2", "R16.2"]]);
    }

    /// <summary>A 9 V source, a divider and an LED with its resistor: the smallest thing to look at.</summary>
    /// <summary>
    /// The sample with its perfboard: auto layout from scratch (one worker and a fixed number of rounds, so the result is
    /// the same every time), on a board big enough for it.
    /// </summary>
    public static Project WithPerfboard(string file, Project project)
    {
        var board = file switch
        {
            "starter.cheeseboard" => new BoardSpec(20, 14),
            "vibrato.cheeseboard" => new BoardSpec(48, 32),
            _ => new BoardSpec(30, 20),
        };
        var layout = Layout.Create("Perfboard", board);
        project = project.WithLayout(layout);
        var options = new AutoLayoutOptions { Workers = 1, MaxRounds = 4, TimeLimit = TimeSpan.FromMinutes(5) };
        var result = AutoLayout.Run(project, layout.Id, options);
        project = LayoutEdits.SetPlacements(layout.Id, result.Placements).Apply(project);
        return LayoutEdits.ReplaceAutoWires(layout.Id, result.Wires).Apply(project);
    }

    public static Project Starter()
    {
        var s = new Sketch("Starter");
        var v1 = s.Vertical(BuiltInParts.VoltageSource(), "V1", 0, 0, "9V", "+");
        var r1 = s.Vertical(BuiltInParts.Resistor(), "R1", 8, -6, "10k", "1");
        var r2 = s.Vertical(BuiltInParts.Resistor(), "R2", 8, 6, "10k", "1");
        var r3 = s.Vertical(BuiltInParts.Resistor(), "R3", 18, -6, "1k", "1");
        var d1 = s.Vertical(BuiltInParts.Diode(BuiltInParts.DiodeKind.Led), "D1", 18, 6, "red", "A");
        s.Wire(s.Pin(v1, "+"), At(0, -10), s.Pin(r1, "1"), s.Pin(r3, "1"));
        s.Wire(s.Pin(r1, "2"), s.Pin(r2, "1"));
        s.Wire(s.Pin(r3, "2"), s.Pin(d1, "A"));
        s.Wire(s.Pin(v1, "-"), At(0, 10), s.Pin(r2, "2"), s.Pin(d1, "K"));
        s.Rail("+9V", At(0, -10));
        s.Ground(At(0, 10));
        s.Wire(s.Pin(r1, "2"), At(12, -2));
        s.Label("MID", At(12, -2));
        return s.Done();
    }

    /// <summary>A 2N3904 common-emitter stage: divider bias, bypassed emitter, coupling caps, a 10k load.</summary>
    public static Project ClassATransistor()
    {
        var s = new Sketch("Class-A transistor stage");
        var q1 = s.Place(BuiltInParts.Bjt(pnp: false), "Q1", 0, 0, "2N3904");
        var r1 = s.Vertical(BuiltInParts.Resistor(), "R1", 2, -8, "4k7", "1");
        var r2 = s.Vertical(BuiltInParts.Resistor(), "R2", 2, 8, "1k", "1");
        var r3 = s.Vertical(BuiltInParts.Resistor(), "R3", -6, -8, "47k", "1");
        var r4 = s.Vertical(BuiltInParts.Resistor(), "R4", -6, 8, "10k", "1");
        var c2 = s.Vertical(BuiltInParts.ElectrolyticCapacitor(), "C2", 8, 8, "100u", "+");
        var c1 = s.Horizontal(BuiltInParts.Capacitor(), "C1", -12, 0, "100n", "1");
        var c3 = s.Horizontal(BuiltInParts.ElectrolyticCapacitor(), "C3", 6, -4, "10u", "+");
        var v1 = s.Vertical(BuiltInParts.SignalSource(), "V1", -16, 4, "sine 10mV 1kHz", "+");
        var r5 = s.Vertical(BuiltInParts.Resistor(), "R5", 14, 0, "10k", "1");
        s.Wire(s.Pin(r3, "2"), At(-6, 0), s.Pin(r4, "1"));
        s.Wire(s.Pin(q1, "B"), At(-6, 0));
        s.Wire(s.Pin(c1, "2"), At(-6, 0));
        s.Wire(s.Pin(v1, "+"), s.Pin(c1, "1"));
        s.Wire(s.Pin(q1, "E"), s.Pin(c2, "+"));
        s.Wire(s.Pin(c3, "-"), s.Pin(r5, "1"));
        foreach (var (id, pin) in new[] { (r1, "1"), (r3, "1") }) s.Rail("+9V", s.Pin(id, pin));
        foreach (var (id, pin) in new[] { (r2, "2"), (r4, "2"), (c2, "-"), (v1, "-"), (r5, "2") }) s.Ground(s.Pin(id, pin));
        s.Label("OUT", s.Pin(r5, "1"));
        return s.Done();
    }

    /// <summary>Half a 12AX7 as a common-cathode stage at 250 V: 100k plate load, bypassed 1k5 cathode.</summary>
    public static Project ClassATube()
    {
        var s = new Sketch("Class-A tube stage");
        var v2 = s.Place(BuiltInParts.Triode(), "V2", 0, 0, "12AX7");
        var r1 = s.Vertical(BuiltInParts.Resistor(), "R1", 0, -9, "100k", "1");
        var r3 = s.Vertical(BuiltInParts.Resistor(), "R3", 0, 9, "1k5", "1");
        var c2 = s.Vertical(BuiltInParts.ElectrolyticCapacitor(), "C2", 6, 9, "22u", "+");
        var r2 = s.Vertical(BuiltInParts.Resistor(), "R2", -8, 4, "1M", "1");
        var c1 = s.Horizontal(BuiltInParts.Capacitor(), "C1", -14, 0, "22n", "1");
        var v1 = s.Vertical(BuiltInParts.SignalSource(), "V1", -22, 4, "sine 50mV 1kHz", "+");
        var c3 = s.Horizontal(BuiltInParts.Capacitor(), "C3", 6, -5, "22n", "1");
        var r4 = s.Vertical(BuiltInParts.Resistor(), "R4", 14, -1, "1M", "1");
        s.Wire(s.Pin(v2, "K"), s.Pin(c2, "+"));
        s.Wire(s.Pin(v2, "G"), s.Pin(r2, "1"));
        s.Wire(s.Pin(c1, "2"), s.Pin(r2, "1"));
        s.Wire(s.Pin(v1, "+"), s.Pin(c1, "1"));
        s.Wire(s.Pin(v2, "P"), s.Pin(c3, "1"));
        s.Wire(s.Pin(c3, "2"), s.Pin(r4, "1"));
        s.Rail("+250V", s.Pin(r1, "1"));
        foreach (var (id, pin) in new[] { (r3, "2"), (c2, "-"), (r2, "2"), (v1, "-"), (r4, "2") }) s.Ground(s.Pin(id, pin));
        s.Label("OUT", s.Pin(r4, "1"));
        return s.Done();
    }

    /// <summary>
    /// A vibrato: a BJT phase-shift LFO (RATE) whose sine, set by DEPTH and offset by BIAS, sweeps two JFETs; each
    /// JFET is the resistor of a phase-shift stage (a BJT phase splitter with a capacitor), so the delay wobbles.
    /// </summary>
    public static Project Vibrato()
    {
        var s = new Sketch("JFET/BJT vibrato");

        // Input and the first phase splitter.
        var v1 = s.Vertical(BuiltInParts.SignalSource(), "V1", 0, 4, "sine 100mV 440Hz", "+");
        var c5 = s.Horizontal(BuiltInParts.Capacitor(), "C5", 6, 0, "100n", "1");
        var r8 = s.Vertical(BuiltInParts.Resistor(), "R8", 12, -4, "100k", "1");
        var r9 = s.Vertical(BuiltInParts.Resistor(), "R9", 12, 4, "82k", "1");
        var q2 = s.Place(BuiltInParts.Bjt(pnp: false), "Q2", 20, 0, "2N3904");
        var r10 = s.Vertical(BuiltInParts.Resistor(), "R10", 22, -8, "4k7", "1");
        var r11 = s.Vertical(BuiltInParts.Resistor(), "R11", 22, 8, "4k7", "1");
        var j1 = s.Place(BuiltInParts.Jfet(pChannel: false), "J1", 32, -2, "J201");
        var c6 = s.Horizontal(BuiltInParts.Capacitor(), "C6", 30, 12, "47n", "1");
        var r12 = s.Vertical(BuiltInParts.Resistor(), "R12", 28, 3, "1M", "1");
        s.Wire(s.Pin(v1, "+"), s.Pin(c5, "1"));
        s.Wire(s.Pin(c5, "2"), s.Pin(r8, "2"), s.Pin(q2, "B"));
        s.Wire(s.Pin(q2, "C"), At(26, -4), At(26, -6), s.Pin(j1, "D"));
        s.Wire(s.Pin(q2, "E"), At(26, 4), s.Pin(c6, "1"));
        s.Wire(s.Pin(j1, "S"), At(34, 4), s.Pin(c6, "2"));
        // A DC path for the stage's output across the JFET: the source rests at the drain's voltage, so the gate (from
        // LFO, just below it) holds the JFET near pinch-off, where the LFO sweeps its resistance.
        var r19 = s.Vertical(BuiltInParts.Resistor(), "R19", 34, 16, "1M", "1");
        s.Label("DRAIN1", s.Pin(r19, "2"));
        s.Label("DRAIN1", s.Pin(j1, "D"));
        s.Label("LFO", s.Pin(r12, "2"));

        // The second phase splitter (AC coupled, biased like the first, so both JFETs sit at the same DC) and the output.
        var c10 = s.Horizontal(BuiltInParts.Capacitor(), "C10", 38, 4, "100n", "1");
        var r17 = s.Vertical(BuiltInParts.Resistor(), "R17", 42, 0, "100k", "1");
        var r18 = s.Vertical(BuiltInParts.Resistor(), "R18", 42, 8, "82k", "1");
        var q3 = s.Place(BuiltInParts.Bjt(pnp: false), "Q3", 46, 4, "2N3904");
        var r14 = s.Vertical(BuiltInParts.Resistor(), "R14", 48, -4, "4k7", "1");
        var r15 = s.Vertical(BuiltInParts.Resistor(), "R15", 48, 12, "4k7", "1");
        var j2 = s.Place(BuiltInParts.Jfet(pChannel: false), "J2", 58, 2, "J201");
        var c8 = s.Horizontal(BuiltInParts.Capacitor(), "C8", 56, 16, "47n", "1");
        var r13 = s.Vertical(BuiltInParts.Resistor(), "R13", 54, 7, "1M", "1");
        var c9 = s.Horizontal(BuiltInParts.Capacitor(), "C9", 64, 8, "1u", "1");
        var r16 = s.Vertical(BuiltInParts.Resistor(), "R16", 68, 12, "100k", "1");
        s.Wire(At(34, 4), s.Pin(c10, "1"));
        s.Wire(s.Pin(q3, "C"), At(52, 0), At(52, -2), s.Pin(j2, "D"));
        s.Wire(s.Pin(q3, "E"), At(52, 8), s.Pin(c8, "1"));
        s.Wire(s.Pin(j2, "S"), At(60, 8), s.Pin(c8, "2"));
        var r20 = s.Vertical(BuiltInParts.Resistor(), "R20", 60, 20, "1M", "1");
        s.Label("DRAIN2", s.Pin(r20, "2"));
        s.Label("DRAIN2", s.Pin(j2, "D"));
        s.Label("LFO", s.Pin(r13, "2"));
        s.Label("OUT", s.Pin(r16, "1"));

        // The LFO: a common-emitter stage with three RC sections from collector back to base (about 5 Hz).
        var q1 = s.Place(BuiltInParts.Bjt(pnp: false), "Q1", 8, 44, "2N3904");
        var r3 = s.Vertical(BuiltInParts.Resistor(), "R3", 10, 36, "4k7", "1");
        var r4 = s.Vertical(BuiltInParts.Resistor(), "R4", 10, 52, "1k", "1");
        // R21 limits the stage's gain to a little over what the oscillator needs: a cleaner sine than full bypass.
        var r21 = s.Vertical(BuiltInParts.Resistor(), "R21", 16, 52, "100", "1");
        var c2 = s.Vertical(BuiltInParts.ElectrolyticCapacitor(), "C2", 16, 60, "100u", "+");
        var r1 = s.Vertical(BuiltInParts.Resistor(), "R1", 4, 40, "100k", "1");
        var r2 = s.Vertical(BuiltInParts.Resistor(), "R2", 4, 48, "22k", "1");
        var c1 = s.Horizontal(BuiltInParts.Capacitor(), "C1", 22, 40, "1u", "1");
        var r5 = s.Vertical(BuiltInParts.Resistor(), "R5", 26, 44, "10k", "1");
        var c4 = s.Horizontal(BuiltInParts.Capacitor(), "C4", 30, 40, "1u", "1");
        var rate = s.Place(BuiltInParts.Potentiometer(), "RV1", 34, 44, "25k");
        var c3 = s.Horizontal(BuiltInParts.Capacitor(), "C3", 42, 40, "1u", "1");
        s.Wire(s.Pin(q1, "E"), s.Pin(r21, "1"));
        s.Wire(s.Pin(q1, "C"), s.Pin(c1, "1"));
        s.Wire(s.Pin(rate, "W"), At(38, 48), s.Pin(rate, "3"));
        s.Wire(s.Pin(rate, "1"), s.Pin(c3, "1"));
        s.Wire(s.Pin(c3, "2"), At(46, 26), At(0, 26), At(0, 44), s.Pin(q1, "B"));

        // DEPTH scales the LFO, BIAS sets the JFETs' resting point; both meet on the LFO net.
        var c7 = s.Horizontal(BuiltInParts.ElectrolyticCapacitor(), "C7", 56, 40, "10u", "+");
        var depth = s.Place(BuiltInParts.Potentiometer(), "RV2", 60, 44, "25k");
        var r6 = s.Horizontal(BuiltInParts.Resistor(), "R6", 68, 44, "220k", "1");
        var bias = s.Place(BuiltInParts.Potentiometer(), "RV3", 84, 44, "25k");
        var r7 = s.Horizontal(BuiltInParts.Resistor(), "R7", 92, 44, "47k", "1");
        // BIAS sets the JFETs' gates just below their sources (about 5.6 V): a little past pinch-off.
        s.Property(bias, "position", "0.35");
        // The sweep comes from the oscillator's collector, where its swing is largest.
        s.Label("SWEEP", s.Pin(c1, "1"));
        s.Label("SWEEP", s.Pin(c7, "+"));
        s.Wire(s.Pin(c7, "-"), s.Pin(depth, "1"));
        s.Wire(s.Pin(depth, "W"), s.Pin(r6, "1"));
        s.Wire(s.Pin(r6, "2"), At(76, 44));
        s.Label("LFO", At(76, 44));
        s.Wire(s.Pin(bias, "W"), s.Pin(r7, "1"));
        s.Label("LFO", s.Pin(r7, "2"));

        foreach (var (id, pin) in new[] { (r8, "1"), (r10, "1"), (r14, "1"), (r17, "1"), (r3, "1"), (r1, "1"), (bias, "1") }) s.Rail("+9V", s.Pin(id, pin));
        foreach (var (id, pin) in new[] { (v1, "-"), (r9, "2"), (r11, "2"), (r15, "2"), (r18, "2"), (r16, "2"), (r4, "2"), (c2, "-"), (r2, "2"), (r5, "2"), (rate, "3"), (depth, "3"), (bias, "3") })
        {
            s.Ground(s.Pin(id, pin));
        }
        return s.Done();
    }

    internal static Point At(long x, long y) => new(x * Units.SchematicGrid, y * Units.SchematicGrid);

    /// <summary>Draws a schematic through the same edits the editor uses.</summary>
    internal sealed class Sketch(string name)
    {
        private readonly History _history = new(Project.Empty with { Name = name });

        public ComponentId Place(Part part, string designator, long x, long y, string value, Rotation rotation = Rotation.R0)
        {
            var id = ComponentId.New();
            _history.Do(SchematicEdits.AddComponent(part, new Transform(At(x, y), rotation), id));
            _history.Do(SchematicEdits.SetDesignator(id, designator));
            _history.Do(SchematicEdits.SetValue(id, value));
            return id;
        }

        /// <summary>A two-pin part standing up, with <paramref name="topPin"/> at the top.</summary>
        public ComponentId Vertical(Part part, string designator, long x, long y, string value, string topPin) =>
            Oriented(part, designator, x, y, value, topPin, (a, b) => a.Y < b.Y && a.X == b.X);

        /// <summary>A two-pin part lying down, with <paramref name="leftPin"/> at the left.</summary>
        public ComponentId Horizontal(Part part, string designator, long x, long y, string value, string leftPin) =>
            Oriented(part, designator, x, y, value, leftPin, (a, b) => a.X < b.X && a.Y == b.Y);

        private ComponentId Oriented(Part part, string designator, long x, long y, string value, string firstPin, Func<Point, Point, bool> fits)
        {
            foreach (var rotation in new[] { Rotation.R0, Rotation.R90, Rotation.R180, Rotation.R270 })
            {
                var id = Place(part, designator, x, y, value, rotation);
                var other = part.Symbol.Pins.First(p => p.Name != firstPin).Name;
                if (fits(Pin(id, firstPin), Pin(id, other))) return id;
                _history.Undo();
                _history.Undo();
                _history.Undo();
            }
            throw new InvalidOperationException($"{part.Name} has no orientation with {firstPin} first");
        }

        /// <summary>The end of a pin, by its name (B, +, 1, ...).</summary>
        public Point Pin(ComponentId id, string pinName)
        {
            var project = _history.Current;
            var component = project.Schematic.Find(id)!;
            var number = project.FindPart(component.PartId)!.Symbol.Pins.Single(p => p.Name == pinName).Number;
            return SchematicGeometry.PinEnds(project, component).Single(e => e.Pin == number).At;
        }

        /// <summary>A wire through the points, one segment each (every point is a segment end, so things there join).</summary>
        public void Wire(params Point[] points)
        {
            for (var i = 1; i < points.Length; ++i)
            {
                var (a, b) = (points[i - 1], points[i]);
                if (a.X != b.X && a.Y != b.Y) throw new InvalidOperationException($"wire {a} to {b} is not straight");
                _history.Do(SchematicEdits.AddWire(a, b, ElementId.New()));
            }
        }

        public void Property(ComponentId id, string name, string value) => _history.Do(SchematicEdits.SetProperty(id, name, value));

        public void Ground(Point at) => _history.Do(SchematicEdits.AddPort("GND", at, PowerStyle.Ground, ElementId.New()));

        public void Rail(string net, Point at) => _history.Do(SchematicEdits.AddPort(net, at, PowerStyle.Rail, ElementId.New()));

        public void Label(string net, Point at) => _history.Do(SchematicEdits.AddLabel(net, at, Rotation.R0, ElementId.New()));

        public Project Done() => _history.Current;
    }
}
