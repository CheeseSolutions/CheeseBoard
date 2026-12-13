# Plan: architecture and milestones (draft, 2026-12-13)

Step 2 of the initial task. Built on `work/research.md` and the user's answers recorded there. Once agreed, the
architecture moves to `docs/architecture.md`, the formats to `docs/formats.md` and the milestones to
`docs/milestones.md`, and this file is pruned.

## Goals and non-goals
- **Maturity goal (end of M4):** draw a transistor class-A amp, a tube class-A amp and a JFET/BJT vibrato. Simulate
  them live, lay them out on a perfboard, and export a 3D model (glTF/STL/3MF) plus a SPICE and a KiCad netlist.
- **After the goal:** Roslyn scripting, snippets and library imports, STEP export, stripboard, breadboard, SPICE
  analyses and audio, and PCB.
- **Not planned now:** KiCad schematic/PCB import or export, a browser build, multi-user editing.

## Architecture
### Projects
```
CheeseBoard.App ───┬──► CheeseBoard.Simulation ──► CheeseBoard.Core
CheeseBoard.Cli ───┤──► CheeseBoard.Formats ─────► CheeseBoard.Core
                   └──► CheeseBoard.Scripting ───► CheeseBoard.Core   (M5)
```
| Project | Contents | Dependencies |
|---|---|---|
| `CheeseBoard.Core` | Document model, edits and history, library and part definitions, connectivity and netlist derivation, schematic ↔ layout sync, checks (ERC/DRC), layout kinds, placers and routers, 3D model generation (meshes), the native file format | none beyond the BCL |
| `CheeseBoard.Formats` | Importers and exporters behind `IImporter`/`IExporter`: SPICE netlist, KiCad netlist, glTF/STL/3MF, BOM, printable layout (SVG/PDF); later STEP, Gerber, KiCad libraries, LTspice, DIYLC, Falstad | Core |
| `CheeseBoard.Simulation` | `ISimulationEngine`, the SpiceSharp adapter, device models (incl. Koren tubes as behavioural sources), the live simulation loop, probes and scopes | Core, SpiceSharp (MIT), SpiceSharpBehavioral |
| `CheeseBoard.Scripting` (M5) | The Roslyn host and the public scripting API (part behaviours, parametric footprints and 3D, macros) | Core, Simulation, Roslyn |
| `CheeseBoard.App` | Avalonia UI: shell, canvas framework, schematic and layout editors, simulation overlays, 3D view | everything above |
| `CheeseBoard.Cli` | `cheeseboard check / netlist / export / simulate` over the same API (also the end-to-end test of the goal) | Core, Formats, Simulation |

Each project with logic gets a test project (`tests/`). Dependencies point inward; the Core never knows about the
UI or a file format other than its own.

### Units and geometry
- Internal length unit: integer **nanometres** (`long`), as KiCad does. This makes it exact for both 0.1" and metric
  grids, with no float drift in comparisons.
