# Formats

What CheeseBoard reads and writes, and what was considered. I = import, E = export. "Done" in the last column: it is built
(M0 to M11 are the milestones it came with).

| Format | I/E | Why | State |
|---|---|---|---|
| Native `.cheeseboard` (zip+JSON) | I/E | The project file | M0 (done) |
| **SPICE netlist** (`.cir`/`.net`) | E (I later) | "Standard netlist" #1: simulators, verification | M1 (E done) |
| **KiCad netlist** (`.net`, s-expr) | I/E | "Standard netlist" #2: PCB hand-off to KiCad; PerfCad has a reader and writer | done: opening one draws a schematic for it |
| SPICE models (`.lib`, `.mod`, `.subckt`) | I | Real-world parts from vendors | M6 (done) |
| KiCad symbol and footprint libraries (`.kicad_sym`, `.kicad_mod`) | I | A huge open library | M6 (done) |
| **STEP AP214** (`.step`) | E | 3D into CheeseCAD and every MCAD. Writable without OCCT, because board geometry is boxes, cylinders and extrusions: a small B-rep writer of our own | M7 (done: plain and detailed) |
| glTF 2.0 / GLB | E | Viewers, web, Blender; trivial from meshes | M4 (done) |
| STL, 3MF | E | Printing, CheeseCAD's other formats; meshes | M4 (done) |
| BOM (CSV) | E | Buying parts | M1 (done) |
| Printable layout (PDF/SVG, mirrored solder side) | E | Builders print it and solder from it | M3 (done: SVG at 1:1; PDF by printing it from a browser or Inkscape) |
| Gerber X2 + Excellon drill | E | Ordering PCBs | done: one zip; read back with gerbonara, no board ordered yet |
| KiCad schematic (`.kicad_sch`) | I (E later) | Import existing projects; the format is documented but large | not planned |
| KiCad PCB (`.kicad_pcb`) | E | Hand a placed board to KiCad to finish it | not planned |
| Specctra DSN/SES | E/I | Freerouting autorouting for PCB | done by the format; not tried with Freerouting itself yet |
| Falstad circuit text | I/E | Share with and import from CircuitJS; it's small and fun | Later (optional) |
| LTspice `.asc` (and `.asy` beside it) | I | Forum circuits for pedals and amps | done (M6) |
| DIYLC `.diy` | I | Community perfboard/stripboard layouts | Later (optional) |
| VRML `.wrl` / glTF component models | I | 3D models for parts (KiCad ships WRL+STEP; reading STEP needs a kernel, so meshes only) | not made: imported parts are plain boxes in 3D |
| EDIF, Protel netlist, IPC-2581, ODB++ | — | Later or never; Protel is cheap, since PerfCad has it | — |

**For the maturity goal (M0–M4):** native, SPICE netlist E, KiCad netlist I/E, BOM, printable layout, glTF/STL/3MF
E. All done. STEP for
CheeseCAD is done too (M7). KiCad schematic and PCB files are not planned (user decision, 2026-12-13).

## SPICE export
- Each part says how it is simulated (`Part.Spice`: kind and pins by name); files saved before that take it from
  the built-in part with the same id.
- GND is node 0; other nets keep their names reduced to letters, digits and `_` (`+9V` → `P9V`). A supply port
  named by a voltage gets a DC source to ground unless a source part already drives that net.
- Models ship in `CheeseBoard.Formats` (`SpiceModels`): common BJTs, JFETs, MOSFETs and diodes, LEDs by colour,
  zeners from their value (`5V1`), Koren tubes (12AX7/AT7/AU7, EL84, 6V6) and a generic op-amp. Model names that
  start with a digit get the device letter (`Q2N3904`), as vendor libraries do. Unknown parts get a generic model
  and a warning. What each model is fitted to: [models.md](models.md).
- Tests run every sample's netlist in SpiceSharp (SpiceSharp-Parser) and check the operating points.
  Expressions avoid dividing by a voltage (SpiceSharpBehavioral 3.2's derivative bug).

## Licensing of third-party parts
- KiCad libraries: CC-BY-SA 4.0 with a design exception. Redistributing converted parts inside a GPL-3.0 app is
  workable (CC-BY-SA 4.0 is one-way compatible with GPLv3), but needs attribution in THIRD-PARTY-NOTICES. The
  alternative is import on demand from the user's KiCad install, which avoids shipping them.
- Vendor SPICE models often have their own terms. We ship none: ours are fitted to datasheets ([models.md](models.md)),
  and users import the rest.
- SpiceSharp MIT, ngspice BSD-3: both fine.

## Native file format
See [architecture.md](architecture.md#native-file-format-cheeseboard): `.cheeseboard`, a zip of JSON with a schema
version and migrations.
