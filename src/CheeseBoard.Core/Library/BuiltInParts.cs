using System.Collections.Immutable;
using System.Globalization;
using CheeseBoard.Core.Values;
using static CheeseBoard.Core.Library.SymbolBuilder;

namespace CheeseBoard.Core.Library;

/// <summary>
/// The parts that ship with CheeseBoard, generated in code. Pin numbers follow KiCad conventions so that they map onto
/// footprint pads (M3) and SPICE model nodes (M2). Drawing units are 100 mil (<see cref="SymbolBuilder"/>).
/// </summary>
public static class BuiltInParts
{
    /// <summary>The id prefix of built-in parts.</summary>
    public const string Prefix = "cb:";

    /// <summary>Every built-in part, in library order.</summary>
    public static ImmutableArray<Part> All { get; } =
    [
        Resistor(), Potentiometer(), Capacitor(), ElectrolyticCapacitor(), Inductor(), Transformer(),
        Diode(DiodeKind.Rectifier), Diode(DiodeKind.Zener), Diode(DiodeKind.Led),
        Bjt(pnp: false), Bjt(pnp: true), Jfet(pChannel: false), Jfet(pChannel: true), Mosfet(),
        OpAmp(), DualOpAmp(), Triode(), Pentode(),
        VoltageSource(), Battery(), SignalSource(), Switch(), SwitchSpdt(), Jack(), Speaker(),
    ];

    /// <summary>A built-in part by id, or null.</summary>
    public static Part? Find(string id)
    {
        foreach (var part in All)
        {
            if (part.Id == id) return part;
        }
        return null;
    }

    public static Part Resistor() => new(
        Prefix + "resistor", "Resistor", "Passives", "R",
        new SymbolBuilder()
            .Pin("1", "1", 0, -2, 0, 1, 0.8).Pin("2", "2", 0, 2, 0, -1, 0.8)
            .Rect(-0.4, -1.2, 0.4, 1.2)
            .Build(-0.4, -1.2, 0.4, 1.2),
        Unit.Ohm, "10k")
    { Spice = new(SpiceKind.Resistor, ["1", "2"]), Keywords = ["resistor", "R"] };

    /// <summary>A potentiometer: track 1–3, wiper 2 (at 1 the resistance from the wiper to 1 is zero).</summary>
    public static Part Potentiometer() => new(
        Prefix + "potentiometer", "Potentiometer", "Passives", "RV",
        new SymbolBuilder()
            .Pin("1", "1", 0, -2, 0, 1, 0.8).Pin("2", "W", 2, 0, -1, 0, 1).Pin("3", "3", 0, 2, 0, -1, 0.8)
            .Rect(-0.4, -1.2, 0.4, 1.2)
            .Arrow(1, 0, 0.42, 0)
            .Build(-0.4, -1.2, 1, 1.2),
        Unit.Ohm, "100k")
    { Spice = new(SpiceKind.Potentiometer, ["1", "W", "3"]), Keywords = ["potentiometer", "pot", "trimmer", "volume"] };

    public static Part Capacitor() => new(
        Prefix + "capacitor", "Capacitor", "Passives", "C",
        new SymbolBuilder()
            .Pin("1", "1", 0, -2, 0, 1, 1.8).Pin("2", "2", 0, 2, 0, -1, 1.8)
            .Line(-0.8, -0.2, 0.8, -0.2, Thick).Line(-0.8, 0.2, 0.8, 0.2, Thick)
            .Build(-0.8, -0.3, 0.8, 0.3),
        Unit.Farad, "100n")
    { Spice = new(SpiceKind.Capacitor, ["1", "2"]), Keywords = ["capacitor", "film", "ceramic"] };

