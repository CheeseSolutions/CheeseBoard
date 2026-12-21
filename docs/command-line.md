# The command line

`cheeseboard-cli` works on projects without the app: checks, netlists, simulations, production files, 3D models and
scripts. Run it without arguments for the list of commands, e.g.

```sh
cheeseboard-cli check amp.cheeseboard
cheeseboard-cli netlist amp.cheeseboard --format kicad -o amp.net
cheeseboard-cli export amp.cheeseboard --3d amp.step
cheeseboard-cli layout amp.cheeseboard --kind breadboard --time 1m -o amp-laid-out.cheeseboard
```

`layout` runs auto layout on a new board (or, with `--layout`, again on one of the project's layouts) and prints how
tidy the result is: unrouted nets, wires and their length, wires over parts, wires that cross, and the span of the parts.

Every package contains it, next to the app:

| Install | How to run it |
|---|---|
| deb, rpm, AUR | `cheeseboard-cli` |
| Flatpak | `flatpak run --command=cheeseboard-cli io.github.CheeseSolutions.CheeseBoard` |
| AppImage | `./CheeseBoard-linux-x64.AppImage cli`, then the command and its arguments |
| tar.gz | `lib/cheeseboard-cli` |
| Windows (Setup.exe) | `%LOCALAPPDATA%\CheeseBoard\current\cheeseboard-cli.exe` |
| Windows (portable) | `current\cheeseboard-cli.exe` |
| macOS | `CheeseBoard.app/Contents/MacOS/cheeseboard-cli` |

From source: `dotnet run --project src/CheeseBoard.Cli -- check amp.cheeseboard`.
