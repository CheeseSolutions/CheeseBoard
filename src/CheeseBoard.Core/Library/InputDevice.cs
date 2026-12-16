using System.Collections.Immutable;
using System.Globalization;
using CheeseBoard.Core.Documents;
using CheeseBoard.Core.Values;

namespace CheeseBoard.Core.Library;

/// <summary>What a person does to an input device.</summary>
public enum InputKind
{
    /// <summary>Turned from end to end (a pot, a trimmer).</summary>
    Knob,

    /// <summary>Put in one of its positions, where it stays (a toggle, a foot switch, a rotary switch).</summary>
    Switch,

    /// <summary>Held down; it springs back (a push button).</summary>
    Button,

    /// <summary>Lit: a light-dependent resistor's light.</summary>
    Light,

    /// <summary>Warmed: a thermistor's temperature.</summary>
    Temperature,
}

/// <summary>One of the resistors an input device is made of, at a position.</summary>
/// <param name="Suffix">What tells it from the device's other resistors, appended to its SPICE name.</param>
/// <param name="PinA">A pin, by name.</param>
/// <param name="PinB">The other pin, by name.</param>
/// <param name="Ohms">Its resistance.</param>
public readonly record struct InputResistor(string Suffix, string PinA, string PinB, double Ohms);

/// <summary>
/// A part a person operates: a pot, a switch, a button, a light or temperature sensor. Its <em>position</em> runs from 0
/// to 1 whatever it is, and at each position it is a handful of resistors. The SPICE export, the simulation, the drawing
/// and the Controls panel all take it from here, so they agree.
/// </summary>
public sealed class InputDevice
{
    /// <summary>A closed contact's resistance.</summary>
    public const double Closed = 1e-3;

    /// <summary>An open contact's: never infinite, so it leaves no node floating.</summary>
    public const double Open = 1e9;

    /// <summary>The darkest and the brightest an LDR can be set to, in lux: a night with a moon, a day outside.</summary>
    private const double Dark = 0.1, Bright = 10_000;

    /// <summary>A thermistor's range in °C.</summary>
    private const double Cold = -20, Hot = 100;

    private readonly Func<double, ImmutableArray<InputResistor>> _resistors;
    private readonly Func<double, string> _readout;
    private readonly bool _numbered;

    private InputDevice(InputKind kind, int positions, double start, Func<double, ImmutableArray<InputResistor>> resistors, Func<double, string> readout,
        string? problem = null, bool numbered = false)
    {
        (Kind, Positions, Start, _resistors, _readout, Problem, _numbered) = (kind, positions, start, resistors, readout, problem, numbered);
    }

    public InputKind Kind { get; }

    /// <summary>How many positions it has; 0 if it moves smoothly.</summary>
    public int Positions { get; }

    /// <summary>The position it starts in: its <c>position</c> property, or the usual one.</summary>
    public double Start { get; }

    /// <summary>Why the <c>position</c> property was not used, or null.</summary>
    public string? Problem { get; }

    /// <summary>Whether it is off or on: a simple switch, not a changeover.</summary>
    public bool IsOnOff => Kind == InputKind.Switch && !_numbered;

    /// <summary>The resistors it is made of at a position.</summary>
    public ImmutableArray<InputResistor> At(double position) => _resistors(Snap(position));

    /// <summary>What it is set to, for people: "62 % · 14 kΩ", "On", "3", "10 lx".</summary>
    public string Readout(double position) => _readout(Snap(position));

    /// <summary>The nearest position it can be in.</summary>
    public double Snap(double position)
    {
        position = Math.Clamp(position, 0, 1);
        return Positions > 1 ? Math.Round(position * (Positions - 1), MidpointRounding.AwayFromZero) / (Positions - 1) : position;
    }

    /// <summary>Which of its <see cref="Positions"/> a position is, from 0.</summary>
    public int Index(double position) => (int)Math.Round(Snap(position) * (Positions - 1));