    /// <summary>An electrolytic capacitor: pin 1 is +.</summary>
    public static Part ElectrolyticCapacitor() => new(
        Prefix + "capacitor-polarized", "Electrolytic capacitor", "Passives", "C",
        new SymbolBuilder()
            .Pin("1", "+", 0, -2, 0, 1, 1.75).Pin("2", "-", 0, 2, 0, -1, 1.85)
            .Line(-0.8, -0.25, 0.8, -0.25, 0.12)
            .Rect(-0.8, 0.15, 0.8, 0.35, Fill.Solid)
            .Line(-0.8, -0.65, -0.4, -0.65).Line(-0.6, -0.85, -0.6, -0.45)
            .Build(-0.8, -0.9, 0.8, 0.35),
        Unit.Farad, "10u")
    { Spice = new(SpiceKind.Capacitor, ["+", "-"]), Keywords = ["capacitor", "electrolytic", "polarized"] };

    public static Part Inductor()
    {
        var b = new SymbolBuilder().Pin("1", "1", 0, -2, 0, 1, 0.8).Pin("2", "2", 0, 2, 0, -1, 0.8);
        for (var i = 0; i < 4; ++i)
        {
            b.Arc(0, -0.9 + i * 0.6, 0.3, -90, 180);
        }
        return new(Prefix + "inductor", "Inductor", "Passives", "L", b.Build(-0.1, -1.2, 0.4, 1.2), Unit.Henry, "10m")
        { Spice = new(SpiceKind.Inductor, ["1", "2"]), Keywords = ["inductor", "coil", "choke"] };
    }

    /// <summary>A transformer: primary 1–2 on the left, secondary 3–4 on the right; dots at 1 and 3.</summary>
    public static Part Transformer()
    {
        var b = new SymbolBuilder()
            .Pin("1", "1", -2, -1.5, 1, 0, 1.4).Pin("2", "2", -2, 1.5, 1, 0, 1.4)
            .Pin("3", "3", 2, -1.5, -1, 0, 1.4).Pin("4", "4", 2, 1.5, -1, 0, 1.4)
            .Line(-0.6, -1.5, -0.6, -1.2).Line(-0.6, 1.2, -0.6, 1.5)
            .Line(0.6, -1.5, 0.6, -1.2).Line(0.6, 1.2, 0.6, 1.5)
            .Line(-0.1, -1.4, -0.1, 1.4).Line(0.1, -1.4, 0.1, 1.4)
            .Circle(-0.95, -1.1, 0.08, Fill.Solid).Circle(0.95, -1.1, 0.08, Fill.Solid);
        for (var i = 0; i < 4; ++i)
        {
            b.Arc(-0.6, -0.9 + i * 0.6, 0.3, -90, 180);
            b.Arc(0.6, -0.9 + i * 0.6, 0.3, 90, 180);
        }
        return new(Prefix + "transformer", "Transformer", "Magnetics", "T", b.Build(-1, -1.5, 1, 1.5), Unit.None, "")
        { Spice = new(SpiceKind.Transformer, ["1", "2", "3", "4"]), Keywords = ["transformer", "output transformer", "OT"], Description = "Primary 1–2, secondary 3–4" };
    }

    /// <summary>The kind of a diode.</summary>
    public enum DiodeKind
    {
        Rectifier,
        Zener,
        Led,
    }