- Grid layouts (perfboard, stripboard, breadboard) also use integer hole coordinates (PerfCad's `GridPoint`). The
  grid pitch per board (2.54 mm default) converts between the two.
- Schematic grid: 1.27 mm (50 mil), with pins snapped to it.

### Document model
```
Project
├── Library            embedded copies of every part used (self-contained file)
├── Schematic          single sheet now; hierarchical sheets later
│   ├── Components     Id (GUID), PartRef, Designator, Values, Position, Rotation, Mirror
│   ├── Wires, Junctions, NetLabels, PowerSymbols, Texts
│   └── (Nets)         derived, never stored
├── Layouts[]          Id, Name, Kind (Perfboard | Stripboard | Breadboard | Pcb), BoardSpec
│   ├── Placements     ComponentId → footprint variant, position, rotation, side, locked
│   ├── Connections    kind-specific: traces, solder bridges, jumpers, track cuts, wire links, pcb tracks/vias
│   └── Annotations    texts, dimensions
└── SimulationSetup    probes, scopes, interactive controls (switch states, pot positions), sources
```
- **Immutable records** with immutable collections (structural sharing), as in PerfCad. An edit is a pure function
  `Project → Project`, described by an `IEdit` with a name for the undo menu. `History` keeps the snapshots and merges
  drags into one step.
- **Stable IDs everywhere.** Layouts and simulation refer to `ComponentId` and `PinRef(ComponentId, PinNumber)`,
  never to designators. Designators are annotation, and renaming R3 breaks nothing.
- **Derived data is cached per snapshot** (connectivity, nets, ratsnest, diagnostics). Because snapshots are
  immutable, the cache key is the snapshot reference.

### Schematic ↔ layout sync
- After every schematic edit, each layout computes a `SchematicDiff`: components added, removed, part or footprint
  changed, and pins re-netted.
- Rules: added parts go to the layout's "unplaced" tray. Removed parts leave the board, and their now-dangling wires
  are flagged, not deleted. Re-netted pins make the affected connections show up as errors in the layout's DRC
  and ratsnest.
- Layouts never change the schematic. Pin and gate swaps and back-annotation (designator renumbering by board
  position) are explicit commands.

### Library and parts
- A **part** = metadata (name, category, keywords), parameters (value with E-series and tolerance, power rating,
  pinout variant), a **symbol**, **footprints** keyed by layout kind, **artwork** for each footprint, a **3D model**
  and a **simulation model** (ideal, or a SPICE model/subcircuit).
- Most symbols, footprints, artwork and 3D models come from **parametric generators** in code. They are ported and
  extended from PerfCad: axial standing/flat at different spans, radial, DIP-n, TO-92 with pinout variants, TO-220,
  pots, jacks, tube sockets (noval/octal), transformers, headers and terminals. Data parts are JSON that names a
  generator plus parameters, or gives explicit geometry.
- Three sources: built in, user library (`AppPaths` data folder), and embedded in the project. The project copy
  always wins, so a file opens identically everywhere.
- **Real-world parts** carry a SPICE model (2N3904, BC549, J201, 2N5457, TL072, 12AX7, EL84, ...). **Ideal parts**
  carry an ideal model. One symbol can offer both ("ideal op-amp" or "TL072").

### Checks
`ICheck` produces `Diagnostic(severity, code, message, refs)`. Diagnostics are shown in a panel, on the canvas, and
from `cheeseboard check`. Severity can be overridden per project.
- **ERC (M1):** floating or unconnected pins, single-pin nets, a net with several outputs or power sources shorted,
  power pins not connected, a missing value or model, duplicate designators, components with no footprint for a
  layout kind.
- **Layout DRC (M3):** unrouted nets, shorts, hole conflicts, overlapping parts, off-board parts, lead-span
  violations, and the layout's netlist differing from the schematic.
- **Simulation sanity (M2):** nodes with no DC path to ground, a voltage-source loop, overdriven parts (power
  dissipation against the rating, shown live).

### Simulation
- `ISimulationEngine` takes a **simulation netlist**: the derived nets plus each part's model, compiled into the
  engine's circuit. It exposes `Step(dt)`, `SetParameter(componentId, name, value)` (a pot, a switch) and reading of
  node voltages and branch currents.
- **SpiceSharp** is the first engine. Tubes use Koren triode/pentode equations as behavioural sources, and output
  transformers use coupled inductors.
- **Live loop** on a background thread. It advances the transient in chunks paced to wall-clock time with a speed
  factor (Falstad-style), publishes an immutable frame (voltages, currents, time) about 60 times a second, and takes
  parameter changes between chunks. The UI draws voltage colours on wires, animated current dots and live readouts,
  and **scopes** (ring buffers per probe) in a dockable panel.
- Changing the circuit restarts the engine from the new netlist, keeping the time base and the scopes.
- An optional ngspice engine (AC/Bode, `.op`, sweeps) comes in M10. Until then, ngspice output stored in test data
  validates SpiceSharp.
- **Risk:** SpiceSharp's transient analysis expects a fixed stop time, so an endless, interruptible, parameter-changing
  loop has to be proven first (spike in M0). The fallback is our own stepping loop over SpiceSharp's device
  behaviours.

### Layout kinds
`ILayoutKind` defines a board's spec (grid or free), connection types, rules (DRC), the placer and router it offers,
its renderer, and its 3D construction.
- **Perfboard (M3):** PerfCad's model. Bottom bare-wire traces and solder bridges, top jumpers, the grid A*
  autorouter with rip-up, auto layout search, and a mirrored solder-side view with hole labels.
- **Stripboard (M8)**, **Breadboard (M9)**, **PCB (M11):** each brings its own connection model and router (see
  research).

### Rendering and UI
- The **shell** is the suite template's `MainWindow` with documents as tabs (Schematic, "Perfboard 1", "3D", ...)
  and dockable panels: library, properties, checks, nets, scopes.
- A **canvas framework** shared by every 2D editor: a custom Avalonia control drawing straight to `DrawingContext`
  (Skia underneath), with pan and zoom, grids, hit testing, selection, and tools as state machines (place, wire, move,
  route). Scene items are built from the immutable snapshot, so redraws are cheap and the code has no view-model
  per wire. Colours come from the theme, as the rules require. Part artwork is generated, not stored as bitmaps.
- **3D view:** OpenGL through Avalonia's `OpenGlControlBase` with Silk.NET (CheeseCAD's choice, so we can share
  experience). It shows orbit, pan and zoom over the mesh that the Core generates.
- View-models with compiled bindings wrap panels and dialogs. The canvases are not MVVM-per-item.

### Native file format (`.cheeseboard`)
- A zip containing `manifest.json` (format and schema version, app version), `schematic.json`,
  `layouts/<id>.json`, `library/<part>.json`, `simulation.json` and, from M5, `scripts/`.
- System.Text.Json with source generation (kept even without AOT: fast and explicit). Each schema version has a
  migration step, and stored sample files from every version are tested to open.
- Atomic save, autosave to the cache folder every few minutes, and an offer to recover on the next start after a
  crash.

