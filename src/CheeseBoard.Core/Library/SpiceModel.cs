using System.Collections.Immutable;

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
    /// <summary>Two resistors 1–W and W–3; the <c>position</c> property (0 at pin 1 to 1 at pin 3, default 0.5) splits them.</summary>
    Potentiometer,
    /// <summary>A switch: the first pin is the common one, closed to the second unless the <c>position</c> property says otherwise.</summary>
    Switch,
    /// <summary>Coupled inductors: primary on the first two pins, secondary on the next two; the value is the turns ratio (10:1).</summary>
    Transformer,
    /// <summary>A subcircuit named by the component's value (12AX7, TL072).</summary>
    Subcircuit,
}

/// <summary>
/// How a part maps onto SPICE: its kind and its pins (by name) in the order the SPICE element or subcircuit expects.
/// </summary>
/// <param name="Kind">The kind of element.</param>
/// <param name="Pins">Pin names in SPICE node order (C B E for a BJT, + - OUT V+ V- for an op-amp).</param>
public sealed record SpiceModel(SpiceKind Kind, ImmutableArray<string> Pins)
{
    /// <summary>NPN or PNP, NJF or PJF, NMOS or PMOS; empty for other kinds.</summary>
    public string Polarity { get; init; } = "";

    /// <summary>Further units of a part with several (the second op-amp of a TL072), each in the order of <see cref="Pins"/>.</summary>
    public ImmutableArray<ImmutableArray<string>> MoreUnits { get; init; } = [];
}