    /// <summary>A diode, horizontal: anode (2) left, cathode (1) right, like KiCad's D.</summary>
    public static Part Diode(DiodeKind kind)
    {
        var b = new SymbolBuilder()
            .Pin("1", "K", 2, 0, -1, 0, 1.5).Pin("2", "A", -2, 0, 1, 0, 1.5)
            .Polygon(Fill.None, (-0.5, -0.5), (-0.5, 0.5), (0.5, 0))
            .Line(0.5, -0.5, 0.5, 0.5);
        var (top, id, name, value) = (-0.5, "diode", "Diode", "1N4148");
        switch (kind)
        {
            case DiodeKind.Zener:
                b.Line(0.5, -0.5, 0.3, -0.62).Line(0.5, 0.5, 0.7, 0.62);
                (id, name, value) = ("diode-zener", "Zener diode", "5V1");
                break;
            case DiodeKind.Led:
                foreach (var dx in (ReadOnlySpan<double>)[-0.25, 0.2])
                {
                    b.Line(dx, -0.65, dx + 0.45, -1.15).Arrow(dx, -0.65, dx + 0.45, -1.15, 1, 0.22);
                }
                (top, id, name, value) = (-1.2, "led", "LED", "red");
                break;
        }
        return new(Prefix + id, name, kind == DiodeKind.Led ? "Optoelectronics" : "Semiconductors", "D", b.Build(-0.5, top, 0.7, 0.5), Unit.None, value)
        { Spice = new(SpiceKind.Diode, ["A", "K"]), Keywords = kind == DiodeKind.Led ? ["led", "light"] : ["diode", name.ToLowerInvariant()] };
    }

    /// <summary>
    /// A bipolar transistor; <paramref name="pinout"/> lists the leads in pad order, like EBC (2N3904) or CBE (BC549).
    /// </summary>
    public static Part Bjt(bool pnp, string pinout = "EBC")
    {
        pinout = NormalizePinout(pinout, "EBC");
        var b = new SymbolBuilder()
            .Pin(PinNumber(pinout, 'B'), "B", -2, 0, 1, 0, 1.7)
            .Pin(PinNumber(pinout, 'C'), "C", 1, -2, 0, 1, 1)
            .Pin(PinNumber(pinout, 'E'), "E", 1, 2, 0, -1, 1)
            .Circle(0.35, 0, 1.2)
            .Line(-0.3, -0.7, -0.3, 0.7, Thick)
            .Line(-0.3, -0.3, 1, -1).Line(-0.3, 0.3, 1, 1);
        if (pnp) b.Arrow(1, 1, -0.3, 0.3, 0.62, 0.32);
        else b.Arrow(-0.3, 0.3, 1, 1, 0.85, 0.32);
        var kind = pnp ? "pnp" : "npn";
        return new($"{Prefix}{kind}:{pinout}", $"{kind.ToUpperInvariant()} transistor", "Semiconductors", "Q",
            b.Build(-0.85, -1.2, 1.55, 1.2), Unit.None, pnp ? "2N3906" : "2N3904")
        { Spice = new(SpiceKind.Bjt, ["C", "B", "E"]) { Polarity = pnp ? "PNP" : "NPN" }, Keywords = ["transistor", "bjt", kind], Description = $"Leads in pad order {string.Join('-', pinout.ToCharArray())}" };
    }

    /// <summary>A JFET; <paramref name="pinout"/> lists the leads in pad order, like DSG (J201, 2N5457).</summary>
    public static Part Jfet(bool pChannel, string pinout = "DSG")
    {
        pinout = NormalizePinout(pinout, "DSG");
        var b = new SymbolBuilder()
            .Pin(PinNumber(pinout, 'G'), "G", -2, 0.5, 1, 0, 1.7)
            .Pin(PinNumber(pinout, 'D'), "D", 1, -2, 0, 1, 1.5)
            .Pin(PinNumber(pinout, 'S'), "S", 1, 2, 0, -1, 1.5)
            .Circle(0.35, 0, 1.2)
            .Line(-0.1, -0.7, -0.1, 0.7, Thick)
            .Line(-0.1, -0.5, 1, -0.5)
            .Line(-0.1, 0.5, 1, 0.5)
            .Line(-0.3, 0.5, -0.1, 0.5);
        if (pChannel) b.Arrow(-0.1, 0.5, -0.6, 0.5, 1, 0.3);
        else b.Arrow(-0.6, 0.5, -0.1, 0.5, 1, 0.3);
        var kind = pChannel ? "pjfet" : "njfet";
        return new($"{Prefix}{kind}:{pinout}", $"{(pChannel ? "P" : "N")}-channel JFET", "Semiconductors", "Q",
            b.Build(-0.85, -1.2, 1.55, 1.2), Unit.None, pChannel ? "J175" : "J201")
        { Spice = new(SpiceKind.Jfet, ["D", "G", "S"]) { Polarity = pChannel ? "PJF" : "NJF" }, Keywords = ["jfet", "fet", "transistor", kind], Description = $"Leads in pad order {string.Join('-', pinout.ToCharArray())}" };
    }

