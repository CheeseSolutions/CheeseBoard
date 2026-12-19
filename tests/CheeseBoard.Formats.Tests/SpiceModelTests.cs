namespace CheeseBoard.Formats.Tests;

/// <summary>
/// The shipped models against their datasheets (docs/models.md): the guaranteed limits where the datasheet has them, and
/// otherwise its typical figure. Each measurement runs in SpiceSharp, as the app does. A voltage or current of a PNP, a
/// P-channel part or a tube's grid is given by its size.
/// </summary>
public sealed class SpiceModelTests(ITestOutputHelper output)
{
    // --- Bipolar transistors ---------------------------------------------------------------------------------------

    [Theory]
    // 2N3903/D, on characteristics at 1 V.
    [InlineData("2N3904", 0.1e-3, 1, 40, 300)]
    [InlineData("2N3904", 1e-3, 1, 70, 300)]
    [InlineData("2N3904", 10e-3, 1, 100, 300)]
    [InlineData("2N3904", 50e-3, 1, 60, 300)]
    [InlineData("2N3904", 100e-3, 1, 30, 300)]
    // 2N3906/D
    [InlineData("2N3906", 0.1e-3, 1, 60, 300)]
    [InlineData("2N3906", 1e-3, 1, 80, 300)]
    [InlineData("2N3906", 10e-3, 1, 100, 300)]
    [InlineData("2N3906", 50e-3, 1, 60, 300)]
    [InlineData("2N3906", 100e-3, 1, 30, 300)]
    // BC546/D and BC556B/D: the B group at 2 mA; typical at 10 uA and 100 mA (150, 180) within a third.
    [InlineData("BC547B", 10e-6, 5, 100, 200)]
    [InlineData("BC547B", 2e-3, 5, 200, 450)]
    [InlineData("BC547B", 100e-3, 5, 120, 240)]
    [InlineData("BC557B", 10e-6, 5, 100, 200)]
    [InlineData("BC557B", 2e-3, 5, 180, 460)]
    [InlineData("BC557B", 100e-3, 5, 120, 240)]
    // BC550/D: the C group; typical 270 at 10 uA within a third.
    [InlineData("BC549C", 10e-6, 5, 180, 360)]
    [InlineData("BC549C", 2e-3, 5, 420, 800)]
    // 2N5088
    [InlineData("2N5088", 0.1e-3, 5, 300, 900)]
    [InlineData("2N5088", 1e-3, 5, 350, 900)]
    [InlineData("2N5088", 10e-3, 5, 300, 900)]
    public void A_transistor_has_its_datasheets_gain(string model, double collector, double vce, double min, double max)
    {
        var (gain, _) = Active(model, collector, vce);
        output.WriteLine($"{model} hFE {gain:0} at {collector * 1e3:G3} mA");
        Assert.InRange(gain, min, max);
    }

    [Theory]
    [InlineData("2N3904", 1e-3, 1, 0.655, 0.02)] // figure 17
    [InlineData("2N3904", 10e-3, 1, 0.71, 0.02)]
    [InlineData("2N3906", 1e-3, 1, 0.68, 0.02)]
    [InlineData("2N3906", 10e-3, 1, 0.735, 0.02)]
    [InlineData("BC547B", 2e-3, 5, 0.625, 0.075)] // 0.55 to 0.70
    [InlineData("BC549C", 2e-3, 5, 0.64, 0.06)] // 0.58 to 0.70
    [InlineData("BC557B", 2e-3, 5, 0.625, 0.075)] // 0.55 to 0.70
    [InlineData("2N5088", 1e-3, 5, 0.635, 0.02)]
    [InlineData("2N5088", 10e-3, 5, 0.70, 0.02)]
    public void A_transistor_has_its_datasheets_base_voltage(string model, double collector, double vce, double vbe, double tolerance) =>
        Assert.Equal(vbe, Active(model, collector, vce).Vbe, tolerance);

