# Changelog

All notable changes to this project are documented in this file. The format is based on
[Keep a Changelog](https://keepachangelog.com/en/1.1.0/), and this project adheres to
[Semantic Versioning](https://semver.org/spec/v2.0.0.html). It is generated from `changes/unreleased/` at each
release (`dotnet cheese changes release`).

## [0.2.0] - 2026-12-21

### Added
- Auto layout can search for 1 or 5 minutes, or until you stop it, and running it again improves the board it left. The command line has a layout command that lays out a project and reports how tidy the result is.

### Changed
- Auto layout fits circuits on smaller perfboards with fewer jumpers: the vibrato now fits a 70×90 mm board.
- Auto layout makes much tidier breadboards: wires to the rails go straight up or down to the rail beside them, the rails are joined at the board's end, ground and supply leads go straight into the rails, and there are fewer, shorter wires that rarely cross or run over parts. Perfboards come out a little shorter too.
- Breadboard auto layout keeps wires along the rows and columns, and off the parts: sloping wires, wires across the board and wires hopping over a part's own lead are now rare.

### Fixed
- Auto layout no longer keeps a layout with unrouted nets because it needs less wire than a complete one.

## [0.1.0] - 2026-12-20

### Added
- **Schematic editor** with the parts of a hobbyist's drawer: passives, diodes and LEDs, transistors, op-amps, regulators, the 555, tubes, transformers, pots, switches and jacks. Draw wires, labels, supplies and ground; copy, paste, undo and redraw.

  Transistors and regulators take the real lead order of their part number. Parts can be mounted lying, standing, or off the
  board on wires.

- **Live simulation**: press Run (F5) and the wires show their voltage and current dots move along them, from real time down to 1/100,000. Click switches and drag pots on the drawing, change the signal while it runs, and put nets on the scope.
- **Listen** to any net of a circuit or save it as a WAV, with a recording of yours, or one of two guitar test sounds, played through it.
- **Analyses**: frequency response, also for several settings of a pot or values of a part, DC sweeps, and the voltages, currents and heat of the circuit at rest.
- **Boards**, as many per schematic as you like: perfboard, stripboard, breadboard, and PCB with one or two copper layers. Place and wire by hand, or let Quick place, Autoroute and Auto layout do it.

  Boards can be cropped to what they need and have screw holes. A PCB exports Gerber and drill files for a board house, and
  Specctra files for an outside autorouter.

- **Checks** of the schematic's wiring and of each board, listed in the Problems panel and marked on the drawing.
- **3D view** of every board, with export as STEP for designing an enclosure in CheeseCAD or another CAD, and as glTF, STL and 3MF.
- **Output** for the workbench and for other programs: a printable build sheet with both sides of the board at actual size, a parts list (CSV), and SPICE and KiCad netlists.
- **Import**: LTspice schematics (`.asc`) and KiCad netlists (`.net`) open as projects; KiCad symbols and footprints and SPICE models become parts of your own, in every project.

  What could not be taken over from a file is listed when it opens.

- **Snippets** keep a piece of a circuit with its finished piece of board, to put into the next project. Six common stages are there from the start.
- **Scripts** in C#: macros that change, check, simulate or export the open circuit, and parts described by code, down to what they do while simulating.

  Scripts in a project from someone else run only after you have seen and allowed them.

- **Command line**: `cheeseboard-cli` checks, simulates and exports projects without the app, and comes with every package.

  [Where each package has it](https://github.com/CheeseSolutions/CheeseBoard/blob/main/docs/command-line.md).

- **Examples** to start from, each with a finished board: a first circuit, a transistor and a tube amplifier stage, a vibrato and a tremolo.
- **Light, dark and high contrast** themes, autosave with recovery after a crash, and recent files.
- **Packages** for Linux, Windows and macOS, on x64 and ARM64. The AppImage and the Windows and macOS installs update themselves.
