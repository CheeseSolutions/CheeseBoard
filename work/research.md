# Research: reliability, extensibility, formats (draft, 2026-12-13)

Step 1 of the initial task in `work/initial-brief.md`. This is a draft: the open questions at the end come before any
decision. The architecture and milestones (`work/plan.md`) follow once they are answered.

## Constraints that shape everything
- **Native AOT** (suite standard, `docs/standards/coding.md` in the hub): no runtime code generation and no
  reflection-based serializers. That rules out Roslyn scripting, which is what CheeseCAD uses, so "programmable
  components" need a different answer (see Extensibility).
- **GPL-3.0-or-later**: libraries must be GPL-compatible (MIT, BSD, Apache-2.0, LGPL linked dynamically). A plugin SDK
  would be LGPL or MIT, and the host adds a GPLv3 §7 exception (hub ADR 0002).
- **Size budget** of about 52 MB on linux-x64 (`cheese.json`). Bundling OCCT the way CheeseCAD does (about 66 MB) is
  out. ngspice as a shared library (a few MB) fits.
- **CheeseCAD imports STEP/BREP** (and exports STL/3MF/STEP). Today, STEP is the only format that goes straight into
  CheeseCAD.

## Prior art (what to learn from)
| Tool | Lesson for CheeseBoard |
|---|---|
| **PerfCad** (yours, `~/Development/PerfCad`, about 11k lines, .NET/Avalonia/AOT) | Already has most of the perfboard half: immutable project tree, snapshot undo, parametric footprints, KiCad/Protel netlist import and export, connectivity (union-find), ratsnest, DRC, grid A* autorouter with jumpers, auto layout search, schematic editor, solder-side view. Its principles (domain first, immutable documents, grid native, AOT safe) fit CheeseBoard. |
| KiCad | The reference open format family (s-expressions, documented since v6) and the largest open libraries (symbols, footprints, 3D models; CC-BY-SA 4.0 with an exception for designs that use them). Also shows the schematic ↔ board sync problem, handled by annotation and "update PCB from schematic". |
| Falstad CircuitJS | The UX target for simulation: it runs all the time, you click switches and drag pots, current dots and voltage colours sit on the schematic, and scopes show the waveforms. Under the hood it is a simple MNA engine with a fixed timestep, not SPICE accuracy. Its text export format is tiny and documented by its source. |
| Fritzing | The breadboard view as a separate layout of the same netlist: proof that several layouts per schematic work and that hobbyists like it. Its parts are CC-BY-SA, with SVG views per layout type. |
| DIYLC, VeeCAD | What pedal and amp builders actually use for perfboard and stripboard: track cuts, wire links, component art drawn to look like the real part (colour bands, upright resistors). DIYLC's `.diy` files (XML) are a big community library of layouts. |
| LTspice, Qucs-S, ngspice | Vendor SPICE models (`.lib`, `.mod`, `.subckt`) are the real currency for "real-world components". LTspice `.asc` files are a common way to share circuits on pedal and amp forums. |
| Freerouting | The open PCB autorouter (GPL, Java). Its interface is Specctra DSN in and SES out. It suits PCBs, but not perfboard or stripboard. |

## Reliability
1. **One source of truth, derived views.** The schematic owns components, pins and nets. Each layout (perfboard,
   stripboard, breadboard, PCB) refers to schematic components by stable IDs (GUIDs, not designators) and owns only
   physical facts: placement, footprint variant, wires and cuts. The netlist, ratsnest, checks and simulator input
   are all computed from the document, never stored twice.
2. **Explicit sync between the schematic and its layouts.** A schematic edit gives each layout a diff (added,
   removed, re-netted parts) that it applies by rules, keeping everything it can. A layout never edits the schematic
   behind your back. Pin swaps and back-annotation are explicit commands.
3. **Immutable document and commands.** Every edit is a command that produces a new document (the PerfCad model).
   Undo is free, automation such as the autorouter and auto layout can try variants without risk, and rendering and
   the simulator read consistent snapshots on other threads.
4. **A robust file format.** One zip of JSON (`.cheeseboard`: manifest with a schema version, the schematic, one file
   per layout, and an embedded copy of every library part used, so a file always opens the same way). Explicit
   migrations per schema version, tested against stored sample files from every version. Atomic save (write to a temp
   file, then rename), periodic autosave to `AppPaths` cache, and crash recovery on next start.
5. **A headless Core and CLI.** Everything except the drawing runs in `CheeseBoard.Core`, so tests and the CLI drive
   it: `cheeseboard check`, `netlist`, `export-3d`, `simulate`. This also makes the maturity goal scriptable as an
   end-to-end test.
