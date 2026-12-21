# Architecture

CheeseBoard is a hobbyist electronics CAD: one schematic, several physical layouts (perfboard, stripboard, breadboard,
PCB), live simulation, checks and a 3D view. This page is the design and the reasons behind it; file formats are in
[formats.md](formats.md), what is still open in `work/status.md`. Update it together with the code. M0 to M11 are the
milestones CheeseBoard was built in (`work/milestones.md`).

## Principles
- **Domain first.** Everything except drawing lives in headless projects that the CLI and tests drive.
- **One source of truth.** The schematic owns parts and connectivity; layouts own only physical facts and refer to
  schematic parts by stable IDs. Nets, ratsnest, diagnostics and the simulation netlist are derived, never stored.
- **Immutable documents.** Every edit makes a new snapshot; undo, background analysis and automation (placer,
  router) work on snapshots safely.
- **Self-contained files.** A project embeds every part it uses and opens identically everywhere.
- **Untrusted input.** Importers parse into a separate model with per-item warnings and never half-apply; scripts in
  someone else's project run only after the user allowed their text.

## Projects
```
CheeseBoard.App ───┬──► CheeseBoard.Simulation ──► CheeseBoard.Formats ──► CheeseBoard.Core
CheeseBoard.Cli ───┤──► CheeseBoard.Formats ─────► CheeseBoard.Core
                   └──► CheeseBoard.Scripting ───► CheeseBoard.Simulation
```
| Project | Contents | Dependencies |
|---|---|---|
| `CheeseBoard.Core` | Document model, edits and history, library and part definitions, connectivity and netlist derivation, schematic ↔ layout sync, checks (ERC/DRC), layout kinds, placers and routers, 3D model generation (meshes), the native file format | none beyond the BCL |
| `CheeseBoard.Formats` | Importers and exporters: SPICE, KiCad netlists and libraries, LTspice schematics, glTF/STL/3MF/STEP, BOM, printable layout (SVG), Gerber and Excellon, Specctra | Core |
| `CheeseBoard.Simulation` | The simulator: the schematic compiled through the SPICE export into SpiceSharp (`CircuitSimulation`), the live simulation loop, probes and scopes | Core, Formats (its SPICE netlist and models), SpiceSharp, SpiceSharpBehavioral and SpiceSharp-Parser (all MIT) |
| `CheeseBoard.Scripting` | The Roslyn host and what scripts see: macros, parts made and programmed by scripts; trust; examples | Core, Formats, Simulation, Roslyn |
| `CheeseBoard.App` | Avalonia UI: shell, canvas framework, schematic and layout editors, simulation overlays, 3D view | everything above |
| `CheeseBoard.Cli` | `cheeseboard-cli`: the same API without a window; published and packaged with the app ([command-line.md](command-line.md)) | Core, Formats, Simulation, Scripting |

Each project with logic gets a test project (`tests/`). Dependencies point inward; the Core never knows about the
UI or a file format other than its own.

## Units and geometry
- Internal length unit: integer **nanometres** (`long`), as KiCad does. This makes it exact for both 0.1" and metric
  grids, with no float drift in comparisons.
