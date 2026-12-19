# Development

CheeseBoard is C# (.NET 11) with Avalonia. It has no native code of its own. The design is in
[architecture.md](architecture.md), the tests in [testing.md](testing.md).

## Prerequisites

| OS | Needed |
|---|---|
| All | The .NET 11 SDK (`global.json`: 11.0.100 or a later feature band); nuget.org reachable for `CheeseSolutions.Sdk` |
| Linux | To hear a circuit: PipeWire's, PulseAudio's or ALSA's player (`pw-play`, `paplay` or `aplay`). To package: `squashfs-tools` (AppImage), and nfpm or podman/docker (.deb, .rpm) |
| Windows, macOS | Nothing more |

## Build, run, test

```sh
dotnet build                                            # warnings are errors
dotnet test
dotnet run --project src/CheeseBoard.App                # or: -- samples/vibrato.cheeseboard
dotnet run --project src/CheeseBoard.Cli -- check samples/vibrato.cheeseboard
dotnet format CheeseBoard.slnx --severity warn          # fix code style (CI checks it with --verify-no-changes)
```

Build settings and shared package versions come from `CheeseSolutions.Sdk` (`global.json` → `msbuild-sdks`; CheeseHub
[`docs/guides/sdk.md`](https://github.com/CheeseSolutions/CheeseHub/blob/main/docs/guides/sdk.md)). Code style comes from
`.editorconfig`, which CheeseHub manages: change it there, not here.

`dotnet tool restore` then `dotnet cheese doctor` checks the repo against the suite's standards (CI runs it with
`--strict`: any warning fails). An accepted deviation goes in `cheese.json` with its reason.

## Package

```sh
dotnet tool restore                                     # once: the cheese tool and vpk
dotnet cheese publish -r linux-x64                      # artifacts/publish/linux-x64: the app and cheeseboard-cli
dotnet cheese package -r linux-x64 --version 0.1.0      # every package format of the RID, on its own OS
```

- The publish is self-contained, without trimming or Native AOT: scripts are compiled by Roslyn at run time
  ([architecture.md](architecture.md#publishing-no-native-aot)).
- `cheese.json` has a size budget per RID; a publish over it fails. Raise it only for a reason, and say which.
- The app's publish brings `cheeseboard-cli` along (`CheesePublishCli` in `CheeseBoard.App.csproj`), and
  [command-line.md](command-line.md) says where each package has it.
- `Program.Main` calls `VelopackApp.Build()…Run()` itself, first of all: `vpk pack` refuses a build without it.
- A new bundled component goes into `THIRD-PARTY-NOTICES.md`.

Releases, nightlies and the release PR work the same in every app: CheeseHub
[`docs/guides/release-process.md`](https://github.com/CheeseSolutions/CheeseHub/blob/main/docs/guides/release-process.md).

## Folders

| | Linux | Windows | macOS |
|---|---|---|---|
| Settings | `~/.config/CheeseHub/CheeseBoard` | `%APPDATA%\CheeseHub\CheeseBoard` | `~/Library/Application Support/CheeseHub/CheeseBoard` |
| Data: own parts, snippets, macros, autosaves | `~/.local/share/CheeseHub/CheeseBoard` | `%LOCALAPPDATA%\CheeseHub\CheeseBoard` | `~/Library/Application Support/CheeseHub/CheeseBoard/Data` |
| Logs | `logs` in the data folder | `logs` in the data folder | `~/Library/Logs/CheeseHub/CheeseBoard` |

## Environment variables

- `CHEESEBOARD_HOME=<folder>`: moves all of these folders there. Use it to try something without touching your own
  settings and parts.
- `CHEESEBOARD_UPDATE_SOURCE=<folder or URL>`: reads updates from there instead of GitHub, to try an update between two
  local packages.
- The tests have their own: [testing.md](testing.md#environment-variables).

## Screenshots

The render tests draw every screen without a display: `CHEESEBOARD_SNAPSHOTS=<folder>` keeps their frames as PNGs. The
pictures in `docs/screenshots/` (README, store description) are five of them; to renew them after a change to the UI:

```sh
CHEESEBOARD_SNAPSHOTS=/tmp/shots dotnet test --project tests/CheeseBoard.App.Tests --filter-class "*RenderTests"
for p in live-dark:simulation-dark live-light:simulation-light board-vibrato-light:perfboard-light \
         Pcb-tremolo-3d:pcb-3d-dark analysis-response-dark:analysis-dark; do
  magick /tmp/shots/${p%%:*}.png -strip docs/screenshots/${p##*:}.png        # ImageMagick
done
```