    /// <summary>The position <paramref name="delta"/> further on, or the next one that way if it moves in steps.</summary>
    public double Step(double position, double delta) => Positions > 1 ? Snap(position + Math.Sign(delta) / (double)(Positions - 1)) : Snap(position + delta);

    /// <summary>The position after a click: the next one, and from the last back to the first.</summary>
    public double Next(double position) => Positions > 1 ? (Index(position) + 1) % Positions / (double)(Positions - 1) : position;

    /// <summary>
    /// A position as the <c>position</c> property writes it: <c>on</c> or <c>off</c>; a throw's number (a two-way switch's
    /// second is <c>3</c>, after its pin); or a fraction. A button has none: it springs back.
    /// </summary>
    public string PositionText(double position)
    {
        position = Snap(position);
        if (IsOnOff) return position >= 0.5 ? "on" : "off";
        if (_numbered) return Positions == 2 ? (position >= 0.5 ? "3" : "1") : (Index(position) + 1).ToString(CultureInfo.InvariantCulture);
        return position.ToString("0.###", CultureInfo.InvariantCulture);
    }

    /// <summary>The input device a component is, or null if it is not one.</summary>
    public static InputDevice? Of(Project project, SchematicComponent component) =>
        project.FindPart(component.PartId) is { } part && project.SpiceOf(component) is { } spice ? Of(part, spice, component) : null;

    /// <inheritdoc cref="Of(Project, SchematicComponent)"/>
    public static InputDevice? Of(Part part, SpiceModel spice, SchematicComponent component)
    {
        component.Properties.TryGetValue("position", out var text);
        text = text?.Trim() ?? "";
        return spice.Kind switch
        {
            SpiceKind.Potentiometer => Pot(part, spice, component.Value, text),
            SpiceKind.Switch when spice.Momentary => Button(spice),
            SpiceKind.Switch when spice.Pins.Length == 2 => OnOff(spice, text),
            SpiceKind.Switch => Changeover(spice, text),
            SpiceKind.LightResistor => Ldr(part, spice, component.Value, text),
            SpiceKind.Thermistor => Thermistor(part, spice, component.Value, text),
            _ => null,
        };
    }

    private static InputDevice Pot(Part part, SpiceModel spice, string value, string text)
    {
        if (!PotValue.TryParse(value, out var pot) && !PotValue.TryParse(part.DefaultValue, out pot)) pot = new(10e3, PotTaper.Linear);
        var (start, problem) = Fraction(text, 0.5);
        var gangs = spice.MoreUnits.Insert(0, spice.Pins);
        return new(InputKind.Knob, 0, start, p =>
        {
            // The ends of the track keep a little resistance so neither half is a short.
            var min = Math.Max(pot.Ohms * 1e-4, 1e-3);
            var behind = pot.Ohms * pot.Fraction(p);
            var resistors = ImmutableArray.CreateBuilder<InputResistor>(2 * gangs.Length);
            for (var i = 0; i < gangs.Length; ++i)
            {
                var gang = i == 0 ? "" : (i + 1).ToString(CultureInfo.InvariantCulture);
                resistors.Add(new("_A" + gang, gangs[i][0], gangs[i][1], Math.Max(behind, min)));
                resistors.Add(new("_B" + gang, gangs[i][1], gangs[i][2], Math.Max(pot.Ohms - behind, min)));
            }
            return resistors.MoveToImmutable();
        }, p => $"{Percent(p)} · {ValueText.Format(pot.Ohms * pot.Fraction(p), Unit.Ohm)}", problem);
    }

    private static InputDevice OnOff(SpiceModel spice, string text) =>
        new(InputKind.Switch, 2, text is "off" or "open" or "0" ? 0 : 1,
            p => [new("", spice.Pins[0], spice.Pins[1], p >= 0.5 ? Closed : Open)],
            p => p >= 0.5 ? "On" : "Off");

    private static InputDevice Button(SpiceModel spice) =>
        new(InputKind.Button, 2, 0,
            p => [new("", spice.Pins[0], spice.Pins[1], p >= 0.5 != spice.NormallyClosed ? Closed : Open)],
            p => p >= 0.5 ? "Pressed" : "Released");

