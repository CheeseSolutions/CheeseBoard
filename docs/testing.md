# Testing

xUnit v3 on Microsoft.Testing.Platform, one project per library. Everything runs headless and without hardware or
network, on Linux, Windows and macOS in CI.

```sh
dotnet test                                                                          # all suites
dotnet test --project tests/CheeseBoard.Core.Tests                                   # one suite
dotnet test --project tests/CheeseBoard.App.Tests --filter-class "*RibbonTests"      # or --filter-method "*undo*"
```

## Suites

| Suite | What it covers |
|---|---|
| `CheeseBoard.Core.Tests` | The document and its edits, connectivity, checks, boards, placers and routers, 3D models, the file format, and the samples |
| `CheeseBoard.Formats.Tests` | Importers and exporters. Exported SPICE netlists run in SpiceSharp and are checked at their bias points; STEP, 3D and Gerber files are checked field by field |
| `CheeseBoard.Simulation.Tests` | Circuits against hand calculations, the goal circuits against stored waveforms (`References/`), the live loop, analyses, audio, and the whole way from a sample to every output (`MaturityGoalTests`) |
| `CheeseBoard.Scripting.Tests` | Macros, parts made by scripts, stopping endless scripts, and trust. Every example script runs |
| `CheeseBoard.App.Tests` | The real app on Avalonia's headless platform, with real pointer and keyboard input; `*RenderTests` draw the screens with Skia |

`.github/workflows/ci.yml` lists each suite with the fewest tests it may run, because tests that fail to start do not
fail the run. Add a new suite there, and raise the number as a suite grows.

## Environment variables

| Variable | Effect |
|---|---|
| `CHEESEBOARD_SNAPSHOTS=<folder>` | The render tests keep their frames there as PNGs: the way to look at the canvases, the boards and the 3D view without a display |
| `CHEESEBOARD_WRITE_SAMPLES=1` | Rewrites `samples/` from `SampleProjects.cs`, each with a perfboard made by auto layout. Run the sample tests again without it to check the result |
| `CHEESEBOARD_WRITE_REFERENCES=1` | Rewrites the stored waveforms, after a deliberate change to the simulation |
| `CHEESEBOARD_PCB_OUT=<folder>` | Keeps the Gerber and `.dsn` files, and checks a routed `.ses` of the same name if there is one |
| `CHEESEBOARD_IMPORT=<folder>` | The import dialog's render test shows the libraries in this folder instead of its own |

## Pitfalls
- **UI thread:** never block on a task there (`GetResult()`): it deadlocks. Run `Dispatcher.UIThread.RunJobs()` until the
  task is done (`Pump` in `LayoutRenderTests`).
- **Avalonia objects** (brushes, pens, controls) must not be in static fields of a test class: test discovery would claim
  the UI thread, and every headless test then fails to start.
- **Timing:** CI machines are slow and busy, and a test that waits also waits for a free thread. Give deadlines of
  minutes, and compare with the time that has really passed, not with the time you asked to sleep.
- **Settling:** a simulated circuit needs its coupling capacitors charged before its output is where you expect it.
  Measure how long that takes before choosing a warm-up.
- **Samples** already have a perfboard: a test that builds its own starts from `Layouts = []`.

## By hand
`tests/ngspice/compare.py` compares the simulation with ngspice, which CI does not have: run it after changing the
simulator or the models (`dotnet build && python3 tests/ngspice/compare.py [path to ngspice]`). A deliberate change of either
also needs new references first: `CHEESEBOARD_WRITE_REFERENCES=1 dotnet test --project tests/CheeseBoard.Simulation.Tests`.