    /// <summary>An N-channel enhancement MOSFET; <paramref name="pinout"/> in pad order, like SGD (2N7000).</summary>
    public static Part Mosfet(string pinout = "SGD")
    {
        pinout = NormalizePinout(pinout, "GDS");
        var b = new SymbolBuilder()
            .Pin(PinNumber(pinout, 'G'), "G", -2, 0.5, 1, 0, 1.5)
            .Pin(PinNumber(pinout, 'D'), "D", 1, -2, 0, 1, 1.5)
            .Pin(PinNumber(pinout, 'S'), "S", 1, 2, 0, -1, 1.5)
            .Circle(0.35, 0, 1.2)
            .Line(-0.5, -0.6, -0.5, 0.6)
            .Line(-0.25, -0.7, -0.25, -0.3, 0.12).Line(-0.25, -0.15, -0.25, 0.15, 0.12).Line(-0.25, 0.3, -0.25, 0.7, 0.12)
            .Line(-0.25, -0.5, 1, -0.5).Line(-0.25, 0.5, 1, 0.5).Line(-0.25, 0, 0.5, 0).Line(0.5, 0, 0.5, 0.5)
            .Arrow(0.45, 0, -0.2, 0, 1, 0.3);
        return new($"{Prefix}nmos:{pinout}", "N-channel MOSFET", "Semiconductors", "Q", b.Build(-0.85, -1.2, 1.55, 1.2), Unit.None, "2N7000")
        { Spice = new(SpiceKind.Mosfet, ["D", "G", "S"]) { Polarity = "NMOS" }, Keywords = ["mosfet", "fet", "transistor", "nmos"], Description = $"Leads in pad order {string.Join('-', pinout.ToCharArray())}" };
    }

    /// <summary>A single op-amp with the 8-pin pinout (TL071, NE5534 style).</summary>
    public static Part OpAmp() => new(
        Prefix + "opamp", "Op-amp", "ICs", "U",
        new SymbolBuilder()
            .Pin("3", "+", -3, -1, 1, 0, 1, PinType.Input)
            .Pin("2", "-", -3, 1, 1, 0, 1, PinType.Input)
            .Pin("6", "OUT", 3, 0, -1, 0, 1, PinType.Output)
            .Pin("7", "V+", 0, -2, 0, 1, 1, PinType.PowerIn)
            .Pin("4", "V-", 0, 2, 0, -1, 1, PinType.PowerIn)
            .Polygon(Fill.Background, (-2, -2), (-2, 2), (2, 0))
            .Text(-1.55, -1, "+").Text(-1.55, 1, "−")
            .Build(-2, -2, 2, 2, showPinNumbers: true),
        Unit.None, "TL071")
    { Spice = new(SpiceKind.Subcircuit, ["+", "-", "OUT", "V+", "V-"]), Keywords = ["opamp", "op-amp", "operational amplifier"] };

    /// <summary>A dual op-amp as one box (TL072, LM358 pinout).</summary>
    public static Part DualOpAmp() => IcBox(Prefix + "opamp-dual", "Dual op-amp", "U", "TL072",
    [
        new("3", "+INA", Side.Left, PinType.Input), new("2", "-INA", Side.Left, PinType.Input),
        new("5", "+INB", Side.Left, PinType.Input), new("6", "-INB", Side.Left, PinType.Input),
        new("1", "OUTA", Side.Right, PinType.Output), new("7", "OUTB", Side.Right, PinType.Output),
        new("8", "V+", Side.Top, PinType.PowerIn), new("4", "V-", Side.Bottom, PinType.PowerIn),
    ]) with
    { Spice = new(SpiceKind.Subcircuit, ["+INA", "-INA", "OUTA", "V+", "V-"]) { MoreUnits = [["+INB", "-INB", "OUTB", "V+", "V-"]] }, Keywords = ["opamp", "op-amp", "dual", "TL072"] };