    [Theory]
    [InlineData("2N3904", 10e-3, 1e-3, 0.2, 0.65, 0.85)]
    [InlineData("2N3904", 50e-3, 5e-3, 0.3, 0, 0.95)]
    [InlineData("2N3906", 10e-3, 1e-3, 0.25, 0.65, 0.85)]
    [InlineData("2N3906", 50e-3, 5e-3, 0.4, 0, 0.95)]
    [InlineData("BC547B", 10e-3, 0.5e-3, 0.25, 0.6, 0.8)]
    [InlineData("BC547B", 100e-3, 5e-3, 0.6, 0, 1.1)]
    [InlineData("BC549C", 10e-3, 0.5e-3, 0.25, 0.6, 0.8)]
    [InlineData("BC549C", 100e-3, 5e-3, 0.6, 0, 1.1)]
    [InlineData("BC557B", 10e-3, 0.5e-3, 0.3, 0.6, 0.8)]
    [InlineData("BC557B", 100e-3, 5e-3, 0.65, 0, 1.1)]
    [InlineData("2N5088", 10e-3, 1e-3, 0.5, 0, 0.8)]
    public void A_transistor_saturates_as_in_its_datasheet(string model, double collector, double @base, double vceMax, double vbeMin, double vbeMax)
    {
        var s = Sign(model);
        var v = SpiceRunner.OperatingPoint(Netlist($"IC 0 C {s * collector}", $"IB 0 B {s * @base}", $"Q1 C B 0 {Name(model)}", Model(model), $".op"), "C", "B");
        output.WriteLine($"{model} VCE(sat) {s * v["C"]:0.000} V, VBE(sat) {s * v["B"]:0.000} V");
        Assert.InRange(s * v["C"], 0.01, vceMax);
        Assert.InRange(s * v["B"], vbeMin, vbeMax);
    }

    // The current gain at a high frequency with the collector shorted for signals; times that frequency it is the
    // transition frequency. 2N3903/D: 300 MHz or more, 2N3906/D 250 or more; the others' typical figures, within a third.
    [Theory]
    [InlineData("2N3904", 10e-3, 20, 100e6, 300e6, 500e6)]
    [InlineData("2N3906", 10e-3, 20, 100e6, 250e6, 450e6)]
    [InlineData("BC547B", 10e-3, 5, 100e6, 200e6, 400e6)]
    [InlineData("BC549C", 10e-3, 5, 100e6, 200e6, 400e6)]
    [InlineData("BC557B", 10e-3, 5, 100e6, 210e6, 430e6)]
    [InlineData("2N5088", 1.3e-3, 5, 20e6, 85e6, 165e6)]
    public void A_transistor_is_as_fast_as_its_datasheet_says(string model, double collector, double vce, double frequency, double min, double max)
    {
        var s = Sign(model);
        var @base = collector / Active(model, collector, vce).Gain;
        // One ohm turns the collector's signal current into a voltage.
        var ac = SpiceRunner.SmallSignal(Netlist($"VC S 0 {s * vce}", $"RS S C 1", $"IB 0 B DC {s * @base} AC 1", $"Q1 C B 0 {Name(model)}", Model(model), $".ac lin 1 {frequency} {frequency}"), "C");
        output.WriteLine($"{model} fT {ac.Magnitude * frequency / 1e6:0} MHz");
        Assert.InRange(ac.Magnitude * frequency, min, max);
    }

    // Collector to base with the emitter open, the typical figures of the curves; the 2N3904's limit is 4 pF, the 2N3906's 4.5.
    [Theory]
    [InlineData("2N3904", 5, 2.05e-12)]
    [InlineData("2N3906", 5, 3.1e-12)]
    [InlineData("BC547B", 10, 1.75e-12)]
    [InlineData("BC549C", 10, 2.1e-12)]
    [InlineData("BC557B", 10, 2.3e-12)]
    [InlineData("2N5088", 4, 2.3e-12)]
    public void A_transistor_has_its_datasheets_output_capacitance(string model, double volts, double farads)
    {
        var s = Sign(model);
        var c = Capacitance($"Q1 N 0 E {Name(model)}\nRE E 0 1e12", s * volts, Model(model));
        output.WriteLine($"{model} Cob {c * 1e12:0.00} pF");
        Assert.InRange(c, farads * 0.8, farads * 1.2);
    }

