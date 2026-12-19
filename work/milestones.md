# Milestones

Planned 2026-12-13. Each milestone ends with something usable, its tests, docs kept true and a changelog; releases
when the user decides. **Maturity goal (end of M4):** draw a transistor class-A amp, a tube class-A amp and a JFET/BJT
vibrato, simulate them live, lay them out on a perfboard, export a 3D model (glTF/STL/3MF) and a SPICE and a KiCad
netlist. Not planned now: KiCad schematic/PCB import or export, a browser build, multi-user editing.

## M0: Foundations
- AOT exception (both PRs above).
- Projects: Formats, Simulation, and their test projects.
- **Port from PerfCad**, with tests:
  - geometry;
  - union-find connectivity;
  - netlist model;
  - s-expression reader and writer;
  - KiCad netlist import and export;
  - footprint and symbol generators;
  - value parsing (`4k7`, `100n`).

  Each port is adapted to the nanometre unit and the stable-ID model. PerfCad's UI is not ported.
- Document model skeleton, `IEdit` and `History`, native file format v1 with a migration framework, atomic save.
- **Spikes:**
  1. a SpiceSharp live loop running the class-A transistor amp in real time, with a pot changed while it runs;
  2. the Avalonia canvas drawing 10k items at 60 fps with themed colours;
  3. an OpenGL 3D control inside the suite window chrome.

  Each spike's result goes in `work/`.

## M1: Schematic editor
- Canvas framework, library panel (search, categories), placing parts, wiring with auto-junctions, net labels, power
  symbols, rotation and mirroring, moving with rubber-banding wires, copy and paste, properties panel (value,
  model, footprint per layout kind), annotation.
- Undo/redo, save and open, autosave and recovery, recent files.
- ERC panel and canvas markers.
- Export: SPICE netlist, KiCad netlist, BOM (CSV). CLI: `check`, `netlist`, `bom`.
- Built-in parts for the goal: R, C (film, ceramic, electrolytic), L, pots and trimmers, diodes, LEDs, BJTs, JFETs,
  op-amps, tubes (triode/pentode), transformers, switches, jacks, batteries and supplies.
- **Exit:** all three goal circuits can be drawn, pass ERC, and export netlists that ngspice runs.

## M2: Live simulation
- SpiceSharp engine, live loop, and the simulation sanity checks.
- Voltage colouring, current dots, hover readouts, clickable switches, draggable pots, signal generator and scope
  parts, a scopes panel with several probes, plus pause, speed and reset.
- Device models: ideal and real parts from M1. Koren 12AX7, 12AU7, EL84 and 6V6. Output transformer.
- Validation tests: analytic circuits, plus the three goal circuits compared against stored ngspice waveforms.
- CLI: `simulate --time 50ms --probe ... --csv`.
- **Exit:** all three goal circuits run live and match the reference waveforms within tolerance.

## M3: Perfboard layout
- The layout kind framework and the perfboard kind (ported PerfCad model and router, rebuilt UI on the canvas
  framework).
- Board spec (size, pitch, hole style), unplaced tray, place, drag, rotate and lock, quick place and auto layout,
  manual traces, bridges and jumpers, autorouter that keeps manual work, ratsnest, and a nets panel.
- Schematic ↔ layout sync, layout DRC, and several layouts per schematic.
- Realistic artwork: colour bands from value and tolerance, upright or flat resistors, electrolytic polarity,
  IC pin 1, and tube sockets.
- Printable top view and mirrored solder side (SVG/PDF, 1:1 scale).
- **Exit:** all three goal circuits are laid out and routed with zero DRC errors, and the printout is usable for
  soldering.

## M4: 3D and the maturity goal
- 3D generators for the board (holes, copper pads, traces) and for every built-in package (axial, radial, DIP,
  TO-92, TO-220, pots, jacks, tubes, transformers).
- 3D view tab, plus glTF/GLB, STL and 3MF export. CLI: `export --3d`.
- The end-to-end goal test runs in CI: open the sample projects, check, simulate, export the netlists and 3D.
- **Exit:** the maturity goal is met. Suggested: icon (`design-icon`), README, first preview release.

## M4.5: Input devices (done)
Every part a person operates on the real thing can be operated in the simulation (asked for by the user after the EA
Tremolo, 2026-12-15).
- **Pot tapers:** linear (B), log (A) and reverse-log (C), set in the properties and read from values like `A100k`
  and `C100k`. The position stays the knob's rotation; the taper maps it to the resistance, the same in the live
  simulation, Listen and the SPICE export. Files without a taper stay linear.
- **More controls:** momentary push buttons (held while pressed, normally open or closed), DPDT and 3PDT foot switches
  (one control for all poles), rotary switches, dual-gang pots, trimmers.
- **Sensors as knobs:** an LDR by light and a thermistor by temperature.
- **Signal sources while running:** amplitude, frequency and waveform change without a restart.
- Each of them has a symbol, a footprint and a 3D body, works on the drawing and in the Controls panel, and keeps its
  position with "Save positions".
- **Exit:** the EA Tremolo has its real pots (SPEED C100k, VOL A100k), with SPEED spread evenly over the knob, and its
  foot switch; a test operates every input device during a run.

## After that (order to be confirmed)
| # | Milestone | Highlights |
|---|---|---|
| M5 | Scripting (done) | Roslyn host, public API, parts made and programmed by scripts, macros, trust by the text of a script ([scripting.md](../docs/scripting.md)) |
| M6 | Library and snippets (done) | Snippets (sub-schematic plus layout fragments), KiCad `.kicad_sym`/`.kicad_mod` import, SPICE model import, user library manager, schematic tidy/auto-layout (PerfCad's drafter) |
| M7 | STEP export (done) | Our own AP214 B-rep writer for extrusions and bodies of revolution, checked with CheeseCAD's kernel (OpenCASCADE). Two forms: plain for enclosures (board outline and part bodies), and detailed (the hole grid, leads, solder and wires too) |
| M8 | Stripboard (done) | Strips, track cuts, wire links, a stripboard placer and router. Falstad and DIYLC import were optional and are not made |
| M9 | Breadboard (done) | Rows and rails, ICs straddling the gap, colour-coded jumpers, a breadboard router |
| M10 | Analyses and audio (done) | Frequency response, DC sweep, the circuit at rest; WAV and test sounds in through the circuit; LTspice `.asc` import (came with M6). No ngspice engine: our results match it (see architecture), so it would add a native library and nothing else |
| M11 | PCB (done) | Layers, pads, tracks, vias, zones, clearance DRC, Gerber X2 and Excellon, Specctra DSN/SES for Freerouting |