- Grid layouts (perfboard, stripboard, breadboard) also use integer hole coordinates (PerfCad's `GridPoint`). The
  grid pitch per board (2.54 mm default) converts between the two.
- Schematic grid: 1.27 mm (50 mil), with pins snapped to it.

## Document model
```
Project
├── Library            embedded copies of every part used (self-contained file)
├── Schematic          one sheet
│   ├── Components     Id (GUID), part, designator, value, placement (position, rotation, mirror), properties
│   ├── Wires, Labels, Ports (supplies and ground)
│   └── (Nets)         derived, never stored
└── Layouts[]          Id, Name, Kind (Perfboard | Stripboard | Breadboard | Pcb), BoardSpec, PCB rules
    ├── Parts          ComponentId → footprint, placement or tray, locked
    └── Wires          traces, jumpers and links, track cuts, PCB tracks and vias, screw holes
```
- **Immutable records** with immutable collections (structural sharing), as in PerfCad. An edit is a pure function
  `Project → Project`, an `Edit` with a name for the undo menu. `History` keeps the snapshots and merges
  drags into one step.
- **Stable IDs everywhere.** Layouts and simulation refer to `ComponentId` and `PinRef(ComponentId, PinNumber)`,
  never to designators. Designators are annotation, and renaming R3 breaks nothing.
- **Derived data is cached per snapshot** (connectivity, nets, ratsnest, diagnostics). Because snapshots are
  immutable, the cache key is the snapshot reference.

## Schematic ↔ layout sync
- Nothing is copied over and nothing is synchronised: `BoardAnalysis` compares each layout with the schematic's
  components and nets after every edit.
- A component the layout has no place for is in its tray. A removed part leaves the board; its wires stay, to be reused
  or deleted. Pins on other nets than before show up as errors in the checks and in the ratsnest.
- Layouts never change the schematic.

## Library and parts
- A **part** = metadata (name, category, keywords), parameters (value with E-series and tolerance, power rating,
  pinout variant), a **symbol**, **footprints** keyed by layout kind, **artwork** for each footprint, a **3D model**
  and a **simulation model** (ideal, or a SPICE model/subcircuit).
- **Lead order:** `Pinouts` knows the lead order of common transistors and regulators by part number. Setting such a
  value picks the part's variant (`cb:npn:CBE`), as do imports; the user can override it, and ERC016 reports a mismatch.
- **Wires** drawn in the editor go round parts and foreign pins (`WirePaths`); Space asks for the plain corner.
- Most symbols, footprints, artwork and 3D models come from **parametric generators** in code. They are ported and
  extended from PerfCad: axial standing/flat at different spans, radial, DIP-n, TO-92 with pinout variants, TO-220,
  pots, jacks, tube sockets (noval/octal), transformers, headers and terminals. Data parts are JSON that names a
  generator plus parameters, or gives explicit geometry.
- Three sources: built in, user library (`AppPaths` data folder), and embedded in the project. The project copy
  wins, so a file opens identically everywhere. Placing a part again takes over a newer copy from the user library,
  unless its pins moved: then the newer one joins beside it (`id~2`), so no wire comes off.
- **Imports** (`Formats/PartImport`): KiCad symbols (`KiCadLibrary`: units side by side, derived symbols, what it is
  electrically told from designator and pin names), KiCad footprints, and SPICE models (`SpiceLibrary`: a part per
  `.model` and `.subckt`, carrying its text in `SpiceModel.Model`; op-amps told by their nodes, anything else a box).
  An imported footprint is an id that holds all of it (`CustomFootprint`), so it needs no store of its own: leads that
  miss the 2.54 mm grid go to the nearest free holes, a row closer than the grid is spread to a hole each.
- **Circuits from elsewhere** (`Formats/SchematicImports`) open as a new, unsaved project with a list of notes on what
  did not come over. LTspice `.asc`: our own drawings of its standard symbols with its pin positions, so every wire
  meets its pin (16 of its units are a grid step; finer drawings are enlarged); `.asy` files beside the schematic are
  read; `.param` expressions are worked out to values; `VDMOS` becomes a plain MOSFET; pulses become even square waves.
  Op-amps it does not know are told from where the wires end. KiCad `.net`: parts by the user's own symbols, then
  name, prefix and pin names, else a box.
- **`SchematicDrafter`** (Core) draws a schematic for a netlist, for KiCad imports and Redraw: two-pin parts are hung
  onto the pins of transistors and ICs, up to three at a pin (supplies up, ground down, signals sideways) and in
  chains; everything further away is joined by labels and ports. Tests check that it draws exactly the nets it was given.
- **`ComponentTexts`** (Core) places names and values: beside the part, or somewhere else around it when a wire, a part or
  another text is in the way. Worked out anew for each edit, never stored; a test keeps the samples free of overlaps.
- **Snippets** (`Core/Editing/Snippets`) are project files in `snippets/` of the data folder (`SnippetFolder`), so any
  project is one and they are shared like one. `Take` keeps the selected items and, from each layout, their parts with
  the wires that run between them. `Insert` is one undo step: new ids and designators, labels the project already has
  get names of their own (supplies and grounds join), and on every layout with room the piece goes down as a block;
  nothing there is moved. The built-in ones are netlists drawn by `SchematicDrafter`; a test measures their gains.
- The **user library** is `library.json` in the data folder (`UserLibraryFile`): read again before every change, so two
  windows do not undo each other's; a damaged one is set aside, never overwritten.
- **Real-world parts** carry a SPICE model (2N3904, BC549, J201, 2N5457, TL072, 12AX7, EL84, ...). **Ideal parts**
  carry an ideal model. One symbol can offer both ("ideal op-amp" or "TL072").

## Checks
`ICheck` produces `Diagnostic(severity, code, message, place)` with the components and elements involved. Diagnostics
are derived, never stored: the editor reruns the check after each change and shows them in the Problems panel, as
rings on the canvas and as a summary in the status bar; `cheeseboard-cli check` prints them (exit code 1 on errors).
The codes are stable and listed on `Erc`. Severity overrides per project come later.
- **ERC (M1):** unconnected pins, single-pin nets, wires ending in the air, several outputs on a net, supplies
  joined to each other or to ground, shorted sources, a source disagreeing with its supply, power pins with no
  supply, missing or unreadable values, duplicate or unnumbered designators, no ground, supplies that are not a
  voltage, labels and supplies that touch nothing. Missing models are reported by the SPICE export; missing
  footprints for a layout kind come with layouts (M3).
- **Layout DRC (M3):** unrouted nets, shorts, hole conflicts, overlapping parts, off-board parts, lead-span
  violations, and the layout's netlist differing from the schematic.
- Not made: simulation checks (no DC path to ground, a loop of voltage sources, a part over its power rating). The
  analysis at rest lists each part's heat.

## Simulation
- `CircuitSimulation` compiles a project through the **SPICE export** (`SpiceNetlistExporter.Write` with an endless
  `.tran`), read by SpiceSharp-Parser into a SpiceSharp circuit, so the simulator and exported netlists share one
  model library that the tests check. It exposes `AdvanceTo(t)`, `Voltage(net)` (by net name) and
  `SetPosition(component, 0..1)` for pots and switches while it runs (set on the running behaviours, whose
  parameters the reader cloned, then `Temperature()`). Branch currents come with current dots.
- **Input devices** (`Core/Library/InputDevice`): whatever a person operates (pots with their tapers, switches of any
  poles and throws, push buttons, an LDR, a thermistor) has a position from 0 to 1 and is, at each position, a handful of
  resistors. The SPICE export writes them at the position the file has, the simulation sets them while it runs, and the
  drawing (`BuiltInParts.ShapesAt`) and the Controls panel show them, all from that one place. A pot's taper is the
  letter of its value (`A100k` log, `B100k` or none linear, `C100k` reverse log).
- **Signal sources** are a waveform of our own in the running circuit (`LiveSignal`), not the netlist's SIN or PULSE: its
  settings change without a restart, going on from the phase it is at and gliding to a new level over 1 ms.
- The simulator's netlist ties whatever nothing connects to ground (an unused switch pole, an open secondary) there
  through 1 TΩ, as SpiceSharp refuses a circuit with floating nodes; exported netlists do not have these.
- It starts at the operating point, or **power-on** (every capacitor empty, `uic`): oscillators need that, since
  from an exact operating point nothing disturbs them. The supplies then come up over 1 ms: from a step, SpiceSharp
  finds no solution for some direct-coupled circuits.
- **JFET models must not have `RD` or `RS`:** with either, SpiceSharp's JFET conducts nothing at all, without a
  warning. The shipped models leave them out and a test checks each one's IDSS; `SpiceLibrary.ForSimulator` drops them from
  imported ones, with every parameter SpiceSharp does not know (it refuses the whole model for one).
- **SpiceSharp** is the first engine. Tubes use Koren triode/pentode equations as behavioural sources, and output
  transformers use coupled inductors.
- **Live loop** (`LiveSimulation`) on a background thread. It starts from power-on and runs a warm-up (0.3 s
  simulated) as fast as it can, so oscillators start and coupling capacitors settle, then advances the transient
  paced to wall-clock time with a speed factor (Falstad-style; real time to 1/1000, at most 40 ms of work per tick, so
  a heavy circuit slows down instead of stalling the UI). It publishes an immutable frame (time, voltages by net) and
  takes pot and switch changes between steps. The window polls the frame about 30 times a second.
- **Current dots:** the SPICE export records which schematic pins each element connects (`SpiceNetlist.Elements`);
  the simulation reads the elements' currents (`i`, `ic`/`ib`, `id`/`ig`) into a current per pin. A schematic does not
  say which way a net's wires carry its current, so `WireCurrentModel` solves each net as a resistor network over its
  wire pieces (by length, factored once per run): loops share the current, stubs carry none, and what the pins leave
  over (supplies, ground symbols, a tube's pins, which the simulator cannot tell) enters at ports, labels and those
  pins. Dots move on a log scale of the current, so microamps and amps both read.
- **Scope:** the live loop stops at fixed simulated-time intervals to sample the probed nets into a ring buffer
  (`ScopeBuffer`, 4096 samples spread over twice the timebase), so traces are evenly spaced whatever the pace. The
  scope panel draws a lane per probe, each scaled to its own range. The UI draws voltage colours on wires, animated current dots and live readouts,
  and **scopes** (ring buffers per probe) in a dockable panel.
- **Listening** (`AudioRenderer`, `AudioClip`): a net is simulated offline from power-on, as fast as it goes, so a
  circuit too heavy for real time still sounds right. Each 48 kHz sample is the mean over its interval of the solver's
  points (joined by lines), then a 10 Hz high-pass takes out the DC. The WAV is normalised; the peak in volts is shown
  beside it. The app plays it through the system (`SystemAudioPlayer`: PlaySound, afplay, or pw-play, paplay, aplay), so
  it ships no audio library.
- Changing the circuit restarts the engine from the new netlist, keeping the time base and the scopes. Edits that leave
  it as it is (a layout, a saved position, a signal source's value) do not (`SimulationViewModel.TakeOver`).
- **Analyses** (`Analyses`): the frequency response, a DC sweep and the circuit at rest. SpiceSharp's own AC and DC
  analyses crash on transistors, and AC on the tubes' behavioural sources (3.2.3), so they are not used: the response is
  solved by us (`SmallSignals`) from the matrices the time solver holds at the operating point, with and without a
  time step's capacitances; a sweep is an operating point per voltage.
- **Sound in:** `LiveSignal.Play` feeds a clip (a WAV, or `TestSounds`) through a signal source, its peak at the
  source's amplitude.
- **Checked against ngspice 47** (`tests/ngspice/compare.py`, by hand): time runs of the goal circuits within 1 % of each
  signal's range (2.8 %, 30 µV, on a net that hardly moves), responses within 0.002 dB. So there is no ngspice engine: it
  would be a native library for the same answers. Stored waveforms (`tests/CheeseBoard.Simulation.Tests/References`)
  guard against regressions.
- **Endless runs:** SpiceSharp's transient analysis is made for a fixed stop time. Ours is far away, and the loop pulls the
  analysis' steps one by one: not pulling is a pause, and parameters change between two steps. If it ever proves too slow
  for larger circuits, the fallback is a stepping loop of our own over SpiceSharp's device behaviours.

## Layout kinds
A board's `LayoutKind` decides its grid, what it joins by itself, the wires it takes, and the router it gets. The placers,
the checks, the canvas, the 3D model and the build sheet are shared.
- **Model (`Core/Layouts`):** `Project.Layouts` holds any number of `Layout`s (id, name, kind, `BoardSpec`), each with
  `LayoutPart`s (component id, footprint id or null for the default, placement or null for the tray, locked) and
  `BoardWire`s (`Trace`: bare wire along straight/45° segments, soldered at every hole; `Jumper`: insulated, connects
  only its ends). Footprints are generated from their id (`Footprints.Find("axial-r-4")`, PerfCad's generators plus
  tube sockets, a transformer and wire pads for off-board parts), so files store only ids; `Footprints.DefaultFor`
  picks one per built-in part. `BoardAnalysis` derives the holes' connectivity (leads, wires, touching diagonals),
  each net's status, the ratsnest and DRC001–DRC016 as `Diagnostic`s with holes; `LayoutEdits` are the edits.
  `LayoutEdits.ContentBounds` is the holes a layout's contents need (pads, bodies hanging over their outer holes,
  wires), and `LayoutEdits.Crop` fits the board to them, moving everything to the corner.
- **Perfboard (M3):** PerfCad's model. Bottom bare-wire traces and solder bridges, top jumpers, the grid A*
  autorouter with rip-up, auto layout search, and a mirrored solder-side view with hole labels. `Autorouter.Route`
  wires unrouted nets (orthogonal traces, straight jumpers, several net orderings; manual wires kept and joined) and
  returns the auto wires for `LayoutEdits.ReplaceAutoWires`; `QuickPlacer.Place` puts tray parts near their
  neighbours; `AutoLayout.Run` searches placements for the best score (unrouted nets, jumpers, wire length, area),
  with progress and cancellation. Each round anneals the best placement so far on a quick estimate, then routes it for
  real; besides random moves, turns and swaps, a quarter of the moves put a lead where another lead of its net already
  joins it (next to it on a perfboard, on its strip, in its half column). A tenth move a part to the middle of the leads it connects to. `LayoutQuality` measures a result in numbers
  independent of the score's weights (wires, length, longest, wires over parts, crossings, span): what
  `cheeseboard-cli layout` and the benchmark (`work/autolayout-bench.sh`) report. The search runs for a chosen time or
  until stopped; run again, it starts from the board as it is.
- **Editor (App/Layouts):** `LayoutsViewModel` keeps the document tabs in step with `Project.Layouts` (undo closes a
  tab) and holds the tray, board size and crop, footprint choice, the automatic commands and deleting a layout (from the
  ribbon or a tab's context menu, after `ConfirmDelete`, which the window answers with a dialog); a `LayoutEditor` per
  layout shares the schematic editor's `History` (one undo for the project) and runs the select, place, trace and jumper
  tools in board pitches; `LayoutCanvas` draws it in physical colours (board, copper, wire, part artwork through
  `FootprintPainter`) with overlays in theme colours (selection, ratsnest, DRC rings, the hovered net). The Problems
  panel shows the open tab's check: ERC on the schematic, DRC on a board.
- **Build sheet:** `BoardPrint.Svg` draws both sides at 1:1 in millimetres (black line art, a breadboard's wires in
  their colours, hole labels, a 10 mm scale bar); `BoardSheetExporter` (Formats) wraps it with warnings for unfinished boards.
- **Stripboard (M8):** strips run along the rows. `BoardConductors` is what a board joins by itself (the pieces of strip
  between the cuts), which `BoardAnalysis` adds to the leads and wires. A cut is a `TrackCut` among the layout's wires,
  so it is placed, moved, undone and routed like one; it takes a whole hole (DRC014: a lead or wire in a cut). Links are
  `Jumper`s; the editor offers no bare wire here. `Autorouter.Route` hands over to `StripRouter`: a net owns the holes of
  strip it needs, nets keep a free hole between them, and each such gap gets a cut; links go straight up, down or
  along. The placers know strips too: `QuickPlacer` refuses places where two nets' leads would be neighbours on a strip,
  `AutoLayout` estimates links and cuts instead of air wires. Snippets bring only their parts to a stripboard.
- **Automatic steps** (quick place, autoroute, auto layout) run off the UI thread through `LayoutsViewModel.WorkAsync`. The
  searches report every try (`AutorouteProgress`, `AutoLayoutProgress`), far more often than a UI can take, so the latest
  report is polled ten times a second. The best board so far is `LayoutEditor.ShowPreview`: only the canvas shows it, the
  project changes once, at the end. Meanwhile the tools wait; Stop or Esc keeps the best so far, a changed project ends the step.
- **Screw holes** (`MountingHole`, M2.5 to M4) are among the layout's wires too, centred on a hole of the grid; they need no
  schematic part. Placers and routers keep clear of what the screw's head covers, strips and fills stop there, and
  DRC017–DRC019 report what is in the way. Four in the corners (`LayoutEdits.AddCornerHoles`) follow the corners when the
  board is resized or cropped, and make it grow where something is in a corner. They are in the plain STEP file
  (`ExtrudedSolid.ScrewHoles`), and unplated holes in a PCB's files.
- **Mounting:** `Mounting.For` lists the ways a part can be mounted on a kind of board: lying flat or standing up, a pot
  as a trimmer or with its shaft up or sideways, and for every part off the board, on wires. Each way is a footprint, so
  a layout stores nothing but that; auto layout keeps the user's choice. A part off the board is a `wires-n` footprint whose holes are
  independent: `BoardPlacement.Leads` holds where the second wire and on go (absent: in a row), `Footprint.At` gives the
  footprint with them there, and `Footprint.Bodies`/`Spaces` are the spots they take, not a rectangle round them all.
  The placers move each wire by itself (`PlaceableParts.Split` and `Join`). A footprint with a `Front` (a sideways pot)
  belongs at the edge it faces, and nothing tall goes under its `Overhang` (DRC003).
- **Breadboard (M9):** `Breadboard` is the fixed grid of 18 rows (rails, a–e, the gap, f–j, rails) over any number of
  columns; `Layout.HasHole` and `HoleLabel` know its gaps and names. Its half columns and rails are `BoardConductors`,
  like strips. `BreadboardRouter` joins columns by wires between free holes, sends ground and the supply
  (`Breadboard.RailNets`) by the rails, and goes on in an empty column when one is full. When ground or the supply has
  leads in both halves, the router first joins its top and bottom rails by one straight wire near an end of the board,
  so every column takes a short wire to the rail beside it. Wires are priced like people lay them: longer ones dearer than
  in proportion, diagonals and wires over bodies dearer still. Auto layout may put a lead of ground or the supply straight
  into its rail; its estimate is a tree over each net's half columns priced the same way, and its score adds crossing
  wires, sloping wires and the squares of wire lengths. Wires keep to rows and columns where they can: a sloping wire
  costs its rise, one across the gap more, and after routing each wire is laid again through the holes that suit it
  best now that the rest is in. On a breadboard the order of the parts along it is most of a layout, so the search
  also moves a stretch of columns elsewhere, the parts between shifting over. A wire leaves a column from a free hole,
  so the estimate charges a column whose hole nearest its rail, or nearest the gap for a wire across, holds a lead or a
  body: that wire would hop over the part. And a result with more unrouted nets never replaces one with fewer, however
  much wire it saves. `WireColours` gives every net's
  wires one colour (black ground, red supply). Parts that fit no breadboard (`Breadboard.Fits`: tube sockets) get wires
  as their default footprint there. The quick placer's knowledge of each kind is a `BoardLeads`; `RouteOrders` is the
  search over net orders that the strip and breadboard routers share.
- **PCB (M11):** leads stay on the 0.1" grid, so parts are placed as on the other boards; tracks (`PcbTrack`) and vias
  are at free positions in nanometres, which lets an outside autorouter's result in. `PcbRules` has the layers (1 or 2),
  sizes, clearance and each layer's fill. Through-hole parts only. `PcbCopper` is all copper as shapes with exact
  distances: what touches is joined, and a fill joins its net's copper through what is left of the layer, followed on
  a 0.2 mm raster. From it come the nets, DRC015 (clearance) and DRC016 (the board's edge). `PcbRouter` is A* on a
  quarter-pitch grid over both layers with vias, or with wire links on a one-layer board; filled nets go last, for what
  the fill does not reach. Canvas, 3D, build sheet and Gerber all draw a fill the same way: the whole layer, less the
  clearances, then spokes, pads and tracks. `PcbSilk` is the print, with a stroke font and designators kept off pads.
  `GerberExport` and `Specctra` (Formats) are the ways out, and back for a session.

## Rendering and UI
- The **shell** is the suite template's `MainWindow` with documents as tabs (Schematic, "Perfboard 1", "3D", ...)
  and dockable panels: library, properties, checks, nets, scopes.
- A **canvas framework** shared by every 2D editor: a custom Avalonia control drawing straight to `DrawingContext`
  (Skia underneath), with pan and zoom, grids, hit testing, selection, and tools as state machines (place, wire, move,
  route). Scene items are built from the immutable snapshot, so redraws are cheap and the code has no view-model
  per wire. Colours come from the theme, as the rules require. Part artwork is generated, not stored as bitmaps.
- **3D model (`Core/ThreeD`):** `BoardModel.Build(project, layout)` gives a `Scene3` of coloured `Mesh3`es in
  millimetres (Z up, the board's top at z = 0): the board as one closed mesh with every hole going through it (a tile
  per hole: both faces round the hole, the hole's wall, the edge) and rounded corners, a copper ring under each hole,
  solder on the used ones, bare wire under the board, jumpers lying on top, and each part generated from its
  footprint id (axial lying or standing with colour bands, radial, LED, TO-92, TO-220, DIP, trimmer, pin header and
  socket, terminal block, push button, crystal, tube and socket, transformer, off-board wires each over
  the parts to the edge nearest to it; otherwise a box of the footprint's size and height). Leads end inside
  their bodies (a TO-92's are bent together under it, an IC's come out of its sides), and moulded bodies have rounded
  edges. `MeshBuilder` primitives (box, rounded box, cylinder, frustum, dome, sphere, convex prism with bevelled
  edges, tube along a path) orient their triangles away from their own centre, so placement and mirroring never flip
  a face; a lathe (a body of revolution: the resistor, the capacitor's can), a sector, a ring and a disc orient
  theirs per piece, and `Triangle` takes them as given (the board, which is not convex). Formats writes the scene as
  GLB (metres, Y up, a material per mesh), binary STL and 3MF (millimetres, colours); `cheeseboard-cli export --3d`.
- **3D view:** for now a software renderer (Core's `Rasterizer`, shown by `BoardView3D` as a bitmap): a depth buffer
  (sorting whole triangles by depth cannot order a long lead against a band on its body), normals smoothed across
  the facets of round shapes and weighted by area (so a bevel between two flat faces reads as a rounded edge and the
  faces stay flat), per-pixel light, see-through meshes blended far to near after the solid ones, 2×2 supersampling
  and a contact shade (the depth buffer against its own blur: what lies just behind something nearer is darkened) at
  rest, one plain sample while dragging or zooming; horizontal bands render in parallel. The view fits the model to
  its own shape when it opens. It needs no GPU context and renders in headless tests; the 217k-triangle vibrato
  takes about 20 ms a quick frame and 120 ms a sharp one at 1700×1200, and half a second to prepare after an edit.
  OpenGL through Avalonia's `OpenGlControlBase` with Silk.NET (CheeseCAD's choice) stays the plan for when scenes
  outgrow it.
- View-models with compiled bindings wrap panels and dialogs. The canvases are not MVVM-per-item.

## Native file format (`.cheeseboard`)
- A zip containing `manifest.json` (format, schema version, app version, project name), `library.json` (every part
  used), `schematic.json`, `layouts/<id>.json` per layout (version 2; the manifest lists their order). A part
  made by a script carries its text (`script`).
- System.Text.Json with source generation (kept even without AOT: fast and explicit). Each schema version has a
  migration step, and stored sample files from every version are tested to open.
- Atomic save. Autosave every 30 seconds while there are unsaved changes, to `<data>/autosave/<session>` (the data
  folder, not the cache: a cache may be cleared). Each session holds a lock file; autosaves whose lock nobody holds
  were left by a crash and are offered on the next start, so a second running window's work is never offered.
- Copy and paste: the selected items and the parts they use as JSON text (`cheeseboard-clipboard`, the file
  format's schema) on the system clipboard, so it also works between windows. A paste gets new ids and renumbers
  designators already in use.

## Scripting
The user's view is in [scripting.md](scripting.md).
- `CheeseBoard.Scripting` compiles C# scripts with Roslyn (`ScriptHost`), each text once. What a script sees are the public
  members of its globals object: `MacroScript` for macros, `PartScript` for parts. Their XML documentation ships beside the app,
  for the editor's completion (`ScriptServices`, the editor window grown out of CheeseCAD's).
- **A part's script runs once, to make the `Part`** (symbol, footprint id, SPICE text), which is stored as plain data with the
  script in `Part.Script`. So opening, drawing, laying out and exporting a project runs no code.
- **Programmed parts** (`SpiceKind.Behaviour`) are the exception, while simulating: the netlist gets a source behind a resistor
  per output pin, and after each accepted step `BehaviourDriver` hands the pins' voltages to the script and ramps the sources to
  what it set. One step of delay keeps the script out of the solver's iterations. The simulator knows only `IPartBehaviour`
  and a process-wide provider (`PartBehaviours`), which the app sets to the script host.
- **Trust** is by the hash of a script's text (`ScriptTrust`): the app's examples, what was built here, and what the user allowed.
  The provider refuses the others; the parts stay idle and the simulation says so.
- `ScriptGuard`: every loop and function of a script gets a check, so an endless loop can be stopped (macros) or times out
  (parts), and an endless recursion is an error instead of a crash. This is no sandbox.
- Open, a user decision: the licence of the scripting API (LGPL or MIT with a GPLv3 §7 exception in the host, hub ADR 0002), so
  that scripts and part packs can be under any licence.

## Publishing: no Native AOT
Roslyn scripting (a user decision, 2026-12-13) needs the JIT, so CheeseBoard publishes like CheeseCAD: self-contained,
untrimmed. This is a recorded exception to the suite standard (`cheese.json` → `exceptions`, the hub's app profile).
Compiled bindings and source-generated JSON stay the rule.

## Alternatives considered
- **Simulation engines:** SpiceSharp (MIT, managed, steppable from C#) is the only one; ngspice as a
  shared library (BSD-3) was planned as a second and dropped, as the results match (see Simulation); a home-grown Falstad-style MNA engine was
  rejected as the main engine because device-model accuracy (BJT, JFET, tubes) would be ours to own.
- **Programmable parts:** an expression mini-language, Lua or WASM plugins were considered for an AOT app; Roslyn won
  once AOT was dropped.
- **3D:** bundling OCCT (as CheeseCAD does) is too heavy for what is boxes, cylinders and extrusions; meshes are
  generated in the Core, STEP is written by our own small B-rep writer (`StepExporter`) from
  the exact solids `MeshBuilder` records next to its triangles (`Mesh3.Solids`); `Mesh3.IsDetail` marks what the plain
  export leaves out. The plain export also drops the hole grid: OpenCASCADE takes over 10 s to draw a face with 1500 holes.
- **PerfCad** (the author's earlier perfboard CAD) is the source of the ported domain pieces (geometry, connectivity,
  footprint generators, netlist I/O, router, auto layout); its UI is not reused.

## Defaults
- A single schematic sheet; hierarchical sheets may come later.
- Documents as tabs, with panels in fixed places: no docking library.
- Built-in parts are generated in code; no KiCad libraries ship, users import their own (no CC-BY-SA notices needed).
- The sample projects in `samples/` double as end-to-end tests.