    // Each pole is its common pin and then its throws; every pole moves together.
    private static InputDevice Changeover(SpiceModel spice, string text)
    {
        var poles = spice.MoreUnits.Insert(0, spice.Pins);
        var throws = spice.Pins.Length - 1;
        var (start, problem) = (0, (string?)null);
        if (throws == 2) start = text is "2" or "3" ? 1 : 0;
        else if (int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var number) && number >= 1 && number <= throws) start = number - 1;
        else if (text.Length > 0) problem = $"position \"{text}\" is not one of 1 to {throws}; used 1";
        return new(InputKind.Switch, throws, start / (double)(throws - 1), p =>
        {
            var selected = (int)Math.Round(p * (throws - 1));
            var resistors = ImmutableArray.CreateBuilder<InputResistor>(poles.Length * throws);
            foreach (var pole in poles)
            {
                for (var i = 0; i < throws; ++i) resistors.Add(new("_" + pole[i + 1], pole[0], pole[i + 1], i == selected ? Closed : Open));
            }
            return resistors.MoveToImmutable();
        }, p => throws == 2 ? $"To {poles[0][p >= 0.5 ? 2 : 1]}" : ((int)Math.Round(p * (throws - 1)) + 1).ToString(CultureInfo.InvariantCulture), problem, numbered: true);
    }

    // The value is the resistance at 10 lx, then how steep it is (gamma, 0.7 unless given): "10k", "10k 0.6".
    private static InputDevice Ldr(Part part, SpiceModel spice, string value, string text)
    {
        var (ohms, gamma) = Sensor(part, value, 0.7);
        var decades = Math.Log10(Bright / Dark);
        double Lux(double p) => Dark * Math.Pow(10, p * decades);
        var (start, problem) = Fraction(text, Math.Log10(10 / Dark) / decades);
        return new(InputKind.Light, 0, start,
            p => [new("", spice.Pins[0], spice.Pins[1], Math.Clamp(ohms * Math.Pow(10 / Lux(p), gamma), 1, 100e6))],
            p => $"{Lux(p).ToString(Lux(p) < 10 ? "0.#" : "0", CultureInfo.InvariantCulture)} lx", problem);
    }

    // The value is the resistance at 25 °C, then its B constant (3950 K unless given): "10k", "10k 3435".
    private static InputDevice Thermistor(Part part, SpiceModel spice, string value, string text)
    {
        const double kelvin = 273.15;
        var (ohms, beta) = Sensor(part, value, 3950);
        static double Celsius(double p) => Cold + p * (Hot - Cold);
        var (start, problem) = Fraction(text, (25 - Cold) / (Hot - Cold));
        return new(InputKind.Temperature, 0, start,
            p => [new("", spice.Pins[0], spice.Pins[1], Math.Clamp(ohms * Math.Exp(beta * (1 / (Celsius(p) + kelvin) - 1 / (25 + kelvin))), 1, 100e6))],
            p => $"{Celsius(p).ToString("0", CultureInfo.InvariantCulture)} °C", problem);
    }

    private static (double Ohms, double Slope) Sensor(Part part, string value, double slope)
    {
        var ohms = ValueText.Parse(value, Unit.Ohm) ?? ValueText.Parse(part.DefaultValue, Unit.Ohm) ?? 10e3;
        var words = value.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (words.Length > 1 && double.TryParse(words[^1].TrimStart('B', 'b'), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var given) && given > 0) slope = given;
        return (ohms, slope);
    }

    private static (double Position, string? Problem) Fraction(string text, double usual)
    {
        if (text.Length == 0) return (usual, null);
        if (double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var p) && p is >= 0 and <= 1) return (p, null);
        return (usual, $"position \"{text}\" is not between 0 and 1; used {usual.ToString("0.###", CultureInfo.InvariantCulture)}");
    }

    private static string Percent(double p) => $"{(100 * p).ToString("0", CultureInfo.InvariantCulture)} %";
}
