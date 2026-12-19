using System.Globalization;
using CheeseBoard.Core.Library;

namespace CheeseBoard.Formats;

/// <summary>
/// The SPICE models CheeseBoard ships. Those of transistors, diodes, LEDs and pentodes are our own, fitted to the curves and
/// tables of the datasheet named beside each; docs/models.md has the figures, and SpiceModelTests checks the models against
/// them. Do not paste a vendor's model here: few may be passed on. The triodes are Norman Koren's. Expressions avoid
/// dividing by a voltage (written as <c>a*(1/b)</c>): SpiceSharpBehavioral 3.2 differentiates such divisions wrongly. JFETs
/// have no RD or RS: with either, SpiceSharp's JFET conducts nothing at all (an ohm does not matter beside a channel of
/// hundreds). A MOSFET's CGSO and CGDO are per metre of its 100 µm channel: 170n is 17 pF. Names are upper case.
/// </summary>
internal static class SpiceModels
{
    private static readonly Dictionary<string, string> Devices = new(StringComparer.OrdinalIgnoreCase)
    {
        // onsemi 2N3903/D rev. 9, figures 3, 7, 12, 15 and 17
        ["2N3904"] = "NPN(IS=14.6f BF=331 VAF=105 IKF=21.9m ISE=1.24p NE=1.64 BR=0.86 RB=12.6 RC=2.15 CJE=4.4p VJE=0.75 MJE=0.3 CJC=3.5p VJC=0.75 MJC=0.25 TF=0.45n TR=220n)",
        // onsemi 2N3906/D, figures 3, 10, 13 and 15
        ["2N3906"] = "PNP(IS=5.1f BF=312 VAF=57 IKF=38.7m ISE=2.34f NE=1.23 BR=1 RB=7.7 RC=1.26 RE=0.11 CJE=6.2p VJE=0.75 MJE=0.32 CJC=6.4p VJC=0.75 MJC=0.31 TF=0.53n TR=220n)",
        // onsemi BC550/D (BC546 to BC550), table and figures 1, 2 and 5; the gain of the C group from BC546/D
        ["BC549C"] = "NPN(IS=17.1f BF=1390 VAF=80 IKF=75.2m ISE=3.96f NE=1.25 BR=1.8 RB=2 RC=0.24 RE=1.34 CJE=10.7p VJE=0.75 MJE=0.33 CJC=6.4p VJC=0.75 MJC=0.39 TF=0.48n TR=200n)",
        // onsemi BC546/D, table and figures 1, 2 and 5
        ["BC547B"] = "NPN(IS=27f BF=772 VAF=80 IKF=64.3m ISE=12.2f NE=1.26 BR=3.6 RB=5 RC=0.1 RE=1.26 CJE=7.2p VJE=0.75 MJE=0.37 CJC=4p VJC=0.75 MJC=0.31 TF=0.49n TR=200n)",
        // onsemi BC556B/D, table and figures 1, 2 and 5
        ["BC557B"] = "PNP(IS=15f BF=351 VAF=57 IKF=150m ISE=14.5f NE=1.372 BR=3 RB=12 RC=0.23 RE=1.5 CJE=11.6p VJE=0.75 MJE=0.27 CJC=8.2p VJC=0.75 MJC=0.43 TF=0.44n TR=200n)",
        // onsemi (Fairchild) 2N5088, the typical characteristics
        ["2N5088"] = "NPN(IS=21.1f BF=690 VAF=80 IKF=48.6m ISE=1.13f NE=1.272 BR=2.4 RB=52 RC=1.28 RE=0.075 CJE=4.2p VJE=0.75 MJE=0.32 CJC=4.8p VJC=0.75 MJC=0.42 TF=1n TR=200n)",
        // onsemi MMBFJ201 (the J201's die), figures 1, 3 and 5
        ["J201"] = "NJF(VTO=-0.8 BETA=0.93m LAMBDA=3m CGS=5p CGD=4p PB=0.8 IS=10f)",
        // onsemi 2N5457/D, the typical values of the table
        ["2N5457"] = "NJF(VTO=-2 BETA=0.72m LAMBDA=3.5m CGS=3p CGD=6p PB=1 IS=10f)",
        // onsemi MPF102/D, the middle of the table's ranges and figures 1 to 4
        ["MPF102"] = "NJF(VTO=-2.5 BETA=0.93m LAMBDA=5m CGS=2.8p CGD=2.9p PB=1 IS=10f)",
        // Vishay 70257 (J174 to J177), the typical curves at a cutoff of 4.5 V
        ["J175"] = "PJF(VTO=-4.5 BETA=1.7m LAMBDA=4.4m CGS=14p CGD=13p PB=1 IS=10f)",
        // onsemi 2N7000/NDS7002A, table and figures 1, 5 and 9
        ["2N7000"] = "NMOS(LEVEL=1 VTO=2.35 KP=0.5 RS=0.92 CGSO=170n CGDO=70n CBD=37p PB=0.8 IS=10f)",
        // onsemi BS170/MMBF170: the 2N7000's figures
        ["BS170"] = "NMOS(LEVEL=1 VTO=2.35 KP=0.5 RS=0.92 CGSO=170n CGDO=70n CBD=37p PB=0.8 IS=10f)",
        // Diodes Incorporated DS33014 (BS250P)
        ["BS250"] = "PMOS(LEVEL=1 VTO=-2.1 KP=0.056 RD=5 CGSO=500n CGDO=100n CBD=60p PB=0.8 IS=10f)",
        // Diodes: the breakdown voltage is the one the datasheet guarantees.
        // onsemi 1N914/D, figures 3 to 5, 7 and 8
        ["1N4148"] = "D(IS=5.53n N=1.99 RS=0.61 CJO=0.87p VJ=0.5 M=0.02 TT=5n BV=100 IBV=100u)",
        // onsemi 1N4001/D, figures 1 and 3
        ["1N4001"] = "D(IS=1.74n N=1.7 RS=30m CJO=18p VJ=0.5 M=0.37 TT=3u BV=50 IBV=10u)",
        // onsemi 1N5817/D, figures 7 and 10
        ["1N5817"] = "D(IS=3.9u N=1.03 RS=77m CJO=222p VJ=4 M=0.71 BV=20 IBV=1m)",
        // BKC 1N34A: the datasheets give limits only; 0.3 V at 1 mA is germanium's usual figure
        ["1N34A"] = "D(IS=1u N=1.5 RS=30 CJO=1p BV=65 IBV=1m)",
        // Kingbright WP7113ID, WP7113GD and WP7113QBC/D (5 mm), forward current against forward voltage
        ["LED_RED"] = "D(IS=3.16n N=4.87 RS=1.28 CJO=15p BV=5 IBV=10u)",
        ["LED_GREEN"] = "D(IS=9.5e-21 N=1.8 RS=11.1 CJO=15p BV=5 IBV=10u)",
        ["LED_BLUE"] = "D(IS=8.1p N=5.22 RS=18.2 CJO=15p BV=5 IBV=50u)",
    };