    // 2N3903/D and 2N3906/D: 10 mA, 1 mA in and 1 mA out of the base; at most 200 and 225 ns.
    [Theory]
    [InlineData("2N3904", 200e-9)]
    [InlineData("2N3906", 225e-9)]
    public void A_switching_transistor_lets_go_in_its_storage_time(string model, double max)
    {
        var s = Sign(model);
        // The datasheets' circuit: 10k from a generator that goes from 10.9 V to -9.1 V.
        var run = SpiceRunner.Transient(Netlist($"VC S 0 {s * 3}", $"RC S C 275", $"VB X 0 PULSE({s * 10.9} {s * -9.1} 100n 1n 1n 10u 20u)", $"RB X B 10k",
            $"Q1 C B 0 {Name(model)}", Model(model), $".tran 0.2n 600n"), "C");
        var on = run.Last(p => p.Time < 100e-9).Voltage;
        var gone = run.First(p => p.Time > 100e-9 && Math.Abs(p.Voltage - on) > 0.1 * Math.Abs(3 * s - on)).Time - 100e-9;
        output.WriteLine($"{model} storage time {gone * 1e9:0} ns");
        Assert.InRange(gone, max / 4, max);
    }

    // --- Field-effect transistors ----------------------------------------------------------------------------------

    [Theory]
    [InlineData("J201", 20, 0.2e-3, 1e-3, 0.3, 1.5, 10e-9)]
    [InlineData("2N5457", 15, 1e-3, 5e-3, 0.5, 6, 10e-9)]
    [InlineData("MPF102", 15, 2e-3, 20e-3, 0.5, 8, 2e-9)]
    [InlineData("J175", 15, 7e-3, 70e-3, 3, 6, 10e-9)]
    public void A_JFET_conducts_and_cuts_off_within_its_limits(string model, double vds, double idssMin, double idssMax, double cutoffMin, double cutoffMax, double cutoffCurrent)
    {
        var idss = Jfet(model, vds, 0);
        output.WriteLine($"{model} IDSS {idss * 1e3:0.00} mA");
        Assert.InRange(idss, idssMin, idssMax);
        Assert.True(Jfet(model, vds, cutoffMin) > cutoffCurrent, "cuts off too early");
        Assert.True(Jfet(model, vds, cutoffMax) <= cutoffCurrent, "does not cut off");
    }

    [Theory]
    [InlineData("J201", 20, 1.4e-3, 0.2)] // the slope of figure 5 at IDSS; at least 0.5 mS
    [InlineData("2N5457", 15, 3e-3, 0.1)] // typical; 1 to 5 mS
    [InlineData("MPF102", 15, 4.75e-3, 0.2)] // the middle of 2 to 7.5 mS
    [InlineData("J175", 15, 14.3e-3, 0.15)] // at a cutoff of 4.5 V
    public void A_JFET_has_its_datasheets_transconductance(string model, double vds, double siemens, double share)
    {
        var gm = (Jfet(model, vds, 0) - Jfet(model, vds, 0.01)) / 0.01;
        output.WriteLine($"{model} gfs {gm * 1e3:0.00} mS");
        Assert.InRange(gm, siemens * (1 - share), siemens * (1 + share));
    }

    [Fact]
    public void The_J175_is_a_switch_of_at_most_125_ohms() =>
        Assert.InRange(0.1 / Jfet("J175", 0.1, 0), 50, 125);

    // Gate to the rest, and gate to drain, at 15 V from drain to source.
    [Theory]
    [InlineData("2N5457", 4.5e-12, 1.5e-12)]
    [InlineData("MPF102", 4e-12, 0.75e-12)]
    public void A_JFET_has_its_datasheets_capacitances(string model, double input, double feedback)
    {
        var total = Capacitance($"J1 D N 0 {Name(model)}\nVD D 0 15", 0, Model(model));
        // The signal at the drain, and what of it comes out of the gate.
        var gate = SpiceRunner.SmallSignal(Netlist($"VD D 0 DC 15 AC 1", $"RG G 0 10", $"J1 D G 0 {Name(model)}", Model(model), $".ac lin 1 1meg 1meg"), "G");
        var toDrain = gate.Imaginary / 10 / (2 * Math.PI * 1e6);
        output.WriteLine($"{model} Ciss {total * 1e12:0.0} pF, Crss {toDrain * 1e12:0.0} pF");
        Assert.InRange(total, input * 0.75, input * 1.25);
        Assert.InRange(toDrain, feedback * 0.75, feedback * 1.25);
    }

