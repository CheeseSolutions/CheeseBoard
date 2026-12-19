using CheeseBoard.Core.Values;
using static CheeseBoard.Core.Library.SymbolBuilder;

namespace CheeseBoard.Core.Library;

/// <summary>Common ICs and modules with a pinout and a simulation model of their own.</summary>
public static partial class BuiltInParts
{
    /// <summary>
    /// A fixed voltage regulator; <paramref name="pinout"/> is IGO for a 78xx (TO-220), OGI for a 78Lxx (TO-92) and GIO for a
    /// 79xx, which is negative.
    /// </summary>
    public static Part Regulator(string pinout = "IGO")
    {
        pinout = pinout.ToUpperInvariant() is "OGI" or "GIO" ? pinout.ToUpperInvariant() : "IGO";
        var negative = pinout == "GIO";
        return IcBox($"{Prefix}regulator:{pinout}", negative ? "Voltage regulator, negative" : "Voltage regulator", "U", negative ? "7905" : pinout == "OGI" ? "78L05" : "7805",
        [
            new(PinNumber(pinout, 'I'), "IN", Side.Left), new(PinNumber(pinout, 'O'), "OUT", Side.Right, PinType.PowerOut),
            new(PinNumber(pinout, 'G'), "GND", Side.Bottom, PinType.PowerIn),
        ], "Power") with
        {
            Spice = new(SpiceKind.Subcircuit, ["IN", "GND", "OUT"]),
            Keywords = ["regulator", "voltage regulator", "supply", "7805", "7809", "7812", "78L05", "7905", "LDO"],
            Description = $"Its value sets the voltage: {(negative ? "7905 is −5 V, 7912 is −12 V" : "7805 is 5 V, 7809 is 9 V, 78L05 is the small TO-92")}",
        };
    }

    /// <summary>An adjustable regulator (LM317): 1.25 V between OUT and ADJ.</summary>
    public static Part AdjustableRegulator() => IcBox(Prefix + "regulator-adjustable", "Adjustable regulator", "U", "LM317",
    [
        new("3", "IN", Side.Left), new("2", "OUT", Side.Right, PinType.PowerOut), new("1", "ADJ", Side.Bottom),
    ], "Power") with
    {
        Spice = new(SpiceKind.Subcircuit, ["IN", "ADJ", "OUT"]),
        Keywords = ["regulator", "adjustable", "LM317", "supply"],
        Description = "Keeps 1.25 V between OUT and ADJ: OUT = 1.25 V × (1 + R2 / R1)",
    };

    /// <summary>A bridge rectifier: alternating current in at the sides, + at the top, − at the bottom.</summary>
    public static Part BridgeRectifier() => IcBox(Prefix + "bridge", "Bridge rectifier", "D", "KBP206",
    [
        new("2", "AC1", Side.Left), new("3", "AC2", Side.Right), new("1", "+", Side.Top), new("4", "-", Side.Bottom),
    ], "Power") with
    {
        Spice = new(SpiceKind.Subcircuit, ["+", "AC1", "AC2", "-"])
        {
            Model = new("BRIDGE", """
                .subckt BRIDGE P A B N
                D1 A P DBRIDGE
                D2 B P DBRIDGE
                D3 N A DBRIDGE
                D4 N B DBRIDGE
                .model DBRIDGE D(IS=1.74n N=1.7 RS=0.03 BV=600 IBV=5u CJO=18p VJ=0.5 M=0.37 TT=3u)
                .ends BRIDGE
                """),
        },
        Keywords = ["bridge", "rectifier", "diode bridge", "KBP", "DB107", "W04"],
        Description = "Four diodes in one case",
    };

    /// <summary>The 555 timer.</summary>
    public static Part Timer555() => IcBox(Prefix + "555", "555 timer", "U", "NE555",
    [
        new("7", "DIS", Side.Left), new("6", "THR", Side.Left, PinType.Input), new("2", "TRIG", Side.Left, PinType.Input),
        new("3", "OUT", Side.Right, PinType.Output), new("4", "RESET", Side.Right, PinType.Input), new("5", "CTRL", Side.Right, PinType.Bidirectional),
        new("8", "VCC", Side.Top, PinType.PowerIn), new("1", "GND", Side.Bottom, PinType.PowerIn),
    ]) with
    {
        // The comparators are smooth steps (u / sqrt(1 + u²), as a tanh of volts overflows). Q remembers the flip-flop's state on a capacitor that a feedback current holds at 0 or 1. The output drops about
        // 1.4 V below the supply, as the bipolar 555 does.
        Spice = new(SpiceKind.Subcircuit, ["GND", "TRIG", "OUT", "RESET", "CTRL", "THR", "DIS", "VCC"])
        {
            Model = new("TIMER555", """
                .subckt TIMER555 GND TRIG OUT RESET CTRL THR DIS VCC
                R1 VCC CTRL 5k
                R2 CTRL T 5k
                R3 T GND 5k
                RTR TRIG GND 100meg
                RTH THR GND 100meg
                RRES VCC RESET 100k
                BS 0 SET I=0.5*(1+500*V(T,TRIG)/sqrt(1+250k*V(T,TRIG)*V(T,TRIG)))
                BR 0 RST I=0.5*(1+500*V(THR,CTRL)/sqrt(1+250k*V(THR,CTRL)*V(THR,CTRL)))
                BC 0 CLR I=0.5*(1+50*(0.7-V(RESET,GND))/sqrt(1+2500*(0.7-V(RESET,GND))*(0.7-V(RESET,GND))))
                RS SET 0 1
                RR RST 0 1
                RC CLR 0 1
                BQ 0 Q I=1m*(V(SET)*(1-V(CLR))*(1-V(Q))-(V(RST)*(1-V(SET))+V(CLR))*V(Q))+20u*(V(H)-V(Q))
                CQ Q 0 1n
                RQ Q 0 100meg
                BH 0 H I=0.5*(1+50*(V(Q)-0.5)/sqrt(1+2500*(V(Q)-0.5)*(V(Q)-0.5)))
                RH H 0 1
                BO O GND V=V(H)*max(V(VCC,GND)-1.4,0)+0.05
                RO O OUT 10
                BD DIS GND I=(1-V(H))*(1-V(H))*V(DIS,GND)*0.1
                RD DIS GND 100meg
                .ends TIMER555
                """),
        },
        Keywords = ["555", "timer", "oscillator", "NE555", "TLC555", "LM555", "blinker"],
    };

