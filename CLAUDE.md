# CheeseBoard

@.claude/suite.md

CheeseBoard is a hobbyist electronics CAD: draw a schematic, lay it out on a perfboard, stripboard (veroboard),
breadboard or PCB (several layouts per schematic), simulate it interactively, check it for basic errors, and view and
export the finished board in 3D (e.g. for enclosure design in CheeseCAD). Stack: .NET 11, C#, Avalonia
with CheeseSolutions.Avalonia (suite theme, icons, window chrome, update banner). No Native AOT: Roslyn
scripting (M5) needs the JIT, so releases are self-contained and untrimmed (the suite exception, hub app profile).

## Status: M0–M11 done; user testing and the first release are next
The design is in `docs/architecture.md`, the milestones in `docs/milestones.md`, the formats in `docs/formats.md`;
progress, open decisions and where to pick up in `work/status.md`. Maturity goal (end of M4): design a class-A amp (transistor and tube) and a JFET/BJT
vibrato, simulate them live, lay them out on a perfboard and export a 3D model and a SPICE and KiCad netlist.
Domain pieces are ported from PerfCad (`~/Development/PerfCad`, the author's earlier perfboard CAD); its UI is not.

The suite's rules for working here (git, checks, CI, releases) are in `.claude/suite.md`, imported above; the
`cheesehub` Claude Code plugin (`.claude/settings.json`) brings the suite's skills.

## Commands
```sh
dotnet build
dotnet test
dotnet run --project src/CheeseBoard.App
dotnet tool restore                                  # once: the cheese tool and vpk
dotnet cheese doctor --strict                        # the repo against the CheeseHub standards
dotnet cheese publish -r linux-x64                   # self-contained publish + the size budget in cheese.json
dotnet cheese package -r linux-x64 --version 0.1.0   # every format of the RID, on its own OS
dotnet cheese changes add --type added --summary "…" # a changelog fragment (or the write-changelog-fragment skill)
```

## Test switches and pitfalls
- `CHEESEBOARD_SNAPSHOTS=<dir>`: the headless render tests (`*RenderTests`) write PNGs there: the way to look at the
  canvases, the board and the 3D view without a display.
- `CHEESEBOARD_WRITE_SAMPLES=1`: rewrites `samples/` (each with a "Perfboard" layout made by `AutoLayout`, one
  worker, 24 rounds); run the sample tests once more without it to check the result.
- `CHEESEBOARD_WRITE_REFERENCES=1`: rewrites the simulation reference waveforms (`tests/CheeseBoard.Simulation.Tests/References`).
- `CHEESEBOARD_PCB_OUT=<dir>`: `PcbExportTests` writes Gerber and `.dsn` files there, and checks a routed `.ses` of the same name.
- Headless UI tests: never block on a task with `GetResult()` on the UI thread (it deadlocks); pump
  `Dispatcher.UIThread.RunJobs()` until it completes.
- Tests that build a layout from a sample start from `Layouts = []`: the samples already carry one.

## Project map
| Project | What |
|---|---|
| `src/CheeseBoard.Core` | The headless domain and the app's API: no UI references, AOT-compatible |
| `src/CheeseBoard.Scripting` | C# scripts (Roslyn): macros and parts; examples in `Examples/` (the tests run them) |
| `src/CheeseBoard.App` | The app: composition (`AppMain`: folders, log, settings, updater), `App` (theme), `MainWindow` + `MainViewModel` |
| `src/CheeseBoard.Cli` | A headless command line over the Core (if present) |
| `tests/` | One xUnit v3 test project per project with logic (Microsoft.Testing.Platform) |

## Rules
- Dependencies point inward: App → Core, never the reverse.
- Colours come from the theme (`{DynamicResource Accent}`, `Surface`, `Text`, ...; CheeseSolutions.Avalonia), icons from
  `cs:Icons`, never hard-coded. Compiled bindings (`x:DataType`) only, and
  source-generated JSON: checked at build time, and the Core stays AOT-compatible.
- Settings, data, cache and logs go through `AppPaths` (`CHEESEBOARD_HOME` moves them all); never hard-code a folder.

## Docs
- `docs/`: permanent docs (`architecture.md`). Keep them true.
- `work/`: transient notes (plans, status, hand-overs). Prune when done.
