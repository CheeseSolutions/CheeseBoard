using System.Collections.Concurrent;
using System.Collections.Immutable;
using System.Globalization;
using CheeseBoard.Core.Values;
using static CheeseBoard.Core.Library.SymbolBuilder;

namespace CheeseBoard.Core.Library;

/// <summary>The parts a person operates (<see cref="InputDevice"/>). Their symbols can be drawn in any position.</summary>
public static partial class BuiltInParts
{
    /// <summary>The rotary switches there are: one 12-way wafer, split between its poles.</summary>
    private static (int Poles, int Throws)[] RotarySizes => [(1, 12), (2, 6), (3, 4), (4, 3)];

    private static readonly ConcurrentDictionary<(string Id, int Position), Symbol?> Positioned = new();

    /// <summary>
    /// An input device's artwork set to a position: the wiper where it is on the track, the switch's lever on its contact.
    /// Null for a part that looks the same in every position, or that is not built in.
    /// </summary>
    public static ImmutableArray<Shape>? ShapesAt(string partId, InputDevice device, double position)
    {
        // A pot's wiper moves in steps too small to see, so the cache stays small.
        position = device.Positions > 1 ? device.Snap(position) : Math.Round(Math.Clamp(position, 0, 1) * 100) / 100;
        return Positioned.GetOrAdd((partId, (int)Math.Round(position * 1000)), _ => SymbolAt(partId, position))?.Shapes;
    }

    private static Symbol? SymbolAt(string partId, double position) => partId.StartsWith(Prefix, StringComparison.Ordinal) ? partId[Prefix.Length..] switch
    {
        "potentiometer" => PotSymbol(1, position, trimmer: false),
        "potentiometer-dual" => PotSymbol(2, position, trimmer: false),
        "trimmer" => PotSymbol(1, position, trimmer: true),
        "switch" => SwitchSymbol(position),
        "switch-spdt" => ChangeoverSymbol(1, position),
        "switch-dpdt" => ChangeoverSymbol(2, position),
        "switch-3pdt" => ChangeoverSymbol(3, position),
        "button" => ButtonSymbol(normallyClosed: false, position),
        "button-nc" => ButtonSymbol(normallyClosed: true, position),
        var id when RotarySizes.Where(r => id == RotaryId(r.Poles, r.Throws)).ToList() is [var size] => RotarySymbol(size.Poles, size.Throws, position),
        _ => null,
    } : null;

    /// <summary>A potentiometer: track 1–3, wiper 2 (at 0 the wiper is at pin 1).</summary>
    public static Part Potentiometer() => new(
        Prefix + "potentiometer", "Potentiometer", "Passives", "RV", PotSymbol(1, 0.5, trimmer: false), Unit.Ohm, "100k")
    { Spice = new(SpiceKind.Potentiometer, ["1", "W", "3"]), Keywords = ["potentiometer", "pot", "volume", "knob"], Description = "The value's letter is its taper: A100k log, B100k linear, C100k reverse log" };

    /// <summary>Two potentiometers on one shaft: tracks 1–3 and 4–6, wipers 2 and 5.</summary>
    public static Part DualPotentiometer() => new(
        Prefix + "potentiometer-dual", "Potentiometer (dual)", "Passives", "RV", PotSymbol(2, 0.5, trimmer: false), Unit.Ohm, "100k")
    {
        Spice = new(SpiceKind.Potentiometer, ["1", "W", "3"]) { MoreUnits = [["4", "W2", "6"]] },
        Keywords = ["potentiometer", "pot", "dual", "gang", "stereo"],
        Description = "Two tracks on one shaft; the value is each one's",
    };

    /// <summary>A trimmer, set once with a screwdriver: pins like a potentiometer's.</summary>
    public static Part Trimmer() => new(
        Prefix + "trimmer", "Trimmer", "Passives", "RV", PotSymbol(1, 0.5, trimmer: true), Unit.Ohm, "10k")
    { Spice = new(SpiceKind.Potentiometer, ["1", "W", "3"]), Keywords = ["trimmer", "trimpot", "preset", "potentiometer"] };