    /// <summary>The LM386 power amplifier: a gain of 20, or up to 200 with a capacitor from pin 1 to 8.</summary>
    public static Part Lm386() => IcBox(Prefix + "lm386", "LM386 audio amplifier", "U", "LM386",
    [
        new("3", "IN+", Side.Left, PinType.Input), new("2", "IN-", Side.Left, PinType.Input), new("7", "BYP", Side.Left, PinType.Bidirectional),
        new("1", "GAIN1", Side.Right, PinType.Bidirectional), new("5", "OUT", Side.Right, PinType.Output), new("8", "GAIN8", Side.Right, PinType.Bidirectional),
        new("6", "VS", Side.Top, PinType.PowerIn), new("4", "GND", Side.Bottom, PinType.PowerIn),
    ]) with
    {
        // The input difference drives a current through the 150 Ω and 1.35 kΩ between the gain pins; the output is 30 kΩ
        // times that round half the supply, limited by diodes near the rails.
        Spice = new(SpiceKind.Subcircuit, ["GAIN1", "IN-", "IN+", "GND", "OUT", "VS", "BYP", "GAIN8"])
        {
            Model = new("LM386", """
                .subckt LM386 G1 INN INP GND OUT VS BYP G8
                RP INP GND 50k
                RN INN GND 50k
                RB1 VS BYP 15k
                RB2 BYP GND 15k
                E1 A GND INP INN 1
                R1 A G8 150
                R2 G8 G1 1.35k
                R3 G1 GND 0.01
                EO T BYP A G8 200
                RT T INT 10k
                BHI HI GND V=V(VS,GND)-1.1
                VLO LO GND 1.1
                DHI INT HI DCLIP
                DLO LO INT DCLIP
                EB BUF GND INT GND 1
                RO BUF OUT 0.5
                .model DCLIP D(IS=1p RS=10)
                .ends LM386
                """),
        },
        Keywords = ["LM386", "amplifier", "audio", "power amp", "headphone"],
        Description = "Gain 20; 200 with 10 µF from pin 1 to pin 8",
    };

    /// <summary>Both triodes of a 12AX7 in one socket. Heaters (pins 4, 5 and 9) are not drawn.</summary>
    public static Part DualTriode()
    {
        var b = new SymbolBuilder();
        foreach (var (x, side, p, g, k, s) in new[] { (-2.0, -1, "1", "2", "3", "A"), (2.0, 1, "6", "7", "8", "B") })
        {
            b.Pin(p, "P" + s, x, -2.5, 0, 1, 1.9)
                .Pin(g, "G" + s, x + 2.5 * side, 0, -side, 0, 2)
                .Pin(k, "K" + s, x, 2.5, 0, -1, 1.7)
                .Circle(x, 0, 1.3)
                .Line(x - 0.5, -0.6, x + 0.5, -0.6, 0.1)
                .Line(x - 0.5, 0, x - 0.3, 0).Line(x - 0.1, 0, x + 0.1, 0).Line(x + 0.3, 0, x + 0.5, 0)
                .Polyline(Fill.None, (x - 0.5, 0.55), (x - 0.5, 0.8), (x + 0.5, 0.8));
        }
        return new(Prefix + "triode-dual", "Dual triode", "Tubes", "V", b.Build(-3.3, -1.3, 3.3, 1.3), Unit.None, "12AX7")
        {
            Spice = new(SpiceKind.Subcircuit, ["PA", "GA", "KA"]) { MoreUnits = [["PB", "GB", "KB"]] },
            Keywords = ["tube", "valve", "triode", "dual", "12AX7", "ECC83", "12AT7", "12AU7"],
            Description = "Both sections of a 12AX7 in one socket",
        };
    }
}