6. **Testing strategy.**
   - Golden-file tests for every exporter (netlists, Gerber, STEP, glTF), plus round trips for every importer.
   - Simulator tests against known analytic results (RC, RLC, divider, diode clipper) and against ngspice output
     for reference circuits. These include the two maturity circuits.
   - Property tests for routing and connectivity: a routed board's connectivity equals the netlist, with no shorts.
   - Snapshot rendering tests (PerfCad's snapshot tool shows the way).
   - Determinism: the same input and seed give the same layout, so auto layout results can be reproduced.
7. **Defensive importers.** External files are untrusted. Import parses into a separate model with per-item
   warnings ("footprint X not found, using a generic box") and never half-applies.

## Extensibility
### The component library as data
A library part is a single JSON file that bundles:
- **Symbol**: pins, graphics, alternative styles (IEC/ANSI resistor).
- **Footprints per layout type**: perfboard/breadboard (lead spacing, standing or flat) and PCB (pads). Most of
  them come from **parametric generators** (axial resistor at 7.62/10.16 mm, DIP-n, TO-92 pinouts, radial cap Ø/pitch)
  rather than hand-drawn files. PerfCad already has these.
- **Visual art**: colour bands from the value, electrolytic sleeves, IC markings. This is generated from the
  parameters too.
- **3D model**: generated parametrically for the common packages (the way KiCad does it with CadQuery), or a mesh
  file.
- **Simulation model**: either *ideal* (R, C, L, ideal op-amp, ideal switch) or *real* (a SPICE `.model`/`.subckt`:
  2N3904, J201, TL072, 12AX7 Koren model, LDR/lamp for a Univibe). Parameters include tolerance and power rating
  for checks.

User libraries live in `AppPaths` data, project parts are embedded in the file, and built-in parts ship with the app.

### "Programmable" components under Native AOT
Options, cheapest first:
1. **SPICE subcircuits plus behavioural sources** (`B` sources and expressions): covers about 90% of the "complex
   part" cases (op-amp macromodels, LDR, lamp thermal lag, tubes, LFOs) and works with any SPICE engine.
2. **Our own small expression or behaviour language**, interpreted. It is AOT safe and sandboxed, and can drive
   interactive parts such as a 7-segment display or an LED's brightness.
3. **An embedded interpreter**: Lua through a native library (NLua/KeraLua is P/Invoke, AOT safe but adds a
   native dependency), or a pure C# interpreter. Many of these (MoonSharp, Jint) lean on reflection, so each one
   needs an AOT spike.
4. **WebAssembly plugins** (Wasmtime .NET): sandboxed and language-agnostic, but it brings a native runtime of
   about 10–20 MB.
5. **Digital parts** (555, logic, microcontroller-lite): a C# behaviour interface for built-ins, with mixed-signal
   handled by the simulator (ngspice has XSPICE digital).

**Recommendation:** go data-first (1 and 2) and keep a C# `IComponentBehaviour` interface for parts shipped with the
app. Decide on 3 or 4 only when a concrete part needs it.

### Other extension points (internal interfaces, plugin-ready later)
`IImporter`/`IExporter` (format registry), `ILayoutKind` (perfboard, stripboard, breadboard, PCB: grid, layers, rules,
renderer), `IRouter`/`IPlacer`, `ICheck` (ERC/DRC rules), `ISimulationEngine`. Snippets are just saved sub-schematics
with their own layout fragments (a "snippet" placed on a perfboard can bring its proven sub-layout).

## Simulation
| Option | Pros | Cons |
|---|---|---|
| **SpiceSharp** (MIT, managed C#, v3.2) | No native dependency; we can drive it step by step from C#, which suits interactive use; it has BJT, JFET, MOSFET and diode models and a SPICE parser (SpiceSharpParser). | Native AOT and trimming compatibility not confirmed (needs a spike); slower than ngspice; no XSPICE/digital. |
| **ngspice shared library** (BSD-3) | The reference engine: accurate, broad model support (vendor models, XSPICE digital, OSDI/Verilog-A), background thread with halt/alter/resume. | Native library per RID (packaging); interactive tweaks go through commands (`alter`) and are coarser; a crash in it takes the app down. |
| **Our own MNA engine (Falstad style)** | Full control of the real-time loop, current animation and interactive parts; simple. | We would own convergence and device models: a large and risky effort for accurate BJT, JFET and tube behaviour. |

**Leaning:** spike SpiceSharp under AOT first. If it works, use it as the interactive engine behind an
`ISimulationEngine` interface (real-time transient, Falstad-style UI, with scope and probe). Add ngspice as an
optional "accurate/offline" engine (AC sweep, Bode plot, `.op`) later, which also validates SpiceSharp in tests.
For pedals and amps, an **audio path** is a strong feature: feed a WAV or a test tone through the circuit and play
or plot the output (see the questions).

## Layout kinds and routing
- **Perfboard**: PerfCad's model (bottom bare-wire traces, solder bridges, top jumpers) and grid A* autorouter.
- **Stripboard/veroboard**: the strips are fixed copper, so routing means placing parts across strips, adding track
  cuts and wire links. This is a different optimisation (VeeCAD-style) from perfboard routing and needs its own
  `IRouter`.
- **Breadboard**: fixed 5-hole rows plus power rails. Placement means straddling the gap with ICs, and routing means
  jumper wires (colour-coded). Again its own router.
- **PCB**: layers, pads, traces, vias, copper zones, DRC with clearances. The autorouter could be our own, or
  delegated to Freerouting via DSN/SES (an external tool the user installs, not bundled). This is the largest layout
  kind by far.

## Formats
Ranked by value toward the goal, using **I** for import and **E** for export.

| Format | I/E | Why | Effort |
|---|---|---|---|
| Native `.cheeseboard` (zip+JSON) | I/E | The project file | core |
| **SPICE netlist** (`.cir`/`.net`) | E (I later) | "Standard netlist" #1: simulators, verification | S |
| **KiCad netlist** (`.net`, s-expr) | I/E | "Standard netlist" #2: PCB hand-off to KiCad; PerfCad has a reader and writer | S |
| SPICE models (`.lib`, `.mod`, `.subckt`) | I | Real-world parts from vendors | M |
| KiCad symbol and footprint libraries (`.kicad_sym`, `.kicad_mod`) | I | A huge open library | M |
| **STEP AP214** (`.step`) | E | 3D into CheeseCAD and every MCAD. Writable without OCCT, because board geometry is boxes, cylinders and extrusions: a small B-rep writer of our own | M–L |
| glTF 2.0 / GLB | E | Viewers, web, Blender; trivial from meshes | S |
| STL, 3MF | E | Printing, CheeseCAD's other formats; meshes | S |
| BOM (CSV) | E | Buying parts | S |
| Printable layout (PDF/SVG, mirrored solder side) | E | Builders print it and solder from it | S–M |
| Gerber X2 + Excellon drill | E | Ordering PCBs | M |
| KiCad schematic (`.kicad_sch`) | I (E later) | Import existing projects; the format is documented but large | L |
| KiCad PCB (`.kicad_pcb`) | E | Hand a placed board to KiCad to finish it | L |
| Specctra DSN/SES | E/I | Freerouting autorouting for PCB | M |
| Falstad circuit text | I/E | Share with and import from CircuitJS; it's small and fun | S |
| LTspice `.asc` | I | Forum circuits for pedals and amps | M |
| DIYLC `.diy` | I | Community perfboard/stripboard layouts | M |
| VRML `.wrl` / glTF component models | I | 3D models for parts (KiCad ships WRL+STEP; reading STEP needs a kernel, so meshes only) | M |
| EDIF, Protel netlist, IPC-2581, ODB++ | — | Later or never; Protel is cheap, since PerfCad has it | — |

**Proposed for the maturity goal:** native, SPICE netlist E, KiCad netlist I/E, STEP E, glTF/STL E, BOM, and a
printable layout. Everything else comes after the goal.

## Licensing of third-party parts
- KiCad libraries: CC-BY-SA 4.0 with a design exception. Redistributing converted parts inside a GPL-3.0 app is
  workable (CC-BY-SA 4.0 is one-way compatible with GPLv3), but needs attribution in THIRD-PARTY-NOTICES. The
  alternative is import on demand from the user's KiCad install, which avoids shipping them.
- Vendor SPICE models often have their own terms. Ship only the ones that allow it; let users import the rest.
- SpiceSharp MIT, ngspice BSD-3: both fine.

## Answers (2026-12-13)
1. **PerfCad**: port the parts of its domain core that fit; its UI and UX are not to be kept.
2. **Simulation**: live, Falstad-style first; SPICE analyses (AC/Bode, `.op`) later.
3. **Audio** in and out: after the maturity goal.
4. **Maturity circuits**: a transistor class-A amp, a tube class-A amp (so triode and pentode models, plus an output
   transformer), and a JFET/BJT LFO vibrato. No LDR or lamp needed for the goal.
5. **Layout order**: perfboard, then stripboard, breadboard, PCB. PCB eventually Gerber-ready with our own DRC;
   Freerouting via DSN is optional.
6. **3D export**: meshes (glTF/STL/3MF) first for the goal, then our own STEP writer for CheeseCAD.
7. **Programmable components**: Roslyn C# scripting, like CheeseCAD. **This drops Native AOT** (the user chose it
   over deferring scripting or a separate script host). The consequences:
   - a suite deviation: an `exceptions` entry in `cheese.json` with the reason, the hub's app profile
     (`docs/apps/cheeseboard.md`) and a decision in the hub's `work/decisions.md`. It needs its own PR in both repos;
   - a self-contained publish without trimming (CheeseCAD's setup), and a larger size budget (Roslyn adds about
     20–30 MB; it gets measured when it lands);
   - the AOT concern about SpiceSharp goes away. The "programmable components" options 2–4 above are dropped in
     favour of C# scripts against a public behaviour API (sandboxing and trust become a design question instead).
8. **KiCad interop**: libraries and netlists only for now. **Platforms**: desktop only, with no browser build.