### Scripting (M5)
- Roslyn C# scripts against a small, versioned public API (`CheeseBoard.Scripting.Api`). Uses:
  - **part behaviours** for the simulator, such as a custom device, a digital block or an LFO chip;
  - **parametric generators** for symbols, footprints, artwork and 3D;
  - **macros** for automation, like CheeseCAD's API.
- Scripts are compiled once and cached by content hash. Scripts in someone else's project file run only after the
  user trusts that file, because a script is code with full user rights.
- The API is LGPL or MIT with a GPLv3 §7 exception in the host (hub ADR 0002), so scripts and part packs can be
  under any licence.

### Native AOT exception
The user chose Roslyn scripting over AOT. CheeseBoard therefore publishes like CheeseCAD: self-contained, no
trimming, no ReadyToRun at first (measure it). This is done in M0 as two PRs:
- **CheeseBoard:** `PublishAot` off, a `cheese.json` exception with the reason, a new size budget after a
  measurement, and the CLAUDE.md rule "Compiled bindings only: the app is Native AOT" reworded (compiled bindings
  stay the rule).
- **CheeseHub:** the app profile `docs/apps/cheeseboard.md` (exceptions) and an entry in `work/decisions.md`.

## Milestones
Each milestone ends with something usable, its tests, docs kept true, and a changelog. Releases happen when the user
decides. A first preview release is suggested after M4.

### M0: Foundations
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

### M1: Schematic editor
- Canvas framework, library panel (search, categories), placing parts, wiring with auto-junctions, net labels, power
  symbols, rotation and mirroring, moving with rubber-banding wires, copy and paste, properties panel (value,
  model, footprint per layout kind), annotation.
- Undo/redo, save and open, autosave and recovery, recent files.
- ERC panel and canvas markers.
- Export: SPICE netlist, KiCad netlist, BOM (CSV). CLI: `check`, `netlist`, `bom`.
- Built-in parts for the goal: R, C (film, ceramic, electrolytic), L, pots and trimmers, diodes, LEDs, BJTs, JFETs,
  op-amps, tubes (triode/pentode), transformers, switches, jacks, batteries and supplies.
- **Exit:** all three goal circuits can be drawn, pass ERC, and export netlists that ngspice runs.

### M2: Live simulation
- SpiceSharp engine, live loop, and the simulation sanity checks.
- Voltage colouring, current dots, hover readouts, clickable switches, draggable pots, signal generator and scope
  parts, a scopes panel with several probes, plus pause, speed and reset.
- Device models: ideal and real parts from M1. Koren 12AX7, 12AU7, EL84 and 6V6. Output transformer.
- Validation tests: analytic circuits, plus the three goal circuits compared against stored ngspice waveforms.
- CLI: `simulate --time 50ms --probe ... --csv`.
- **Exit:** all three goal circuits run live and match the reference waveforms within tolerance.

### M3: Perfboard layout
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

### M4: 3D and the maturity goal
- 3D generators for the board (holes, copper pads, traces) and for every built-in package (axial, radial, DIP,
  TO-92, TO-220, pots, jacks, tubes, transformers).
- 3D view tab, plus glTF/GLB, STL and 3MF export. CLI: `export --3d`.
- The end-to-end goal test runs in CI: open the sample projects, check, simulate, export the netlists and 3D.
- **Exit:** the maturity goal is met. Suggested: icon (`design-icon`), README, first preview release.

### After the goal (order to be confirmed then)
| # | Milestone | Highlights |
|---|---|---|
| M5 | Scripting | Roslyn host, public API, script-defined parts and generators, macros, trust prompts |
| M6 | Library and snippets | Snippets (sub-schematic plus layout fragments), KiCad `.kicad_sym`/`.kicad_mod` import, SPICE model import, user library manager, schematic tidy/auto-layout (PerfCad's drafter) |
| M7 | STEP export | Our own AP214 B-rep writer for boxes, cylinders and extrusions, checked by import into CheeseCAD |
| M8 | Stripboard | Strips, track cuts, wire links, a stripboard placer and router, Falstad and DIYLC import (optional) |
| M9 | Breadboard | Rows and rails, ICs straddling the gap, colour-coded jumpers, a breadboard router |
| M10 | Analyses and audio | Optional ngspice engine: `.op`, AC/Bode, sweeps; WAV in and out through the circuit; LTspice `.asc` import |
| M11 | PCB | Layers, pads, tracks, vias, zones, clearance DRC, Gerber X2 and Excellon, Specctra DSN/SES for Freerouting |

## Open points (defaults, unless you object)
1. **Single schematic sheet** until after the goal; hierarchical sheets later.
2. **SpiceSharp first**, with ngspice optional later (M10). Its native library would be loaded at runtime, if
   present or bundled.
3. **Tabs plus dockable panels.** A docking library (for example Dock.Avalonia, MIT) is evaluated in M1 against the
   suite theme.
4. **Built-in parts generated in code**, with no shipped KiCad libraries (avoids CC-BY-SA notices until M6).
5. **Sample projects** for the three goal circuits live in `samples/` and double as end-to-end tests.
