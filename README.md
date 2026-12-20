<div align="center">
  <img src="packaging/icon/icon.svg" width="128" alt="CheeseBoard icon">

  # CheeseBoard

  **Electronics CAD for hobbyists: schematic, perfboard to PCB layout, simulation and 3D.**

  <!-- cheese:badges -->
  [![CI](https://img.shields.io/github/actions/workflow/status/CheeseSolutions/CheeseBoard/ci.yml?branch=main&label=CI)](https://github.com/CheeseSolutions/CheeseBoard/actions/workflows/ci.yml)
  [![Latest release](https://img.shields.io/github/v/release/CheeseSolutions/CheeseBoard?label=release)](https://github.com/CheeseSolutions/CheeseBoard/releases/latest)
  [![Nightly](https://img.shields.io/github/v/release/CheeseSolutions/CheeseBoard?include_prereleases&label=nightly)](https://github.com/CheeseSolutions/CheeseBoard/releases)
  [![License: GPL-3.0-or-later](https://img.shields.io/badge/license-GPL--3.0--or--later-blue)](LICENSE)
  ![Platforms: Linux | Windows | macOS](https://img.shields.io/badge/platforms-Linux%20%7C%20Windows%20%7C%20macOS-lightgrey)
  <!-- /cheese:badges -->
</div>

CheeseBoard takes a home electronics project from idea to finished board: draw the schematic, try it in an
interactive simulation, then lay it out on a breadboard, perfboard, stripboard or PCB, and export a 3D model for the
enclosure. It aims to be visual and approachable, and to use standard open formats.

## Features
- **Schematic editor**: passives, diodes, transistors, op-amps, tubes, regulators, pots, switches, jacks and more; wires,
  labels and supplies; copy and paste, undo, autosave and recovery
- **Live simulation**: voltage colours and moving current dots on the wires, pots and switches you operate on the
  drawing, a signal generator, and a scope with a lane per probed net
- **Listen** to any net or save it as a WAV, with a recording of yours played through the circuit
- **Analyses**: frequency response with families of curves, DC sweeps, and the voltages, currents and heat at rest
- **Boards**, several per schematic: perfboard, stripboard with track cuts, breadboard, and PCB with one or two copper
  layers. Quick place, Autoroute and Auto layout work on all of them, or place and wire by hand
- **Checks**: electrical rules on the schematic and design rules on each board, marked on the drawing
- **3D view** of the board, with export as STEP (for designing an enclosure in CheeseCAD), glTF, STL and 3MF
- **Output**: a printable build sheet with both sides at actual size, a bill of materials, Gerber and drill files for a
  board house, and SPICE and KiCad netlists
- **Circuits from elsewhere**: open an LTspice schematic (`.asc`) as it was drawn, or a KiCad netlist (`.net`), which
  gets a schematic drawn for it
- **Your own parts**: import KiCad symbols and footprints and SPICE models; they work in every project
- **Snippets**: keep a piece of a circuit with its finished piece of board, and put it into the next project. Six common
  stages are there from the start
- **Scripts** in C#: macros over the open circuit, and parts described by code, down to what they do while simulating
  ([docs/scripting.md](docs/scripting.md))
- **Command line**: `cheeseboard-cli` checks, simulates and exports projects without the app, and comes with every
  package ([docs/command-line.md](docs/command-line.md))
- **Examples** to start from: a first circuit, transistor and tube amplifier stages, a vibrato and a tremolo, each with a
  finished board

## Screenshots
| Dark | Light |
|---|---|
| ![Live simulation of the vibrato, with the scope](docs/screenshots/simulation-dark.png) | ![The same in the light theme](docs/screenshots/simulation-light.png) |
| ![A tremolo's PCB in 3D](docs/screenshots/pcb-3d-dark.png) | ![The vibrato on a perfboard, routed automatically](docs/screenshots/perfboard-light.png) |
| ![The frequency response of a tube stage](docs/screenshots/analysis-dark.png) | |

## Install
<!-- cheese:install -->
**[Download the latest release](https://github.com/CheeseSolutions/CheeseBoard/releases/latest)**

| OS | Recommended | Also available |
|---|---|---|
| Windows | Setup.exe (per user, no admin) | Portable zip. winget: not yet |
| macOS | .dmg | .pkg, zip. Homebrew: not yet |
| Linux | [Flatpak](https://cheesesolutions.github.io/flatpak/io.github.CheeseSolutions.CheeseBoard.flatpakref) (`io.github.CheeseSolutions.CheeseBoard`) or AppImage | [apt/dnf repo](https://cheesesolutions.github.io/packages/) (`cheeseboard`), .deb, .rpm, tar.gz. AUR: not yet |

Nightly builds: the pre-releases on the [releases page](https://github.com/CheeseSolutions/CheeseBoard/releases); a nightly install updates to newer nightlies.
<!-- /cheese:install -->

## Updating
In-app updates for Setup.exe, portable, AppImage and macOS installs; package-manager installs show a notice and update
through the package manager. Nightly builds: install one from the releases page; it updates to newer nightlies (the
"Nightly builds" setting).

## Development
You need the .NET 11 SDK on Linux, Windows or macOS.

```sh
dotnet build
dotnet test
dotnet run --project src/CheeseBoard.App
```

[docs/development.md](docs/development.md) has the prerequisites per OS, packaging and the environment variables,
[docs/testing.md](docs/testing.md) the test suites, and [docs/architecture.md](docs/architecture.md) the design.

## Contributing
PRs welcome. Sign off commits (`git commit -s`, DCO) and add a changelog fragment (`changes/unreleased/`). See
[CONTRIBUTING.md](CONTRIBUTING.md).

## License
<!-- cheese:footer -->
[GPL-3.0-or-later](LICENSE). Part of the [CheeseHub](https://github.com/CheeseSolutions/CheeseHub) suite.
<!-- /cheese:footer -->