    [Theory]
    [InlineData("2N7000", 0.8, 3, 0.5, 10, 5, 0.1, 20e-12)]
    [InlineData("BS170", 0.8, 3, 0.2, 10, 5, 0.1, 24e-12)]
    [InlineData("BS250", 1, 3.5, 0.2, 10, 14, 0.1, 60e-12)]
    public void A_MOSFET_switches_as_in_its_datasheet(string model, double thresholdMin, double thresholdMax, double current, double gate, double onMax, double gfsMin, double input)
    {
        var s = Sign(model);
        var name = Name(model);
        var on = s * SpiceRunner.OperatingPoint(Netlist($"ID 0 D {s * current}", $"VG G 0 {s * gate}", $"M1 D G 0 0 {name}", Model(model), $".op"), "D")["D"] / current;
        // With its gate at its drain the voltage at 200 mA, and a little more: the transconductance.
        double Gate(double amps) => s * SpiceRunner.OperatingPoint(Netlist($"ID 0 D {s * amps}", $"M1 D D 0 0 {name}", Model(model), $".op"), "D")["D"];
        var threshold = Gate(1e-3);
        var gfs = 2e-3 / (Gate(0.201) - Gate(0.199));
        var capacitance = Capacitance($"M1 D N 0 0 {name}\nVD D 0 {s * 25}", 0, Model(model));
        output.WriteLine($"{model} VGS(th) {threshold:0.00} V, RDS(on) {on:0.00} ohms, gfs {gfs * 1e3:0} mS, Ciss {capacitance * 1e12:0} pF");
        Assert.InRange(threshold, thresholdMin, thresholdMax);
        Assert.InRange(on, 0.5, onMax);
        Assert.InRange(gfs, gfsMin, 0.5);
        Assert.InRange(capacitance, input * 0.7, input * 1.3);
    }

    // --- Diodes ----------------------------------------------------------------------------------------------------

    [Theory]
    [InlineData("1N4148", 0.1e-3, 0.50, 0.02)] // 1N914/D, figures 4 and 5
    [InlineData("1N4148", 1e-3, 0.617, 0.02)]
    [InlineData("1N4148", 10e-3, 0.735, 0.02)]
    [InlineData("1N4148", 100e-3, 0.91, 0.02)]
    [InlineData("1N4001", 100e-3, 0.79, 0.02)] // 1N4001/D, figure 1
    [InlineData("1N4001", 1, 0.92, 0.02)]
    [InlineData("1N4001", 5, 1.11, 0.02)]
    [InlineData("1N5817", 100e-3, 0.275, 0.02)] // 1N5817/D, figure 7
    [InlineData("1N5817", 1, 0.41, 0.02)]
    [InlineData("1N5817", 3, 0.61, 0.03)]
    [InlineData("LED_RED", 10e-3, 1.9, 0.02)] // Kingbright's tables and curves
    [InlineData("LED_RED", 20e-3, 2.0, 0.02)]
    [InlineData("LED_GREEN", 10e-3, 2.0, 0.05)]
    [InlineData("LED_GREEN", 20e-3, 2.2, 0.03)]
    [InlineData("LED_BLUE", 5e-3, 2.8, 0.03)]
    [InlineData("LED_BLUE", 20e-3, 3.3, 0.03)]
    public void A_diode_drops_its_datasheets_voltage(string model, double current, double volts, double tolerance) =>
        Assert.Equal(volts, Forward(model, current), tolerance);

    // The 1N34A's datasheets give a limit only: at most 1 V at 5 mA.
    [Fact]
    public void The_germanium_diode_stays_within_its_limit_and_below_silicon()
    {
        Assert.InRange(Forward("1N34A", 5e-3), 0.2, 1);
        Assert.InRange(Forward("1N34A", 1e-3), 0.2, 0.4);
    }

    // What leaks at most backwards, at a voltage below the breakdown; none of them may break down before its rating.
    [Theory]
    [InlineData("1N4148", 75, 5e-6)]
    [InlineData("1N4001", 49, 10e-6)]
    [InlineData("1N5817", 19, 1e-3)]
    [InlineData("1N34A", 10, 30e-6)]
    [InlineData("1N34A", 50, 500e-6)]
    public void A_diode_blocks(string model, double volts, double leakage)
    {
        // A kilohm carries the leakage.
        var v = SpiceRunner.OperatingPoint(Netlist($"V1 S 0 {-volts}", $"R1 S A 1k", $"D1 A 0 {Name(model)}", Model(model), $".op"), "A")["A"];
        Assert.InRange((v + volts) / 1e3, 0, leakage);
    }

