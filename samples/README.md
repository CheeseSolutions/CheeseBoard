# Sample circuits

Open them in CheeseBoard (File → Open, or the ribbon's **Examples** menu, which opens a copy).

| File | What |
|---|---|
| `starter.cheeseboard` | A 9 V source, a resistor divider and an LED with its series resistor |
| `class-a-transistor.cheeseboard` | A 2N3904 common-emitter stage: divider bias, bypassed emitter, coupling caps |
| `class-a-tube.cheeseboard` | Half a 12AX7 as a common-cathode stage at 250 V, cathode bypassed |
| `vibrato.cheeseboard` | A BJT phase-shift LFO (RATE) sweeping two JFET-tuned phase-shift stages; DEPTH and BIAS pots (BIAS starts at 0.4, the JFETs' sweet spot) |
| `tremolo.cheeseboard` | The EA Tremolo (v4): a 2N5457 buffer into a 2N5088 gain stage, and an LFO varying its gain through a second 2N5457; SPEED, DEPTH and VOL pots, and a switch that stops the LFO. Pots are linear here: the real SPEED is reverse-log (C100k), VOL log (A100k) |

They are drawn in code (`tests/CheeseBoard.Core.Tests/Samples/SampleProjects.cs`), and a test checks that every file
opens and is wired as drawn, and the Formats tests run each one's SPICE netlist and check its bias points. After a change to the drawings or the file format, rewrite them with
`CHEESEBOARD_WRITE_SAMPLES=1 dotnet test`.