    private static Symbol PotSymbol(int gangs, double position, bool trimmer)
    {
        var b = new SymbolBuilder();
        // The wiper slides along the track: pin 1 at 0, pin 3 at 1.
        var at = 2.1 * (position - 0.5);
        for (var i = 0; i < gangs; ++i)
        {
            // A dual's tracks stand side by side, their wipers on the outside.
            var x = gangs == 1 ? 0 : i == 0 ? -1 : 1;
            var side = gangs == 2 && i == 0 ? -1 : 1;
            var (first, wiper, last) = (Pin(3 * i + 1), Pin(3 * i + 2), Pin(3 * i + 3));
            b.Pin(first, first, x, -2, 0, 1, 0.8).Pin(wiper, i == 0 ? "W" : "W2", x + 2 * side, 0, -side, 0, 1).Pin(last, last, x, 2, 0, -1, 0.8)
                .Rect(x - 0.4, -1.2, x + 0.4, 1.2);
            var from = x + side;
            if (Math.Abs(at) > 0.01) b.Line(from, 0, from, at);
            if (trimmer) b.Line(from, at, x + 0.45 * side, at).Line(x + 0.45 * side, at - 0.35, x + 0.45 * side, at + 0.35, 0.12);
            else b.Arrow(from, at, x + 0.42 * side, at);
        }
        if (gangs == 2)
        {
            for (var x = -0.5; x < 0.5; x += 0.4) b.Line(x, at, x + 0.2, at);
            return b.Build(-2, -1.2, 2, 1.2);
        }
        return b.Build(-0.4, -1.2, 1, 1.2);
    }

    public static Part Switch() => new(Prefix + "switch", "Switch (SPST)", "Switches", "SW", SwitchSymbol(0))
    { Spice = new(SpiceKind.Switch, ["1", "2"]), Keywords = ["switch", "spst", "toggle"] };

    private static Symbol SwitchSymbol(double position) => new SymbolBuilder()
        .Pin("1", "1", -2, 0, 1, 0, 1.2).Pin("2", "2", 2, 0, -1, 0, 1.2)
        .Circle(-0.65, 0, 0.15).Circle(0.65, 0, 0.15)
        .Line(-0.55, -0.08, 0.6, position >= 0.5 ? -0.14 : -0.6)
        .Build(-0.8, -0.7, 0.8, 0.2);

    /// <summary>A changeover switch: common 2, throws 1 and 3.</summary>
    public static Part SwitchSpdt() => new(Prefix + "switch-spdt", "Switch (SPDT)", "Switches", "SW", ChangeoverSymbol(1, 0))
    { Spice = new(SpiceKind.Switch, ["C", "1", "3"]), Keywords = ["switch", "spdt", "toggle", "changeover"] };

    /// <summary>Two changeover switches on one lever: commons 2 and 5.</summary>
    public static Part SwitchDpdt() => new(Prefix + "switch-dpdt", "Switch (DPDT)", "Switches", "SW", ChangeoverSymbol(2, 0))
    { Spice = Poles(2), Keywords = ["switch", "dpdt", "toggle", "changeover", "foot switch"], Description = "Two poles: 2 to 1 or 3, 5 to 4 or 6" };

    /// <summary>The three changeover switches of a pedal's foot switch: commons 2, 5 and 8.</summary>
    public static Part FootSwitch() => new(Prefix + "switch-3pdt", "Foot switch (3PDT)", "Switches", "SW", ChangeoverSymbol(3, 0))
    { Spice = Poles(3), Keywords = ["switch", "3pdt", "foot switch", "stomp", "bypass", "changeover"], Description = "Three poles: 2 to 1 or 3, 5 to 4 or 6, 8 to 7 or 9" };

