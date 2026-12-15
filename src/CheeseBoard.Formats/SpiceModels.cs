using System.Globalization;
using CheeseBoard.Core.Library;

namespace CheeseBoard.Formats;

/// <summary>
/// The SPICE models CheeseBoard ships: common transistors, JFETs and diodes (manufacturer-style parameters), tubes as
/// Koren behavioural models, and a generic op-amp. Expressions avoid dividing by a voltage (written as <c>a*(1/b)</c>):
/// SpiceSharpBehavioral 3.2 differentiates such divisions wrongly. JFETs have no RD or RS: with either, SpiceSharp's JFET
/// conducts nothing at all (an ohm does not matter beside a channel of hundreds). Names are upper case.
/// </summary>
internal static class SpiceModels
{
    private static readonly Dictionary<string, string> Devices = new(StringComparer.OrdinalIgnoreCase)
    {
        ["2N3904"] = "NPN(IS=6.734f XTI=3 EG=1.11 VAF=74.03 BF=416.4 NE=1.259 ISE=6.734f IKF=66.78m XTB=1.5 BR=0.7371 NC=2 ISC=0 IKR=0 RC=1 CJC=3.638p MJC=0.3085 VJC=0.75 FC=0.5 CJE=4.493p MJE=0.2593 VJE=0.75 TR=239.5n TF=301.2p ITF=0.4 VTF=4 XTF=2 RB=10)",
        ["2N3906"] = "PNP(IS=1.41f XTI=3 EG=1.11 VAF=18.7 BF=180.7 NE=1.5 ISE=0 IKF=80m XTB=1.5 BR=4.977 NC=2 ISC=0 IKR=0 RC=2.5 CJC=9.728p MJC=0.5776 VJC=0.75 FC=0.5 CJE=8.063p MJE=0.3677 VJE=0.75 TR=33.42n TF=179.3p ITF=0.4 VTF=4 XTF=6 RB=10)",
        ["BC549C"] = "NPN(IS=7.049f BF=493 VAF=62.79 IKF=0.08 ISE=12.4f NE=1.55 BR=7.7 NR=1 VAR=10 IKR=0.12 ISC=2.88p NC=1.3 RB=10 RE=0.2 RC=0.7 CJE=11.5p VJE=0.6 MJE=0.33 CJC=5.25p VJC=0.5 MJC=0.33 TF=0.4n TR=50n)",
        ["BC547B"] = "NPN(IS=2.39f BF=294 VAF=63.2 IKF=0.3 ISE=3.55f NE=1.36 BR=7.7 NR=1 VAR=10 IKR=0.12 ISC=0 NC=2 RB=10 RE=0.2 RC=0.7 CJE=11.5p VJE=0.6 MJE=0.33 CJC=5.25p VJC=0.5 MJC=0.33 TF=0.41n TR=10n)",
        ["BC557B"] = "PNP(IS=3.83f BF=344 VAF=21.1 IKF=0.08 ISE=8.1f NE=1.5 BR=10 NR=1 VAR=10 IKR=0.1 RB=10 RE=0.6 RC=0.9 CJE=13p VJE=0.6 MJE=0.33 CJC=8p VJC=0.5 MJC=0.33 TF=0.6n TR=10n)",
        ["2N5088"] = "NPN(IS=5.911f XTI=3 EG=1.11 VAF=62.37 BF=1122 NE=1.394 ISE=5.911f IKF=14.92m XTB=1.5 BR=1.271 NC=2 ISC=0 IKR=0 RC=1.61 CJC=4.017p MJC=0.3174 VJC=0.75 FC=0.5 CJE=4.973p MJE=0.4146 VJE=0.75 TR=4.673n TF=821.7p ITF=0.35 VTF=4 XTF=7 RB=10)",
        ["J201"] = "NJF(VTO=-0.8 BETA=1.4m LAMBDA=2m CGS=4p CGD=1.6p PB=0.5 IS=114.5f)",
        ["2N5457"] = "NJF(VTO=-1.372 BETA=1.125m LAMBDA=2.3m CGS=2.82p CGD=2.82p PB=1 IS=181.3f)",
        ["MPF102"] = "NJF(VTO=-3 BETA=1.3m LAMBDA=2.25m CGS=4.5p CGD=4.5p PB=1 IS=33.57f)",
        ["J175"] = "PJF(VTO=-4.5 BETA=1.8m LAMBDA=10m CGS=10p CGD=10p PB=1 IS=10f)",
        ["2N7000"] = "NMOS(LEVEL=1 VTO=2.1 KP=0.1 LAMBDA=0.01 RD=1 RS=0.5 CGSO=20p CGDO=5p)",
        ["BS170"] = "NMOS(LEVEL=1 VTO=1.8 KP=0.12 LAMBDA=0.01 RD=1 RS=0.5 CGSO=24p CGDO=5p)",
        ["BS250"] = "PMOS(LEVEL=1 VTO=-2.5 KP=0.05 LAMBDA=0.01 RD=5 RS=1 CGSO=30p CGDO=8p)",
        ["1N4148"] = "D(IS=2.52n RS=0.568 N=1.752 CJO=4p M=0.4 TT=20n BV=100 IBV=100u)",
        ["1N4001"] = "D(IS=14.11n N=1.984 RS=33.89m CJO=25.89p M=0.44 VJ=0.3245 BV=75 IBV=10u TT=5.7u)",
        ["1N5817"] = "D(IS=31.7u RS=51m N=1.373 CJO=190p M=0.3 VJ=0.35 BV=20 IBV=1m)",
        ["1N34A"] = "D(IS=2.6u RS=4.4 N=1.6 CJO=1p BV=60 IBV=15u)",
        ["LED_RED"] = "D(IS=93.2p RS=42m N=3.73 BV=4 IBV=10u CJO=2.97p VJ=0.75 M=0.333 TT=4.32u)",
        ["LED_GREEN"] = "D(IS=93.2p RS=42m N=4.61 BV=4 IBV=10u CJO=2.97p VJ=0.75 M=0.333 TT=4.32u)",
        ["LED_BLUE"] = "D(IS=93.2p RS=42m N=6.4 BV=4 IBV=10u CJO=2.97p VJ=0.75 M=0.333 TT=4.32u)",
    };

    /// <summary>Koren triode parameters: MU, EX, KG1, KP, KVB.</summary>
    private static readonly Dictionary<string, (double Mu, double Ex, double Kg1, double Kp, double Kvb)> Triodes = new(StringComparer.OrdinalIgnoreCase)
    {
        ["12AX7"] = (100, 1.4, 1060, 600, 300),
        ["ECC83"] = (100, 1.4, 1060, 600, 300),
        ["12AT7"] = (60, 1.35, 460, 300, 300),
        ["ECC81"] = (60, 1.35, 460, 300, 300),
        ["12AU7"] = (21.5, 1.3, 1180, 84, 300),
        ["ECC82"] = (21.5, 1.3, 1180, 84, 300),
    };

    /// <summary>Koren pentode parameters: MU, EX, KG1, KG2, KP, KVB.</summary>
    private static readonly Dictionary<string, (double Mu, double Ex, double Kg1, double Kg2, double Kp, double Kvb)> Pentodes = new(StringComparer.OrdinalIgnoreCase)
    {
        ["EL84"] = (19, 1.35, 600, 4500, 200, 24),
        ["6BQ5"] = (19, 1.35, 600, 4500, 200, 24),
        ["6V6"] = (10.7, 1.31, 1672, 4500, 41.16, 12.7),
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
