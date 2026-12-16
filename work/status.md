# Status

Where development stands; the plan is in `docs/milestones.md`, the design in `docs/architecture.md`.

## Pick up here (2026-12-16)
**All milestones, M0 to M11 (with M4.5), are built.** The user asked (2026-12-15) for all the remaining milestones to be worked through
without them, app features first (no releases or infrastructure), as stacked pull requests with screenshots; they test
afterwards. Order taken: M4.5, simplified STEP (M7), audio in and analyses (M10), M6, M5, M8, M9, M11. Open pull requests, each on the one before: #36 to #45, then `hobbyist-testing` (below) `mounting-holes` (screw holes; jumpers go round parts), `live-auto-layout` (progress of the automatic steps) and `mounting-options` (how parts are mounted, wires of off-board parts anywhere, board colours); merge them in that order.
For the user to decide: the licence of the scripting API (architecture, Scripting); no ngspice engine (M10). Open:
1. **User testing feedback.** Quickest paths for a tester: Examples menu → a sample → its "Perfboard" tab (layout,
   Autoroute, solder side with F, LAYOUT > 3D, EXPORT > Build sheet / 3D model); SIMULATE > Run (F5) on the schematic.
   Done so far (#28, #29): the 3D view's draw order (now a z-buffer), holes, jumpers, resistor shape and off-board
   leads; deleting a layout (ribbon and tab menu, confirmed); board size spinners and LAYOUT > Crop; the polish
   pass (below).
2. **App icon:** the user picks one of `work/icons/cheeseboard/concept-*.svg` (open `preview.html`); then finish it
   with the hub's `design-icon` skill (step 5: app sizes, `packaging/`, the window icon) and delete `work/icons/`.
   `make_icons.py` needs `shapely` (pip, in a scratch venv).
3. **First preview release:** dispatch `release.yml` (it opens a "Release vX.Y.Z" PR from `changes/unreleased`);
   both the dispatch and the merge need the user's approval.
4. **Leftovers** (open boxes below): the canvas speed spike; OpenGL 3D, only if the software view gets too slow.

**Hobbyist test pass (2026-12-16, branch `hobbyist-testing`):** circuits drawn, simulated and laid out in the running app;
footprints and 3D bodies checked against real part sizes; the samples' STEP files checked in OpenCascade (valid, no
collisions, right board sizes). What it found and fixed is in the changelog fragments. Still missing for hobbyists:
- Parts: TO-18, TO-39 and TO-3 cases, tube heater pins, LM337 and low-drop regulators, CMOS logic (4017, ...), SMD.
- Boards: capacitor voltage ratings (electrolytics are sized for 25 V).
- Editing: suggestions for values and part numbers. File association on Windows and macOS.
- STEP: one product with named solids, not an assembly with a component per part.
- Lead orders in `Pinouts` come from KiCad and general knowledge; the JFETs (J201, 2N5457, MPF102, J111-J113, J174-J177)
  and some BJTs still want a check against a datasheet.
- Breadboard auto layout still runs some wires over parts on dense circuits.

Known limits a tester may hit:
- Quick place leaves parts in the tray when the board is too small and says so; enlarge it with the size boxes, and
  shrink it back to what the layout needs with LAYOUT > Crop.
- Auto layout runs 15 s at most; the vibrato needs a 48×32 board to route completely.
- The 3D view is a software renderer (z-buffer, see architecture): smooth on the samples, but untried on boards much
  bigger than the vibrato; exports are checked field by field in tests, not yet opened in Blender; STEP files were
  checked with CheeseCAD's kernel (every solid of every sample valid), not yet opened in its window.
