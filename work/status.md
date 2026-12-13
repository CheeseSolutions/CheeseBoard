# Status

Where development stands; the plan is in `docs/milestones.md`, the design in `docs/architecture.md`.

## Now: M0, foundations
- [x] Native AOT exception (CheeseBoard #4, CheeseHub #2)
- [x] Projects: Formats and its tests
- [x] Projects: Simulation (M2)
- [x] Port from PerfCad: geometry, union-find, value parsing (#5); symbol generators (#8)
- [ ] Port from PerfCad: s-expressions, KiCad netlist I/O (with Formats); footprint generators (M3)
- [x] Document model, `Edit`/`History`, derived nets (#6); native file format v1, atomic save (#7)
- [x] Spike: SpiceSharp live loop: works (`work/spike-spicesharp.md`)
- [ ] Spike: canvas speed (10k items, 60 fps): the schematic canvas exists (#9); measure with a big drawing
- [ ] Spike: OpenGL 3D control in the suite window

## M1 started early
- [x] Schematic editor, first usable version (#9): parts, wires, labels, ports, move/rotate/mirror/delete,
      undo/redo, properties, save/open, unsaved-changes prompt
- [x] Netlist export (SPICE, KiCad) and BOM: ribbon EXPORT group and `cheeseboard-cli netlist|bom`; the samples'
      SPICE netlists run in SpiceSharp at the expected bias points
- [x] ERC (`Erc`, codes ERC001–ERC014): Problems panel, canvas markers, status-bar summary, `cheeseboard-cli check`;
      the samples pass
- [x] Autosave and recovery, recent files, copy and paste (Ctrl+C/X/V)
- [ ] Check the samples' netlists in real ngspice (not installed here; SpiceSharp stands in for now)

## M2: live simulation
- [x] Engine: `CircuitSimulation` (SPICE export into SpiceSharp, endless transient, pots and switches while running,
      operating-point or power-on start); `cheeseboard-cli simulate`; tests against hand calculations
- [ ] Live loop thread and the canvas: run/pause/speed, voltage colours, hover readouts, draggable pots, clickable
      switches
- [ ] Scopes panel and probes; current dots; signal generator settings
- [ ] Reference waveforms (ngspice) for the three goal circuits

## UI pass (after the first human test, 2026-12-13)
- [x] Ribbon with icons (as CheeseCAD), quick access in the title bar, ground and supply buttons with presets,
      net renaming in properties, DC voltage source part, sample circuits in `samples/` and the Examples menu