    [Theory]
    [InlineData("1N4148", 0, 0.87e-12)]
    [InlineData("1N4001", 10, 5.7e-12)]
    [InlineData("1N5817", 4, 145e-12)]
    public void A_diode_has_its_datasheets_capacitance(string model, double volts, double farads) =>
        Assert.InRange(Capacitance($"D1 0 N {Name(model)}", volts, Model(model)), farads * 0.85, farads * 1.15);

    // 1N914/D: from 10 mA to 6 V backwards through 100 ohms, until 1 mA is left; at most 4 ns.
    [Fact]
    public void The_signal_diode_recovers_in_4_ns()
    {
        var run = SpiceRunner.Transient(Netlist($"V1 S 0 PULSE(1.75 -6 20n 0.01n 0.01n 1u 2u)", $"R1 S A 100", $"D1 A 0 {Name("1N4148")}", Model("1N4148"), $".tran 0.02n 40n"), "A");
        // The current is (source - A) / 100: past the turn it is -60 mA at first and fades to nothing.
        var recovered = run.First(p => p.Time > 20.1e-9 && (-6 - p.Voltage) / 100 > -1e-3).Time - 20e-9;
        output.WriteLine($"1N4148 recovers in {recovered * 1e9:0.0} ns");
        Assert.InRange(recovered, 0.5e-9, 4e-9);
    }

    // --- Tubes: the operating points the datasheets print ----------------------------------------------------------

    [Theory]
    [InlineData("12AX7", 250, 2, 1.2e-3, 1.6e-3, 0.25)] // Tung-Sol, December 1947
    [InlineData("12AU7", 250, 8.5, 10.5e-3, 2.2e-3, 0.15)] // Tung-Sol, October 1962
    [InlineData("12AU7", 100, 0, 11.8e-3, 3.1e-3, 0.15)]
    [InlineData("12AT7", 250, 2, 10e-3, 5.5e-3, 0.35)] // Tung-Sol, February 1951
    public void A_triode_idles_as_in_its_datasheet(string model, double plate, double grid, double current, double siemens, double share)
    {
        double Plate(double g) => Tube(model, plate, null, g).Plate;
        var gm = (Plate(grid - 0.05) - Plate(grid + 0.05)) / 0.1;
        output.WriteLine($"{model} {Plate(grid) * 1e3:0.00} mA, {gm * 1e3:0.00} mS");
        Assert.InRange(Plate(grid), current * (1 - share), current * (1 + share));
        Assert.InRange(gm, siemens * (1 - share), siemens * (1 + share));
    }

    [Theory]
    [InlineData("EL84", 250, 250, 7.3, 48e-3, 5.5e-3, 11.3e-3)] // Philips, January 1969
    [InlineData("EL84", 250, 250, 8.4, 36e-3, 4.1e-3, 10e-3)]
    [InlineData("EL84", 250, 210, 6.4, 36e-3, 3.9e-3, 10.4e-3)]
    [InlineData("6V6", 250, 250, 12.5, 45e-3, 4.5e-3, 4.1e-3)] // Tung-Sol 6V6GTA, August 1956
    [InlineData("6V6", 180, 180, 8.5, 29e-3, 3e-3, 3.7e-3)]
    [InlineData("6V6", 315, 225, 13, 34e-3, 2.2e-3, 3.75e-3)]
    public void A_pentode_idles_as_in_its_datasheet(string model, double plate, double screen, double grid, double current, double screenCurrent, double siemens)
    {
        var (ia, ig2) = Tube(model, plate, screen, grid);
        var gm = (Tube(model, plate, screen, grid - 0.05).Plate - Tube(model, plate, screen, grid + 0.05).Plate) / 0.1;
        output.WriteLine($"{model} {ia * 1e3:0.0} mA, screen {ig2 * 1e3:0.0} mA, {gm * 1e3:0.0} mS");
        Assert.InRange(ia, current * 0.95, current * 1.05);
        Assert.InRange(ig2, screenCurrent * 0.7, screenCurrent * 1.3);
        Assert.InRange(gm, siemens * 0.9, siemens * 1.1);
    }