- Tube pins have no current dots (SpiceSharp's behavioural tube model hides pin currents).

## M0: foundations
- [x] Native AOT exception (CheeseBoard #4, CheeseHub #2)
- [x] Projects: Formats and its tests
- [x] Projects: Simulation (M2)
- [x] Port from PerfCad: geometry, union-find, value parsing (#5); symbol generators (#8)
- [x] Port from PerfCad: s-expressions and the KiCad netlist writer and reader (#12, Formats; the reader is not
      wired to the app yet), footprint generators (M3)
- [x] Document model, `Edit`/`History`, derived nets (#6); native file format v1, atomic save (#7)
- [x] Spike: SpiceSharp live loop: works (`work/spike-spicesharp.md`)
- [ ] Spike: canvas speed (10k items, 60 fps): the schematic canvas exists (#9); measure with a big drawing
- [ ] Spike: OpenGL 3D control in the suite window: deferred; M4 shipped a software renderer (architecture, 3D view)

## M1 started early
- [x] Schematic editor, first usable version (#9): parts, wires, labels, ports, move/rotate/mirror/delete,
      undo/redo, properties, save/open, unsaved-changes prompt
- [x] Netlist export (SPICE, KiCad) and BOM: ribbon EXPORT group and `cheeseboard-cli netlist|bom`; the samples'
      SPICE netlists run in SpiceSharp at the expected bias points
- [x] ERC (`Erc`, codes ERC001–ERC016): Problems panel, canvas markers, status-bar summary, `cheeseboard-cli check`;
      the samples pass
- [x] Autosave and recovery, recent files, copy and paste (Ctrl+C/X/V)
- [x] The samples' netlists run in real ngspice (47)

## M2: live simulation
- [x] Engine: `CircuitSimulation` (SPICE export into SpiceSharp, endless transient, pots and switches while running,
      operating-point or power-on start); `cheeseboard-cli simulate`; tests against hand calculations
- [x] Live loop (`LiveSimulation`: own thread, power-on warm-up, wall-clock pacing, queued pot/switch changes) and the
      canvas: SIMULATE tab and title-bar Run (F5), pause, speed, voltage-coloured wires, hover readouts, Controls panel,
      wheel over a pot; edits restart it keeping the knobs. Publish +11 MB (Roslyn via SpiceSharp-Parser): budgets +10
- [x] On the drawing while running: click a switch to flip it, drag a pot up or down (Ctrl+click selects them); a hand
      cursor over them; "Save positions" writes the knobs into the file as one undoable edit, without a restart
- [x] Scope: Probe tool (click nets on and off), a bottom panel with a lane per probe in the theme's series colours,
      timebase 1 ms to 2 s; the live loop samples the probed nets evenly (`ScopeBuffer`)
- [x] Current dots: pin currents from SpiceSharp (`CircuitSimulation.PinCurrents`; tube pins are opaque), spread over
      the wires by a resistor network per net (`WireCurrentModel`), moving dots on a log speed scale; SHOW > Current
- [x] Signal generator settings in properties: waveform, amplitude, frequency, offset (written back as the value text)
- [x] Vibrato example reworked: the sweep comes from the LFO's collector (about 7 V p-p), the JFETs' DC paths go across
      them (source at the drain's voltage, gate from LFO just below), the oscillator has emitter degeneration (R21);
      the output now really vibrates (see the JFET fix in the polish pass)
- [x] Reference waveforms for the three goal circuits (`tests/CheeseBoard.Simulation.Tests/References`), made by
      SpiceSharp and checked by hand; cross-checked with ngspice 47 (`tests/ngspice/compare.py`)
- **M2 exit met**: all three goal circuits run live and match their references

## M3: perfboard layout
- [x] Model: layouts in the project (file format v2), footprints by id (PerfCad's generators + tube sockets,
      transformer, wire pads), default footprints for every built-in part, board analysis (connectivity, net status,
      ratsnest, DRC001–DRC013), layout edits
- [x] Layout editor: tabs, board canvas, tray, place/drag/rotate, traces and jumpers, ratsnest, DRC in Problems,
      solder side, footprint choice, lock
- [x] Autorouter (rip-up, keeps manual wires), quick place and auto layout (from PerfCad, #21): the four samples
      route completely (the vibrato needs 48×32)
- [x] Artwork on the board (colour bands, polarity, pin 1, LED colour)
- [x] Printable build sheet: component side and mirrored solder side at 1:1 as SVG (`BoardPrint`, LAYOUT > Build
      sheet, `cheeseboard-cli board`); PDF left to the browser or Inkscape
- [x] The three goal circuits (and the starter) laid out and routed with zero DRC errors or warnings, in the samples
      (auto layout, written with `CHEESEBOARD_WRITE_SAMPLES=1`); `cheeseboard-cli drc`

## M4: 3D and the maturity goal
- [x] 3D generators for the board and every built-in package family (`BoardModel`)
- [x] 3D view (LAYOUT > 3D; software renderer for now, see architecture) and glTF/GLB, STL and 3MF export (app and
      `cheeseboard-cli export --3d`)
- [x] 3D view reworked after user testing (#28): z-buffer rasterizer (`Rasterizer`), smooth shading, supersampling;
      every hole and pad shown, jumpers on the board, resistor body shape, off-board leads off the board's edge
- [x] End-to-end goal test in CI (`MaturityGoalTests`): open, ERC, simulate, finished perfboard, netlists, BOM, build
      sheet, 3D in every format
- [x] README with what is built and screenshots (#24)
- [ ] App icon: four concepts in `work/icons/cheeseboard/` (open `preview.html`), waiting for the user's choice
- [ ] First preview release (needs the user's approval)

## Polish pass (2026-12-14)
- [x] 3D: holes through the board, rounded corners, leads into bodies (TO-92, DIP, TO-220, push button), rounded
      plastic, real shapes for the electrolytic, ceramic, trimmer, header, terminal block, crystal and standing
      axial; contact shade; the view fits the board, double click or Home resets, + and − zoom
- [x] The board editor hides in 3D (its tools are off, Fit and Zoom drive the 3D view, a tray click returns to the
      board); the LAYOUT ribbon fits 1280 px (status texts moved to the status bar, progress under the tray)
- [x] Keys reach the drawing wherever the focus is (not while typing); Esc on the board drops the wire in hand, then
      the tool, then the selection; Cmd works on the board; each layout keeps its zoom; Shift adds an area
- [x] Labels turn with R; a renamed ground shows its name; simulation errors and netlist guesses reach the status
      bar; Run clears a left-over Pause; probes of nets that are gone come off the scope
- [x] Simulation (stacked PR): speed slider (a power of ten, real time to 1/100 000); pins and two-pin bodies in
      their voltage colours while running
- [x] Listening, brought forward from M10: SIMULATE > Listen and Save WAV, `cheeseboard-cli listen`. Playback is tried on
      Linux (PipeWire) only; Windows and macOS are untested. Proposed next: a WAV file as a signal source, then a
      formula source
- [x] JFETs conduct (their models' RD and RS made SpiceSharp's JFET an open circuit, so the vibrato had none): found by
      listening. The sample now moves ±70 cents at 8 Hz once settled; a test measures the pitch. Supplies ramp up at
      power-on, so direct-coupled oscillators start
- [x] EA Tremolo example (JFET buffer, BJT stage, LFO on a second JFET), asked for by the user as a simulation test: gain and
      depth match hand calculation, about 10 dB at 3.5 Hz. It shows that pots need tapers (log, reverse-log): its SPEED does
      nearly everything in the last quarter. Planned as M4.5
- Left from the review, not done: commands that can do nothing stay enabled (Rotate, Lock, Crop with nothing to
  act on); "Save changes?" is asked before the Open dialog, not after; the scope's voltage gutter may clip long
  labels; "Saved x" stays in the status bar until the next message; the 3D prepare time after an edit (0.5 s on the
  vibrato) could be cut by smoothing the board mesh once

## M4.5: input devices
- [x] Pot tapers from the value's letter (A, B, C), with a choice in the properties
- [x] Trimmer, dual pot, DPDT, 3PDT foot switch, push buttons (NO, NC), rotary switches (1×12, 2×6, 3×4, 4×3), LDR and
      NTC: symbols drawn in their position, footprints, 3D bodies, live control
- [x] Signal sources change level, frequency and waveform while running (drag, wheel, Controls panel, properties)
- [x] The EA Tremolo has its real pots; a test operates every input device there is during a run
- Left: an LDR has no light source to follow (an LED beside it, as in an optocoupler)

## M10: analyses and audio
- [x] Analysis panel (SIMULATE > Analysis): frequency response with phase, DC sweep, families over a part's values, the
      circuit at rest with each part's heat; follows the circuit and the knobs. CLI: `response`, `rest`
- [x] WAV files and two guitar test sounds through the signal source (Listen; CLI `listen --input`)
- [x] Decided: no ngspice engine, our results match it (to be confirmed by the user)
- [x] LTspice `.asc` import: done in M6

## M6: library and snippets
- [x] Import of KiCad symbols and footprints and SPICE models, the user's own parts for every project (Parts panel: Import…,
      My parts; right click keeps or removes one); CLI `parts`
- Known limits: an imported KiCad symbol of an op-amp or IC has no simulation model (its SPICE file is a part of its
  own); imported footprints have a plain box as their 3D body, 5 mm high; KiCad's own 3D models are not read
- [x] LTspice schematics and KiCad netlists open as projects (Open; CLI `import`); Redraw in MODIFY
- Known limits: LTspice's switches, behavioural and current-controlled sources and transmission lines are left out with
  a note; parts whose value is a formula of a voltage get 10k; uneven pulses become even ones; of `VDMOS` models the
  capacitances are lost. Tried on 61 schematics from GitHub (not in the repo): all open
- [x] Snippets (Parts panel, Snippets tab): the selection with its piece of board, six built-in stages; Ctrl+A
- Left: editing an imported part (name, footprint, default value) in the app; a ghost of the snippet under the cursor

## M5: scripting
- [x] Macros (SCRIPTS tab): files in the data folder, an editor with completion and the compiler's messages, four examples,
      Stop; one run is one undo step. CLI `script`
- [x] Parts made by scripts: box or drawn symbol, own footprint, SPICE text or a `Step` run while simulating; five examples
      (LFO, delay line, divider, pin header, SPICE model); edited from the Parts panel or the selected part
- [x] Scripts from elsewhere run only after the user saw and allowed them; opening a project runs no code
- Known limits: programmed parts stay at 0 V in the analyses (response, sweep, at rest); their inputs draw no current;
  scripts cannot shape the 3D body beyond its outline and height. The completion engine added 13 MB, so the size
  budgets went up by 15 MB

## UI pass (after the first human test, 2026-12-13)
- [x] Ribbon with icons (as CheeseCAD), quick access in the title bar, ground and supply buttons with presets,
      net renaming in properties, DC voltage source part, sample circuits in `samples/` and the Examples menu

## M8: stripboard
- [x] Strips, track cuts and links in the model, the analysis and the files; DRC014
- [x] Router (`StripRouter`), quick place and auto layout for strips: all five samples finish from scratch
- [x] Editor (Cut tool, C), both sides, 3D, build sheet, `AddStripboard` in scripts
- [ ] Optional, not made: Falstad and DIYLC import; a snippet's board on a stripboard (its parts go to the tray)

## M9: breadboard
- [x] Grid with rails and gap, half columns as conductors, checks (one lead or wire to a hole)
- [x] Router (rails for ground and supply), quick place and auto layout; all five samples finish (the vibrato and the
      tremolo on 126 columns: two boards end to end)
- [x] Editor, 3D, build sheet with the list of wires, colours by net, `AddBreadboard` in scripts
- [ ] Maybe later: breadboards side by side; parts' leads straight into the rails by the placer; link the top and bottom
      rails instead of long wires over the parts

## M11: PCB
- [x] Rules, tracks, vias, fills, copper connectivity, DRC015 and DRC016; saved in the project
- [x] Router for two layers and for one with links; all five samples finish without errors, with and without a ground fill
- [x] Editor (track tool, X layer, V via, rules in the right panel), 3D, build sheet with the copper, `AddPcb` in scripts
- [x] Gerber X2 and Excellon in one zip (read back with gerbonara), Specctra design out and session in; CLI `gerber|dsn|ses`
- [ ] Route an exported `.dsn` with Freerouting and import its `.ses`: only tested with a hand-written session so far.
      With `CHEESEBOARD_PCB_OUT=<dir>`, `PcbExportTests` writes the designs there and checks a `.ses` of the same name
- [ ] Order a board from the Gerber files, or at least look at them in the board house's viewer
- [ ] Maybe later: surface-mount parts, parts off the 0.1" grid, mounting holes and other outlines, net classes