    /// <summary>A triode (one section of a 12AX7: plate 1, grid 2, cathode 3). Heaters are not drawn.</summary>
    public static Part Triode() => new(
        Prefix + "triode", "Triode", "Tubes", "V",
        new SymbolBuilder()
            .Pin("1", "P", 0, -2.5, 0, 1, 1.9)
            .Pin("2", "G", -2.5, 0, 1, 0, 2)
            .Pin("3", "K", 0, 2.5, 0, -1, 1.7)
            .Circle(0, 0, 1.3)
            .Line(-0.5, -0.6, 0.5, -0.6, 0.1)
            .Line(-0.5, 0, -0.3, 0).Line(-0.1, 0, 0.1, 0).Line(0.3, 0, 0.5, 0)
            .Polyline(Fill.None, (-0.5, 0.55), (-0.5, 0.8), (0.5, 0.8))
            .Build(-1.3, -1.3, 1.3, 1.3),
        Unit.None, "12AX7")
    { Spice = new(SpiceKind.Subcircuit, ["P", "G", "K"]), Keywords = ["tube", "valve", "triode", "12AX7", "ECC83"], Description = "One section; pins of 12AX7 section A" };

    /// <summary>A power pentode with the EL84 pinout (G1 2, K and G3 3, P 7, G2 9). Heaters are not drawn.</summary>
    public static Part Pentode() => new(
        Prefix + "pentode", "Pentode", "Tubes", "V",
        new SymbolBuilder()
            .Pin("7", "P", 0, -2.5, 0, 1, 1.5)
            .Pin("9", "G2", 2.5, -0.5, -1, 0, 1.8)
            .Pin("2", "G1", -2.5, 0, 1, 0, 1.8)
            .Pin("3", "K", 0, 2.5, 0, -1, 1.5)
            .Circle(0, 0, 1.6)
            .Line(-0.7, -1, 0.7, -1, 0.1)
            .Line(-0.7, -0.5, -0.45, -0.5).Line(-0.2, -0.5, 0.05, -0.5).Line(0.3, -0.5, 0.7, -0.5)
            .Line(-0.7, 0, -0.45, 0).Line(-0.2, 0, 0.05, 0).Line(0.3, 0, 0.55, 0)
            .Line(-0.7, 0.5, -0.45, 0.5).Line(-0.2, 0.5, 0.05, 0.5).Line(0.3, 0.5, 0.7, 0.5)
            .Line(0.7, 0.5, 0.7, 1)
            .Line(-0.7, 1, 0.7, 1)
            .Build(-1.6, -1.6, 1.6, 1.6),
        Unit.None, "EL84")
    { Spice = new(SpiceKind.Subcircuit, ["P", "G2", "G1", "K"]), Keywords = ["tube", "valve", "pentode", "EL84", "6BQ5"], Description = "Suppressor grid tied to the cathode" };

    /// <summary>A DC voltage source or battery: 1 is +.</summary>
    public static Part Battery() => new(
        Prefix + "battery", "Battery", "Sources", "BT",
        new SymbolBuilder()
            .Pin("1", "+", 0, -2, 0, 1, 1.8).Pin("2", "-", 0, 2, 0, -1, 1.8)
            .Line(-0.8, -0.2, 0.8, -0.2).Line(-0.4, 0.2, 0.4, 0.2, 0.22)
            .Line(-0.8, -0.65, -0.4, -0.65).Line(-0.6, -0.85, -0.6, -0.45)
            .Build(-0.8, -0.9, 0.8, 0.3),
        Unit.Volt, "9V")
    { Spice = new(SpiceKind.VoltageSource, ["+", "-"]), Keywords = ["battery", "supply", "dc", "voltage source"] };