    // The EL84's plate curves at a screen voltage of 250 V, also down where the plate's voltage is low.
    [Theory]
    [InlineData(0, 50, 131e-3)]
    [InlineData(0, 100, 146e-3)]
    [InlineData(4, 100, 87e-3)]
    [InlineData(8, 200, 42e-3)]
    public void The_EL84_follows_its_plate_curves(double grid, double plate, double current) =>
        Assert.InRange(Tube("EL84", plate, 250, grid).Plate, current * 0.93, current * 1.07);

    // --- Measuring -------------------------------------------------------------------------------------------------

    private static string Netlist(params FormattableString[] lines) => "* model test\n" + string.Join('\n', lines.Select(FormattableString.Invariant)) + "\n.end\n";

    /// <summary>The model's line, under a name that starts with a letter.</summary>
    private static FormattableString Model(string model) => $"{SpiceModels.Device(model)!.Replace(".model " + model, ".model " + Name(model), StringComparison.Ordinal)}";

    private static string Name(string model) => "M" + model;

    private static double Sign(string model) => SpiceModels.Device(model)!.Split(' ', '(')[2] is "PNP" or "PJF" or "PMOS" ? -1 : 1;

    /// <summary>The gain and the base-emitter voltage at a collector current and collector-emitter voltage.</summary>
    private static (double Gain, double Vbe) Active(string model, double collector, double vce)
    {
        var s = Sign(model);
        // The source E1 sets the base current so that the collector, fed with its current, sits at the voltage.
        var ohms = 1 / collector;
        var v = SpiceRunner.OperatingPoint(Netlist($"IC 0 C {s * collector}", $"VR REF 0 {s * vce}", $"E1 X 0 C REF 1000", $"RB X B {ohms}", $"Q1 C B 0 {Name(model)}", Model(model), $".op"), "X", "B", "C");
        Assert.Equal(vce, s * v["C"], 0.01);
        return (collector / (s * (v["X"] - v["B"]) / ohms), s * v["B"]);
    }

    /// <summary>The drain current at a gate voltage below the source's.</summary>
    private static double Jfet(string model, double vds, double below)
    {
        var s = Sign(model);
        var v = SpiceRunner.OperatingPoint(Netlist($"VD S 0 {s * vds}", $"R1 S D 1", $"VG G 0 {s * -below}", $"J1 D G 0 {Name(model)}", Model(model), $".op"), "S", "D");
        return s * (v["S"] - v["D"]);
    }

    private static double Forward(string model, double current) =>
        SpiceRunner.OperatingPoint(Netlist($"I1 0 A {current}", $"D1 A 0 {Name(model)}", Model(model), $".op"), "A")["A"];

    private static (double Plate, double Screen) Tube(string model, double plate, double? screen, double grid)
    {
        var pentode = screen is not null;
        var tube = pentode ? (FormattableString)$"VS2 T 0 {screen}\nRS2 T S 1\nXV1 P S G 0 {model}" : $"XV1 P G 0 {model}";
        FormattableString subcircuit = $"{SpiceModels.Subcircuit(model, pentode ? 4 : 3)}";
        var v = SpiceRunner.OperatingPoint(Netlist($"VP Q 0 {plate}", $"RP Q P 1", $"VG G 0 {-grid}", tube, subcircuit, $".op"), pentode ? ["Q", "P", "T", "S"] : ["Q", "P"]);
        return (v["Q"] - v["P"], pentode ? v["T"] - v["S"] : 0);
    }

    /// <summary>The capacitance from node N to ground at a voltage, from the signal current into it at 1 MHz.</summary>
    private static double Capacitance(string part, double volts, FormattableString model)
    {
        const double megahertz = 1e6;
        // Ten ohms carry the current: far less than the capacitance's reactance.
        var v = SpiceRunner.SmallSignal(Netlist($"V1 S 0 DC {volts} AC 1", $"R1 S N 10", $"{part}", model, $".ac lin 1 {megahertz} {megahertz}"), "N");
        return -v.Imaginary / 10 / (2 * Math.PI * megahertz);
    }
}