    private static SpiceModel Poles(int poles)
    {
        ImmutableArray<string> Pole(int i) => [i == 0 ? "C" : $"C{i + 1}", Pin(3 * i + 1), Pin(3 * i + 3)];
        return new(SpiceKind.Switch, Pole(0)) { MoreUnits = [.. Enumerable.Range(1, poles - 1).Select(Pole)] };
    }

    private static Symbol ChangeoverSymbol(int poles, double position)
    {
        var b = new SymbolBuilder();
        var top = -1.5 * (poles - 1);
        for (var i = 0; i < poles; ++i)
        {
            var y = top + 3 * i;
            b.Pin(Pin(3 * i + 2), i == 0 ? "C" : $"C{i + 1}", -2, y, 1, 0, 1.2).Pin(Pin(3 * i + 1), Pin(3 * i + 1), 2, y - 1, -1, 0, 1.2).Pin(Pin(3 * i + 3), Pin(3 * i + 3), 2, y + 1, -1, 0, 1.2)
                .Circle(-0.65, y, 0.15).Circle(0.65, y - 1, 0.15).Circle(0.65, y + 1, 0.15);
            if (position < 0.5) b.Line(-0.55, y - 0.08, 0.6, y - 0.85);
            else b.Line(-0.55, y + 0.08, 0.6, y + 0.85);
        }
        Link(b, 0, top, -top);
        return b.Build(-0.8, top - 1.2, 0.8, 1.2 - top, showPinNumbers: poles > 1);
    }

    // The dashed line of contacts that move together.
    private static void Link(SymbolBuilder b, double x, double from, double to)
    {
        for (var y = from; y < to - 0.1; y += 0.6) b.Line(x, y, x, Math.Min(y + 0.3, to));
    }

    private static string Pin(int number) => number.ToString(CultureInfo.InvariantCulture);

    /// <summary>A push button, closed (or open) while it is held down.</summary>
    public static Part PushButton(bool normallyClosed) => new(
        Prefix + (normallyClosed ? "button-nc" : "button"), normallyClosed ? "Push button (NC)" : "Push button (NO)", "Switches", "SW", ButtonSymbol(normallyClosed, 0))
    {
        Spice = new(SpiceKind.Switch, ["1", "2"]) { Momentary = true, NormallyClosed = normallyClosed },
        Keywords = ["push button", "button", "momentary", "tactile", "switch", normallyClosed ? "nc" : "no"],
        Description = normallyClosed ? "Momentary: open while held down" : "Momentary: closed while held down",
    };

    private static Symbol ButtonSymbol(bool normallyClosed, double position)
    {
        var pressed = position >= 0.5;
        var bar = normallyClosed ? (pressed ? 0.5 : 0.15) : pressed ? -0.15 : -0.5;
        var knob = (normallyClosed ? -0.7 : -0.95) + (pressed ? 0.35 : 0);
        return new SymbolBuilder()
            .Pin("1", "1", -2, 0, 1, 0, 1.2).Pin("2", "2", 2, 0, -1, 0, 1.2)
            .Circle(-0.65, 0, 0.15).Circle(0.65, 0, 0.15)
            .Line(-0.8, bar, 0.8, bar).Line(0, bar, 0, knob).Line(-0.3, knob, 0.3, knob, 0.12)
            .Build(-0.8, -1, 0.8, normallyClosed ? 0.5 : 0.2);
    }

    private static string RotaryId(int poles, int throws) => FormattableString.Invariant($"switch-rotary-{poles}x{throws}");

