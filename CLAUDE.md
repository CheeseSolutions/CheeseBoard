# CheeseBoard

@.claude/suite.md

CheeseBoard is a hobbyist electronics CAD: draw a schematic, lay it out on a perfboard, stripboard (veroboard),
breadboard or PCB (several layouts per schematic), simulate it interactively, check it for basic errors, and view and
export the finished board in 3D (e.g. for enclosure design in CheeseCAD). Stack: .NET 11, C#, Avalonia with
CheeseSolutions.Avalonia (suite theme, icons, window chrome, update banner), SpiceSharp for the simulation, Roslyn for
C# scripts. Scripting needs the JIT, so there is no Native AOT: releases are self-contained and untrimmed (a recorded
exception, hub app profile). Some domain code is ported from PerfCad, the author's earlier perfboard CAD.

The suite's rules for working here (git, checks, CI, releases) are in `.claude/suite.md`, imported above; the
`cheesehub` Claude Code plugin (`.claude/settings.json`) brings the suite's skills.

## Commands
```sh
dotnet build                                         # warnings are errors
dotnet test                                          # or --project tests/<suite> --filter-class "*Name"
dotnet run --project src/CheeseBoard.App -- samples/vibrato.cheeseboard
dotnet run --project src/CheeseBoard.Cli             # lists the commands of cheeseboard-cli
CHEESEBOARD_SNAPSHOTS=<dir> dotnet test --project tests/CheeseBoard.App.Tests --filter-class "*RenderTests"  # screens as PNGs
dotnet tool restore                                  # once: the cheese tool and vpk
dotnet cheese doctor --strict                        # the repo against the CheeseHub standards
dotnet cheese publish -r linux-x64                   # self-contained publish + the size budget in cheese.json
dotnet cheese package -r linux-x64 --version 0.1.0   # every format of the RID, on its own OS
dotnet cheese changes add --type added --summary "…" # a changelog fragment (or the write-changelog-fragment skill)
```

## Project map
| Project | What |
|---|---|
| `src/CheeseBoard.Core` | The headless domain: document, edits and undo, parts, connectivity, checks, layouts, placers and routers, 3D models, the file format. No UI, no packages |
| `src/CheeseBoard.Formats` | Import and export: SPICE, KiCad, LTspice, BOM, build sheet, Gerber, Specctra, glTF/STL/3MF, STEP; the SPICE models that ship |
| `src/CheeseBoard.Simulation` | SpiceSharp behind `CircuitSimulation`, the live loop, scope samples, analyses, audio |
| `src/CheeseBoard.Scripting` | C# scripts (Roslyn): macros and parts, trust; examples in `Examples/` (the tests run them) |
| `src/CheeseBoard.App` | The Avalonia app: composition (`AppMain`: folders, log, settings, updater), `MainWindow`, and the editors in `Schematic/`, `Layouts/` and `Scripts/` |
| `src/CheeseBoard.Cli` | `cheeseboard-cli`: the same without a window |
| `tests/*` | One test project per library and one for the app; `tests/ngspice` is a comparison run by hand |
| `samples/` | The example circuits, written by the tests (`SampleProjects.cs`) |
| `packaging/` | Icon, Linux desktop file, metainfo and MIME type, deb/rpm, Flatpak, AUR and winget templates |

References: Formats → Core; Simulation → Formats; Scripting → Simulation; App and Cli → all four.

## Rules
- Dependencies point inward; the Core never knows about the UI or a format other than its own.
- Documents are immutable: every change is an edit through `History`, so undo works. Nets, checks and the simulation
  netlist are derived, never stored.
- Opening a project runs no code: scripts from elsewhere run only after the user allowed them. Keep it that way.
- Files people have saved must open: a change to the format needs a new version and a migration.
- JFET models must not have `RD` or `RS`: SpiceSharp's JFET then conducts nothing, without a warning.
- Never paste a vendor's SPICE model into the app: ours are fitted to datasheets (`docs/models.md`).
- Read the pitfalls in `docs/testing.md` before writing a test that waits or uses the UI thread.
- Colours come from the theme (`{DynamicResource Accent}`, `Surface`, `Text`, ...; CheeseSolutions.Avalonia), icons from
  `cs:Icons`, never hard-coded. Compiled bindings (`x:DataType`) only, and
  source-generated JSON: checked at build time, and the Core stays AOT-compatible.
- Settings, data, cache and logs go through `AppPaths` (`CHEESEBOARD_HOME` moves them all); never hard-code a folder.

## Docs
- `docs/architecture.md`: the design and the reasons behind it. `docs/formats.md`: every format.
  `docs/models.md`: the datasheet behind each SPICE model.
- `docs/development.md`: prerequisites, packaging, folders, environment variables, screenshots.
- `docs/testing.md`: the suites, their environment variables, pitfalls.
- `docs/scripting.md`, `docs/command-line.md`: for users.
- `work/status.md`: what is open and the known limits; `work/milestones.md`: the plan CheeseBoard was built to.
- Suite migration and release checklist: `work/migrations/cheeseboard.md` in CheeseHub.
