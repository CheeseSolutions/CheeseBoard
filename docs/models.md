# The models that ship

What the transistors, diodes, LEDs and tubes in `src/CheeseBoard.Formats/SpiceModels.cs` are fitted to. Datasheets say what
a part does; a SPICE model is somebody's work on top of that, and most vendors do not let others pass theirs on. So ours
are our own: **never paste a vendor's or a collection's model into the app.** People can import those themselves.

## Rules
- A new model MUST be fitted to a datasheet, name it in the comment beside it, and have its figures in `SpiceModelTests`,
  which measures every model in SpiceSharp: gain, voltages, speed, capacitances, operating points.
- A model MUST stay within the limits the datasheet guarantees, and SHOULD follow its typical curves. Curves are read by
  eye: to some 5 %.
- A diode's breakdown voltage is the one its datasheet guarantees. Real ones hold more.
- Parts of one type differ a lot, JFETs by a factor of ten. A model is one typical part, so a circuit that only works with
  it will not work on a board.
- No `RD` or `RS` in a JFET, and a MOSFET's `CGSO` and `CGDO` are per metre of its 100 µm channel (`170n` is 17 pF): see
  the comment in `SpiceModels`.
- After a change: `SpiceModelTests`, then the references and ngspice ([testing.md](testing.md#by-hand)).

## Transistors
At 25 °C. Gains in the table are the model's.

| Part | Datasheet | Fitted to | The model |
|---|---|---|---|
| 2N3904 | onsemi 2N3903/D rev. 9 | gain at 1 V (fig. 15), on voltages (17), output admittance (12), capacitances (3), limits for speed and storage | hFE 121 at 1 mA, 144 at 10 mA; V_BE 0.72 V at 10 mA; 330 MHz |
| 2N3906 | onsemi 2N3906/D rev. 4 | the same (fig. 13, 15, 10, 3) | hFE 145 at 1 mA, 147 at 10 mA; V_BE 0.74 V at 10 mA; 280 MHz |
| BC547B | onsemi BC546/D rev. 8 | table (B group), gain (fig. 1), on voltages (2), capacitances (5) | hFE 263 at 2 mA; V_BE 0.65 V; 300 MHz |
| BC549C | onsemi BC550/D rev. 6; C group's gain from BC546/D | table, transfer curve (fig. 2), output capacitance (5) | hFE 480 at 2 mA; V_BE 0.66 V; 290 MHz |
| BC557B | onsemi BC556B/D rev. 3 | table (B group), fig. 1, 2 and 5 | hFE 280 at 2 mA; V_BE 0.66 V; 310 MHz |
| 2N5088 | onsemi (Fairchild) 2N5088 | typical curves of gain, on and saturation voltage, capacitances, speed | hFE 551 at 0.1 mA, 598 at 1 mA; V_BE 0.635 V at 1 mA |
| J201 | onsemi MMBFJ201 rev. 5 (the same die) | transfer curve (fig. 5), capacitances (3) | I_DSS 0.63 mA, cutoff -0.8 V, 1.6 mS |
| 2N5457 | onsemi 2N5457/D rev. 6 | typical values of the table | I_DSS 3.0 mA, cutoff -2 V, 3.0 mS |
| MPF102 | onsemi MPF102/D rev. 3 | the middle of the table's ranges (2 to 20 mA), admittances (fig. 1 to 4) | I_DSS 6.3 mA, cutoff -2.5 V, 5.0 mS |
| J175 | Vishay 70257 rev. E | curves at a cutoff of 4.5 V | I_DSS 37 mA, cutoff 4.5 V |
| 2N7000 | onsemi 2N7000/NDS7002A rev. 11 | table, on-region and transfer curves (fig. 1, 5), capacitances (9) | 2.4 V at 1 mA, 1.2 Ω at 10 V, 320 mS, 24 pF |
| BS170 | onsemi BS170/MMBF170 rev. 9 | the same figures as the 2N7000 | as the 2N7000 |
| BS250 | Diodes Incorporated DS33014 rev. 3 (BS250P) | table | 2.3 V at 1 mA, 7.3 Ω at 10 V, 150 mS, 60 pF |

## Diodes and LEDs

| Part | Datasheet | Fitted to | The model |
|---|---|---|---|
| 1N4148 | onsemi 1N914/D rev. 6 | forward voltage (fig. 3 to 5), capacitance (7), recovery limit | 0.62 V at 1 mA, 0.75 V at 10 mA |
| 1N4001 | onsemi 1N4001/D rev. 18 | forward voltage (fig. 1), capacitance (3) | 0.79 V at 0.1 A, 0.92 V at 1 A |
| 1N5817 | onsemi 1N5817/D rev. 11 | forward voltage (fig. 7), capacitance (10) | 0.28 V at 0.1 A, 0.41 V at 1 A |
| 1N34A | BKC 1N34A | **limits only**: 1 V at 5 mA, leakage, 1 pF, 65 V | 0.30 V at 1 mA |
| LED, red | Kingbright WP7113ID | forward current against voltage | 1.9 V at 10 mA |
| LED, green | Kingbright WP7113GD | the same | 2.0 V at 10 mA |
| LED, blue | Kingbright WP7113QBC/D | the same | 3.3 V at 20 mA |

The bridge rectifiers use the 1N4001's values, with their own breakdown voltage.

## Tubes
All use Norman Koren's equations ("Improved Vacuum-Tube Models for SPICE Simulations", Glass Audio, 1996).

| Part | Parameters | Against the datasheet |
|---|---|---|
| 12AX7 (ECC83) | Koren's | 250 V, -2 V: 0.95 mA, 1.7 mS; Tung-Sol (1947) says 1.2 mA, 1.6 mS |
| 12AU7 (ECC82) | Koren's | 250 V, -8.5 V: 10.4 mA, 2.5 mS; Tung-Sol (1962) says 10.5 mA, 2.2 mS |
| 12AT7 (ECC81) | Koren's | 250 V, -2 V: 12.8 mA, 7.2 mS; Tung-Sol (1951) says 10 mA, 5.5 mS |
| EL84 (6BQ5) | ours, fitted to Philips, January 1969: plate curves and three operating points | 250 V, 250 V, -7.3 V: 48.5 mA, screen 5.5 mA, 11.5 mS; Philips says 48 mA, 5.5 mA, 11.3 mS |
| 6V6 | ours, fitted to Tung-Sol 6V6GTA, August 1956: plate curves and three operating points | 250 V, 250 V, -12.5 V: 45.8 mA, screen 3.8 mA, 4.2 mS; Tung-Sol says 45 mA, 4.5 mA, 4.1 mS |

## Where they fall short
- **Not in the datasheets**, so ordinary values: how long the 1N4001 takes to turn off (`TT`), the storage time of the BC
  types and the 2N5088 (`TR`), the capacitance of the red and blue LED, and the 1N34A's forward curve, of which only a
  limit is printed.
- The 2N5088 is faster than its curve below 1 mA, and the 2N3904's and 2N3906's gain falls less steeply above 50 mA.
- A pentode's plate resistance comes out too high (EL84: 140 kΩ instead of 38): Koren's equation lets the current hardly
  rise with the plate voltage.
- Temperature: everything is for 27 °C, the temperature the simulation runs at.

The op-amps, the regulators, the 555, the LM386, the zeners and the stand-ins for unknown parts are simple circuits and
round numbers of our own, not fitted to one type.
