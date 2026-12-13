# Status

Where development stands; the plan is in `docs/milestones.md`, the design in `docs/architecture.md`.

## Now: M0, foundations
- [x] Native AOT exception (CheeseBoard #4, CheeseHub #2; waiting for merge)
- [ ] Projects: Formats, Simulation, and their tests
- [x] Port from PerfCad: geometry, union-find, value parsing (#5); symbol generators (#8)
- [ ] Port from PerfCad: s-expressions, KiCad netlist I/O (with Formats); footprint generators (M3)
- [x] Document model, `Edit`/`History`, derived nets (#6); native file format v1, atomic save (#7)
- [x] Spike: SpiceSharp live loop: works (`work/spike-spicesharp.md`)
- [ ] Spike: canvas speed (10k items, 60 fps): the schematic canvas exists (#9); measure with a big drawing
- [ ] Spike: OpenGL 3D control in the suite window

## M1 started early
- [x] Schematic editor, first usable version (#9): parts, wires, labels, ports, move/rotate/mirror/delete,
      undo/redo, properties, save/open, unsaved-changes prompt
- [ ] ERC panel, netlist export (SPICE, KiCad), BOM, autosave and recovery, recent files

## Open PRs
Independent: #3 docs, #4 no AOT (with CheeseHub #2). Stacked, each based on the one before: #5 foundations → #6
document model → #7 file format → #8 built-in parts → #9 schematic editor.
