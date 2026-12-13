# Architecture

The generated template's shape. The domain architecture (schematic model, layouts, simulation, 3D, formats) is
being planned from `work/initial-brief.md` and is written here once agreed.

```
CheeseBoard.App ──► CheeseBoard.Core
CheeseBoard.Cli ──► CheeseBoard.Core
```

- **CheeseBoard.Core**: the domain. No UI references; AOT-compatible; this is the app's API.
- **CheeseBoard.App**: `Program` runs the updater's startup hooks, then `AppMain` composes the app from the CheeseHub
  runtime packages: `AppPaths` (folders), `AppLog` (rolling log), `JsonSettingsStore<Settings>` (settings),
  `UpdateFlow` (updates); then Avalonia starts `App` (CheeseTheme: the suite palette and accent) and `MainWindow`
  (CheeseSolutions.Avalonia window chrome, `WindowPlacement`, update banner and What's new) on `MainViewModel`.
- **CheeseBoard.Cli**: a command line over the Core.
