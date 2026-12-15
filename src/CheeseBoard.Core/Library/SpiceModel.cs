using System.Collections.Immutable;
using System.Text.Json.Serialization;

namespace CheeseBoard.Core.Library;

/// <summary>What a part is in a SPICE netlist.</summary>
public enum SpiceKind
{
    /// <summary>Not simulated (a jack, a mounting hole).</summary>
    None,
    Resistor,
    Capacitor,
    Inductor,
    Diode,
    Bjt,
    Jfet,
    Mosfet,
    /// <summary>A DC voltage source; the value is its voltage (9V).</summary>
    VoltageSource,
    /// <summary>A signal source; the value describes it (sine 100mV 1kHz).</summary>
    SignalSource,
    /// <summary>
    /// Two resistors 1–W and W–3; the <c>position</c> property (0 at pin 1 to 1 at pin 3, default 0.5) and the taper in
    /// the value (A100k) split them. <see cref="SpiceModel.MoreUnits"/> are more tracks on the same shaft.
    /// </summary>
    Potentiometer,
    /// <summary>
    /// A switch: the first pin is the common one, closed to the second unless the <c>position</c> property says
    /// otherwise; with more throws, the pins after it are the throws. <see cref="SpiceModel.MoreUnits"/> are more poles.
    /// </summary>
    Switch,
    /// <summary>A light-dependent resistor; the value is its resistance at 10 lx.</summary>
    LightResistor,
    /// <summary>An NTC thermistor; the value is its resistance at 25 °C.</summary>
    Thermistor,
    /// <summary>Coupled inductors: primary on the first two pins, secondary on the next two; the value is the turns ratio (10:1).</summary>
    Transformer,
    /// <summary>A subcircuit named by the component's value (12AX7, TL072).</summary>
    Subcircuit,
    /// <summary>
    /// A device programmed by the part's script: it reads the voltages of its pins and drives those that are outputs. Only
    /// our simulator can do it.
    /// </summary>
    Behaviour,
}

/// <summary>A SPICE model a part carries with it.</summary>
/// <param name="Name">The name its <c>.model</c> or <c>.subckt</c> line gives it.</param>
/// <param name="Text">The lines, with any further models they need.</param>
public sealed record EmbeddedModel(string Name, string Text);

/// <summary>
/// How a part maps onto SPICE: its kind and its pins (by name) in the order the SPICE element or subcircuit expects.
/// </summary>
/// <param name="Kind">The kind of element.</param>
/// <param name="Pins">Pin names in SPICE node order (C B E for a BJT, + - OUT V+ V- for an op-amp).</param>
public sealed record SpiceModel(SpiceKind Kind, ImmutableArray<string> Pins)
{
    /// <summary>NPN or PNP, NJF or PJF, NMOS or PMOS; empty for other kinds.</summary>
    public string Polarity { get; init; } = "";

    /// <summary>The model the part brings along (imported), or null for the one its component's value names.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public EmbeddedModel? Model { get; init; }

    /// <summary>The resistance the outputs of a <see cref="SpiceKind.Behaviour"/> drive through, in ohms.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public double OutputOhms { get; init; }

    /// <summary>A switch that springs back when let go (a push button).</summary>
    public bool Momentary { get; init; }

    /// <summary>A momentary switch that is closed until pressed.</summary>
    public bool NormallyClosed { get; init; }

    /// <summary>
    /// Further units of a part with several (the second op-amp of a TL072, a switch's poles, a dual pot's tracks), each in
    /// the order of <see cref="Pins"/>.
    /// </summary>
    public ImmutableArray<ImmutableArray<string>> MoreUnits { get; init; } = [];
}
