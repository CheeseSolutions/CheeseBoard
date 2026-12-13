# Formats

What CheeseBoard reads and writes, and when. I = import, E = export. Status: *planned* until the milestone lands.

| Format | I/E | Why | When |
|---|---|---|---|
| Native `.cheeseboard` (zip+JSON) | I/E | The project file | M0 |
| **SPICE netlist** (`.cir`/`.net`) | E (I later) | "Standard netlist" #1: simulators, verification | M1 |
| **KiCad netlist** (`.net`, s-expr) | I/E | "Standard netlist" #2: PCB hand-off to KiCad; PerfCad has a reader and writer | M1 |
| SPICE models (`.lib`, `.mod`, `.subckt`) | I | Real-world parts from vendors | M6 |
| KiCad symbol and footprint libraries (`.kicad_sym`, `.kicad_mod`) | I | A huge open library | M6 |
| **STEP AP214** (`.step`) | E | 3D into CheeseCAD and every MCAD. Writable without OCCT, because board geometry is boxes, cylinders and extrusions: a small B-rep writer of our own | M7 |
| glTF 2.0 / GLB | E | Viewers, web, Blender; trivial from meshes | M4 |
| STL, 3MF | E | Printing, CheeseCAD's other formats; meshes | M4 |
| BOM (CSV) | E | Buying parts | M1 |
| Printable layout (PDF/SVG, mirrored solder side) | E | Builders print it and solder from it | M3 |
| Gerber X2 + Excellon drill | E | Ordering PCBs | M11 |
| KiCad schematic (`.kicad_sch`) | I (E later) | Import existing projects; the format is documented but large | not planned |
| KiCad PCB (`.kicad_pcb`) | E | Hand a placed board to KiCad to finish it | not planned |
| Specctra DSN/SES | E/I | Freerouting autorouting for PCB | M11 |
| Falstad circuit text | I/E | Share with and import from CircuitJS; it's small and fun | M8 (optional) |
| LTspice `.asc` | I | Forum circuits for pedals and amps | M10 |
| DIYLC `.diy` | I | Community perfboard/stripboard layouts | M8 (optional) |
| VRML `.wrl` / glTF component models | I | 3D models for parts (KiCad ships WRL+STEP; reading STEP needs a kernel, so meshes only) | M6 |
| EDIF, Protel netlist, IPC-2581, ODB++ | — | Later or never; Protel is cheap, since PerfCad has it | — |

**For the maturity goal (M0–M4):** native, SPICE netlist E, KiCad netlist I/E, BOM, printable layout, glTF/STL/3MF
E. STEP for CheeseCAD follows in M7. KiCad schematic and PCB files are not planned (user decision, 2026-12-13).

## Licensing of third-party parts
- KiCad libraries: CC-BY-SA 4.0 with a design exception. Redistributing converted parts inside a GPL-3.0 app is
  workable (CC-BY-SA 4.0 is one-way compatible with GPLv3), but needs attribution in THIRD-PARTY-NOTICES. The
  alternative is import on demand from the user's KiCad install, which avoids shipping them.
- Vendor SPICE models often have their own terms. Ship only the ones that allow it; let users import the rest.
- SpiceSharp MIT, ngspice BSD-3: both fine.

## Native file format
See [architecture.md](architecture.md#native-file-format-cheeseboard): `.cheeseboard`, a zip of JSON with a schema
version and migrations.