    /// <summary>
    /// Koren triode parameters: MU, EX, KG1, KP, KVB. The values are Norman Koren's ("Improved Vacuum-Tube Models for SPICE
    /// Simulations", Glass Audio, 1996).
    /// </summary>
    private static readonly Dictionary<string, (double Mu, double Ex, double Kg1, double Kp, double Kvb)> Triodes = new(StringComparer.OrdinalIgnoreCase)
    {
        ["12AX7"] = (100, 1.4, 1060, 600, 300),
        ["ECC83"] = (100, 1.4, 1060, 600, 300),
        ["12AT7"] = (60, 1.35, 460, 300, 300),
        ["ECC81"] = (60, 1.35, 460, 300, 300),
        ["12AU7"] = (21.5, 1.3, 1180, 84, 300),
        ["ECC82"] = (21.5, 1.3, 1180, 84, 300),
    };

    /// <summary>
    /// Parameters of Koren's pentode equations: MU, EX, KG1, KG2, KP, KVB. Fitted to the plate curves and operating points of
    /// the Philips EL84 (January 1969) and the Tung-Sol 6V6GTA (August 1956).
    /// </summary>
    private static readonly Dictionary<string, (double Mu, double Ex, double Kg1, double Kg2, double Kp, double Kvb)> Pentodes = new(StringComparer.OrdinalIgnoreCase)
    {
        ["EL84"] = (21, 1.29, 479, 1300, 116, 13.8),
        ["6BQ5"] = (21, 1.29, 479, 1300, 116, 13.8),
        ["6V6"] = (9.38, 1.41, 2710, 10900, 49.4, 33.5),
    };

    /// <summary>The <c>.model</c> line for a device model name, or null if it is not known.</summary>
    public static string? Device(string name) => Devices.TryGetValue(name, out var body) ? $".model {name.ToUpperInvariant()} {body}" : null;

    /// <summary>A stand-in model for an unknown device of a SPICE type (NPN, PJF, D, ...).</summary>
    public static string Generic(string name, string type) => type switch
    {
        "NPN" or "PNP" => $".model {name} {type}(IS=10f BF=200 VAF=100 CJC=4p CJE=8p TF=0.4n)",
        "NJF" or "PJF" => $".model {name} {type}(VTO=-2 BETA=1m LAMBDA=4m CGS=4p CGD=2p)",
        "NMOS" or "PMOS" => $".model {name} {type}(LEVEL=1 VTO={(type == "NMOS" ? "2" : "-2")} KP=0.1 LAMBDA=0.01)",
        _ => $".model {name} D(IS=2.5n RS=0.5 N=1.75 CJO=4p)",
    };

    /// <summary>A zener diode model breaking down at a voltage.</summary>
    public static string Zener(string name, double voltage) =>
        $".model {name} D(IS=1n RS=2 N=1.5 CJO=50p BV={F(voltage)} IBV=5m)";