    /// <summary>A rotary switch: commons A to D, throws 1 to 12 (the first pole's first).</summary>
    public static Part RotarySwitch(int poles, int throws)
    {
        ImmutableArray<string> Pole(int i) => [Common(i), .. Enumerable.Range(1, throws).Select(t => Pin(i * throws + t))];
        return new(Prefix + RotaryId(poles, throws), $"Rotary switch ({poles}P{throws}T)", "Switches", "SW", RotarySymbol(poles, throws, 0))
        {
            Spice = new(SpiceKind.Switch, Pole(0)) { MoreUnits = [.. Enumerable.Range(1, poles - 1).Select(Pole)] },
            Keywords = ["rotary", "switch", "selector", $"{poles}p{throws}t"],
            Description = $"{(poles == 1 ? "One pole" : $"{poles} poles")}, {throws} positions",
        };
    }

    private static string Common(int pole) => ((char)('A' + pole)).ToString();

    private static Symbol RotarySymbol(int poles, int throws, double position)
    {
        var b = new SymbolBuilder();
        var rows = poles * throws + poles - 1;
        var top = -(rows - 1) / 2.0;
        var selected = (int)Math.Round(position * (throws - 1));
        var (first, last) = (0.0, 0.0);
        for (var i = 0; i < poles; ++i)
        {
            var y0 = top + i * (throws + 1);
            var middle = y0 + (throws - 1) / 2.0;
            if (i == 0) first = middle;
            last = middle;
            b.Pin(Common(i), Common(i), -3, middle, 1, 0, 1.2).Circle(-1.65, middle, 0.15);
            for (var t = 0; t < throws; ++t)
            {
                b.Pin(Pin(i * throws + t + 1), Pin(i * throws + t + 1), 3, y0 + t, -1, 0, 1.2).Circle(1.65, y0 + t, 0.15);
            }
            // From the edge of the common's circle to the edge of the selected throw's.
            var (dx, dy) = (3.3, y0 + selected - middle);
            var length = Math.Sqrt(dx * dx + dy * dy);
            var (ux, uy) = (dx / length * 0.15, dy / length * 0.15);
            b.Line(-1.65 + ux, middle + uy, 1.65 - ux, y0 + selected - uy);
        }
        Link(b, -1, first, last);
        return b.Build(-1.8, top - 0.4, 1.8, 0.4 - top, showPinNumbers: true);
    }

    /// <summary>A light-dependent resistor (a photocell): less resistance in more light.</summary>
    public static Part LightResistor() => new(
        Prefix + "ldr", "Photoresistor (LDR)", "Passives", "LDR",
        new SymbolBuilder()
            .Pin("1", "1", 0, -2, 0, 1, 0.8).Pin("2", "2", 0, 2, 0, -1, 0.8)
            .Rect(-0.4, -1.2, 0.4, 1.2)
            .Line(-1.6, -1.1, -0.75, -0.5).Arrow(-1.6, -1.1, -0.65, -0.43)
            .Line(-1.6, -0.3, -0.75, 0.3).Arrow(-1.6, -0.3, -0.65, 0.37)
            .Build(-1.6, -1.2, 0.4, 1.2),
        Unit.Ohm, "10k")
    { Spice = new(SpiceKind.LightResistor, ["1", "2"]), Keywords = ["ldr", "photocell", "light-dependent", "light", "sensor", "GL5528"], Description = "The value is its resistance at 10 lx" };

    /// <summary>An NTC thermistor: less resistance when warmer.</summary>
    public static Part Thermistor() => new(
        Prefix + "thermistor", "Thermistor (NTC)", "Passives", "TH",
        new SymbolBuilder()
            .Pin("1", "1", 0, -2, 0, 1, 0.8).Pin("2", "2", 0, 2, 0, -1, 0.8)
            .Rect(-0.4, -1.2, 0.4, 1.2)
            .Polyline(Fill.None, (-1.1, 1.0), (-0.75, 1.0), (0.75, -1.0))
            .Text(-1.1, 0.3, "-t°", 0.5)
            .Build(-1.3, -1.2, 0.75, 1.2),
        Unit.Ohm, "10k")
    { Spice = new(SpiceKind.Thermistor, ["1", "2"]), Keywords = ["thermistor", "ntc", "temperature", "sensor"], Description = "The value is its resistance at 25 °C" };
}
