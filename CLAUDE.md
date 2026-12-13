# CheeseBoard

@.claude/suite.md

CheeseBoard is a hobbyist electronics CAD: draw a schematic, lay it out on a perfboard, stripboard (veroboard),
breadboard or PCB (several layouts per schematic), simulate it interactively, check it for basic errors, and view and
export the finished board in 3D (e.g. for enclosure design in CheeseCAD). Stack: .NET 11, C#, Avalonia
with CheeseSolutions.Avalonia (suite theme, icons, window chrome, update banner). No Native AOT: Roslyn
scripting (M5) needs the JIT, so releases are self-contained and untrimmed (the suite exception, hub app profile).

## Status: planning
The app is a freshly generated template; nothing domain-specific exists yet. **Start with `work/initial-brief.md`**:
the user's brief and the initial task (research on reliability and extensibility, import/export formats,
architecture, milestones, questions for the user). Write the results as `work/` plans first; ask the user about
anything vague before deciding it; move agreed conclusions into `docs/` (`architecture.md`, and e.g. `formats.md`,
`milestones.md`). Maturity goal: design a class-A amp or a vibrato pedal, simulate it, lay it out on a perfboard and
export a 3D model and a standard netlist.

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

## Project map
| Project | What |
|---|---|
| `src/CheeseBoard.Core` | The headless domain and the app's API: no UI references, AOT-compatible |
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