    /// <summary>The LED model for a colour word (red, green, ...), red-like for anything else.</summary>
    public static string LedModelName(string value) => value.Trim().ToLowerInvariant() switch
    {
        "green" or "yellow" => "LED_GREEN",
        "blue" or "white" => "LED_BLUE",
        _ => "LED_RED",
    };

    /// <summary>The <c>.subckt</c> for a subcircuit name (tube or op-amp), or null if CheeseBoard has none.</summary>
    /// <param name="name">The upper-case model name.</param>
    /// <param name="pins">How many pins the part maps onto the subcircuit (3 triode, 4 pentode, 5 op-amp).</param>
    public static string? Subcircuit(string name, int pins)
    {
        if (pins == 3 && (name.StartsWith("LM317", StringComparison.Ordinal) ? 1.25 : Pinouts.RegulatorVolts(name)) is { } volts)
        {
            // X is the lower of the set voltage and what the input leaves after the dropout, picked by two diodes from a
            // small current, so that it never jumps; the output current comes out of the input. A negative one is the same
            // with the polarities turned round.
            var negative = volts < 0;
            var (high, low) = negative ? ("REF", "IN") : ("IN", "REF");
            return $"""
                * Voltage regulator {name}: {F(volts)} V, 1.8 V dropout
                .subckt {name} IN REF OUT
                VSET SET REF {F(Math.Abs(volts))}
                BROOM ROOM REF V=V({high},{low})-1.8
                RROOM ROOM LIMIT 100
                IX REF X 100u
                RX X REF 100meg
                DSET X SET DPICK
                DROOM X LIMIT DPICK
                DZERO REF X DPICK
                {(negative ? "EBUF REF BUF X REF 1" : "EBUF BUF REF X REF 1")}
                BOUT IN OUT I=20*V(BUF,OUT)
                RQ IN REF {(name.StartsWith("LM317", StringComparison.Ordinal) ? "200k" : "3k")}
                .model DPICK D(IS=100n N=0.05)
                .ends {name}
                """;
        }
        if (pins == 3 && Triodes.TryGetValue(name, out var t))
        {
            return $"""
                * Koren triode {name}: MU={F(t.Mu)} EX={F(t.Ex)} KG1={F(t.Kg1)} KP={F(t.Kp)} KVB={F(t.Kvb)}
                .subckt {name} P G K
                BP P K I=2*pow(max(V(P,K)*{F(1 / t.Kp)}*ln(1+exp({F(t.Kp)}*({F(1 / t.Mu)}+V(G,K)*(1/sqrt({F(t.Kvb)}+V(P,K)*V(P,K)))))),0),{F(t.Ex)})*{F(1 / t.Kg1)}
                DG G K DGRID
                CGK G K 1.6p
                CGP G P 1.7p
                CPK P K 0.46p
                .model DGRID D(IS=1n RS=2k N=1.5)
                .ends {name}
                """;
        }
        if (pins == 4 && Pentodes.TryGetValue(name, out var p))
        {
            return $"""
                * Koren pentode {name}: MU={F(p.Mu)} EX={F(p.Ex)} KG1={F(p.Kg1)} KG2={F(p.Kg2)} KP={F(p.Kp)} KVB={F(p.Kvb)}
                .subckt {name} P G2 G1 K
                BP P K I=2*pow(max(V(G2,K)*{F(1 / p.Kp)}*ln(1+exp({F(p.Kp)}*({F(1 / p.Mu)}+V(G1,K)*(1/max(V(G2,K),1m))))),0),{F(p.Ex)})*{F(1 / p.Kg1)}*atan(V(P,K)*{F(1 / p.Kvb)})
                BG2 G2 K I=pow(max(V(G1,K)+V(G2,K)*{F(1 / p.Mu)},0),{F(p.Ex)})*{F(1 / p.Kg2)}
                DG G1 K DGRID
                CG1K G1 K 10p
                CG1P G1 P 0.5p
                CPK P K 6p
                .model DGRID D(IS=1n RS=1k N=1.5)
                .ends {name}
                """;
        }
        if (pins == 5)
        {
            // A generic op-amp: 100 dB of gain, limited about 1.5 V inside the rails, 75 Ω out. The limits are diodes,
            // not a formula: a formula that saturates has the solver jump from rail to rail, and it finds no operating
            // point for as little as a follower.
            return $"""
                * Generic op-amp standing in for {name}
                .subckt {name} INP INN OUT VCC VEE
                RIN INP INN 1e12
                GA 0 INT INP INN 1m
                RA INT 0 100meg
                BHI HI 0 V=V(VCC)-2
                BLO LO 0 V=V(VEE)+2
                DHI INT HI DLIMIT
                DLO LO INT DLIMIT
                EOUT BUF 0 INT 0 1
                ROUT BUF OUT 75
                .model DLIMIT D(IS=1p RS=100)
                .ends {name}
                """;
        }
        return null;
    }

    private static string F(double v) => v.ToString("0.#########", CultureInfo.InvariantCulture);
}