    /// <summary>An ideal DC voltage source: 1 is +. For a supply that is everywhere, a supply port (+9V) is simpler.</summary>
    public static Part VoltageSource() => new(
        Prefix + "vsource", "Voltage source (DC)", "Sources", "V",
        new SymbolBuilder()
            .Pin("1", "+", 0, -2, 0, 1, 1).Pin("2", "-", 0, 2, 0, -1, 1)
            .Circle(0, 0, 1)
            .Line(-0.25, -0.45, 0.25, -0.45).Line(0, -0.7, 0, -0.2)
            .Line(-0.25, 0.45, 0.25, 0.45)
            .Build(-1, -1, 1, 1),
        Unit.Volt, "9V")
    { Spice = new(SpiceKind.VoltageSource, ["+", "-"]), Keywords = ["voltage source", "dc", "supply", "power"] };

    /// <summary>A signal source for simulation (a sine by default): 1 is +.</summary>
    public static Part SignalSource()
    {
        var b = new SymbolBuilder().Pin("1", "+", 0, -2, 0, 1, 1).Pin("2", "-", 0, 2, 0, -1, 1).Circle(0, 0, 1);
        b.Arc(-0.25, 0, 0.25, 180, 180).Arc(0.25, 0, 0.25, 180, -180);
        return new(Prefix + "signal", "Signal source", "Sources", "V", b.Build(-1, -1, 1, 1), Unit.None, "sine 100mV 1kHz")
        { Spice = new(SpiceKind.SignalSource, ["+", "-"]), Keywords = ["signal", "generator", "sine", "input", "ac"] };
    }

    public static Part Switch() => new(
        Prefix + "switch", "Switch (SPST)", "Switches", "SW",
        new SymbolBuilder()
            .Pin("1", "1", -2, 0, 1, 0, 1.2).Pin("2", "2", 2, 0, -1, 0, 1.2)
            .Circle(-0.65, 0, 0.15).Circle(0.65, 0, 0.15)
            .Line(-0.55, -0.08, 0.6, -0.6)
            .Build(-0.8, -0.7, 0.8, 0.2),
        Unit.None, "")
    { Spice = new(SpiceKind.Switch, ["1", "2"]), Keywords = ["switch", "spst", "toggle"] };

    /// <summary>A changeover switch: common 2, throws 1 and 3.</summary>
    public static Part SwitchSpdt() => new(
        Prefix + "switch-spdt", "Switch (SPDT)", "Switches", "SW",
        new SymbolBuilder()
            .Pin("2", "C", -2, 0, 1, 0, 1.2).Pin("1", "1", 2, -1, -1, 0, 1.2).Pin("3", "3", 2, 1, -1, 0, 1.2)
            .Circle(-0.65, 0, 0.15).Circle(0.65, -1, 0.15).Circle(0.65, 1, 0.15)
            .Line(-0.55, -0.08, 0.6, -0.85)
            .Build(-0.8, -1.2, 0.8, 1.2),
        Unit.None, "")
    { Spice = new(SpiceKind.Switch, ["C", "1", "3"]), Keywords = ["switch", "spdt", "toggle", "changeover"] };

    /// <summary>A mono jack: tip 1, sleeve 2.</summary>
    public static Part Jack() => new(
        Prefix + "jack", "Jack (mono)", "Connectors", "J",
        new SymbolBuilder()
            .Pin("1", "T", 2, -0.5, -1, 0, 1).Pin("2", "S", 2, 0.5, -1, 0, 1)
            .Rect(-1, -0.3, -0.6, 0.3, Fill.Solid)
            .Polyline(Fill.None, (1, -0.5), (0.2, -0.5), (0, -0.25), (-0.2, -0.5))
            .Line(-0.6, 0.5, 1, 0.5)
            .Build(-1, -0.8, 1, 0.8),
        Unit.None, "")
    { Keywords = ["jack", "input", "output", "connector", "audio"] };

    public static Part Speaker() => new(
        Prefix + "speaker", "Speaker", "Connectors", "LS",
        new SymbolBuilder()
            .Pin("1", "1", -2, -0.5, 1, 0, 1.4).Pin("2", "2", -2, 0.5, 1, 0, 1.4)
            .Rect(-0.6, -0.6, -0.2, 0.6)
            .Polygon(Fill.None, (-0.2, -0.6), (0.4, -1.1), (0.4, 1.1), (-0.2, 0.6))
            .Build(-0.6, -1.1, 0.4, 1.1),
        Unit.Ohm, "8R")
    { Spice = new(SpiceKind.Resistor, ["1", "2"]), Keywords = ["speaker", "loudspeaker", "output"] };

    /// <summary>The side of an IC box a pin is on.</summary>
    public enum Side
    {
        Left,
        Right,
        Top,
        Bottom,
    }

    /// <summary>A pin of an IC box.</summary>
    public sealed record BoxPin(string Number, string Name, Side Side, PinType Type = PinType.Passive);

    /// <summary>A rectangular IC symbol with pins on its sides, sized to fit the pin names.</summary>
    public static Part IcBox(string id, string name, string prefix, string value, IReadOnlyList<BoxPin> pins, string category = "ICs")
    {
        var left = pins.Where(p => p.Side == Side.Left).ToList();
        var right = pins.Where(p => p.Side == Side.Right).ToList();
        var top = pins.Where(p => p.Side == Side.Top).ToList();
        var bottom = pins.Where(p => p.Side == Side.Bottom).ToList();
        var rows = Math.Max(1, Math.Max(left.Count, right.Count));
        var cols = Math.Max(top.Count, bottom.Count);
        static int MaxLength(List<BoxPin> list) => list.Count == 0 ? 0 : list.Max(p => p.Name.Length);
        var width = Math.Max(Math.Max(3, 2 * cols), (int)Math.Ceiling((MaxLength(left) + MaxLength(right)) * 0.4 + 1.2));
        if (cols > 0 && (width - 2 * (cols - 1)) % 2 != 0) ++width;
        var yStart = top.Count > 0 ? 2 : 1;
        var height = yStart + rows - 1 + (bottom.Count > 0 ? 2 : 1);

        var b = new SymbolBuilder();
        for (var i = 0; i < left.Count; ++i)
        {
            b.Pin(left[i].Number, left[i].Name, -1, yStart + i, 1, 0, 1, left[i].Type, left[i].Name.Length > 0);
        }
        for (var i = 0; i < right.Count; ++i)
        {
            b.Pin(right[i].Number, right[i].Name, width + 1, yStart + i, -1, 0, 1, right[i].Type, right[i].Name.Length > 0);
        }
        void Row(List<BoxPin> row, int y, int dy)
        {
            var x0 = (width - 2 * (row.Count - 1)) / 2;
            for (var i = 0; i < row.Count; ++i)
            {
                b.Pin(row[i].Number, row[i].Name, x0 + 2 * i, y, 0, dy, 1, row[i].Type, row[i].Name.Length > 0);
            }
        }
        Row(top, -1, 1);
        Row(bottom, height + 1, -1);
        b.Rect(0, 0, width, height, Fill.Background);
        return new(id, name, category, prefix, b.Build(0, 0, width, height, showPinNumbers: true), Unit.None, value);
    }

    private static string NormalizePinout(string pinout, string leads)
    {
        var p = pinout.ToUpperInvariant();
        return p.Length == 3 && p.Distinct().Count() == 3 && p.All(leads.Contains) ? p : leads;
    }

    private static string PinNumber(string pinout, char lead) =>
        (pinout.IndexOf(lead, StringComparison.Ordinal) + 1).ToString(CultureInfo.InvariantCulture);
}
