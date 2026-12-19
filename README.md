<div align="center">
  <img src="packaging/icon/icon.svg" width="128" alt="CheeseBoard icon">

  # CheeseBoard

  **Electronics CAD for hobbyists: schematic, perfboard to PCB layout, simulation and 3D.**

  <!-- cheese:badges -->
  [![CI](https://img.shields.io/github/actions/workflow/status/CheeseSolutions/CheeseBoard/ci.yml?branch=main&label=CI)](https://github.com/CheeseSolutions/CheeseBoard/actions/workflows/ci.yml)
  [![Nightly](https://img.shields.io/github/v/release/CheeseSolutions/CheeseBoard?include_prereleases&label=nightly)](https://github.com/CheeseSolutions/CheeseBoard/releases)
  [![License: GPL-3.0-or-later](https://img.shields.io/badge/license-GPL--3.0--or--later-blue)](LICENSE)
  ![Platforms: Linux | Windows | macOS](https://img.shields.io/badge/platforms-Linux%20%7C%20Windows%20%7C%20macOS-lightgrey)
  <!-- /cheese:badges -->
</div>

CheeseBoard takes a home electronics project from idea to finished board: draw the schematic, try it in an
interactive simulation, then lay it out on a breadboard, perfboard, stripboard or PCB, and export a 3D model for the
enclosure. It aims to be visual and approachable, and to use standard open formats.

Early development, before the first release. Built so far:

## Features
- **Your own parts**: import KiCad symbols and footprints and SPICE models; they work in every project.
- **Circuits from elsewhere**: open an LTspice schematic (`.asc`) as it was drawn, or a KiCad netlist (`.net`), which
  gets a schematic drawn for it. Redraw does the same to your own.
- **Snippets**: keep a piece of a circuit, with its piece of finished board, and put it into the next one. A few common
  stages are there from the start.
- **Scripts** in C#: macros over the open circuit, and parts described by code, down to what they do while simulating
  (an LFO, a delay line); see `docs/scripting.md`
- **Schematic editor**: parts library (passives, diodes, BJTs, JFETs, MOSFETs, op-amps, triodes and pentodes,
  sources, switches, jacks), wires, net labels, supply rails, copy and paste, undo, autosave and recovery
- **Live simulation** (SpiceSharp): voltage colours and moving current dots on the wires, readouts on hover, pots and
  switches you operate on the drawing, a signal generator, and a scope with a lane per probed net; listen to any net or save it as a WAV,
  with a recording of yours through the circuit
- **Analyses**: frequency response with families of curves, DC sweeps, and the voltages, currents and heat at rest
- **Checks**: an electrical rules check on the schematic and a design rules check on each board, marked on the
  drawing
- **Perfboard layouts** (several per schematic): a tray of parts, drag and rotate, bare wire and jumpers, a mirrored
  solder-side view, realistic footprints with colour bands, and Quick place, Autoroute and Auto layout
- **Stripboard layouts**: copper strips with track cuts and wire links, placed and routed automatically too
- **Breadboard layouts**: rails, ICs over the gap and wires coloured by net, with a printable list of the wires
- **PCB layouts**: tracks and vias on one or two copper layers, a ground fill, clearance checks, an autorouter, and
  Gerber and drill files for a board house
- **Output**: SPICE and KiCad netlists, a bill of materials, a printable build sheet (both sides at actual size), and
  the board in 3D, viewed in the app or exported as glTF, STL, 3MF or STEP (for enclosure design in CheeseCAD)
- **Command line** (`cheeseboard-cli`): info, nets, check, drc, netlist, bom, simulate, response, rest, listen, board, export --3d, gerber, dsn, ses, import, parts, script, part. It comes with every package
  ([where to find it](docs/command-line.md))
- Sample circuits: a starter, class-A transistor and tube stages, and a JFET/BJT vibrato, each with a finished board


## Screenshots
| Dark | Light |
|---|---|
| ![Live simulation of the vibrato, with the scope](docs/screenshots/simulation-dark.png) | ![The same in the light theme](docs/screenshots/simulation-light.png) |
| ![A tremolo's PCB in 3D](docs/screenshots/pcb-3d-dark.png) | ![The vibrato on a perfboard, routed automatically](docs/screenshots/perfboard-light.png) |
| ![The frequency response of a tube stage](docs/screenshots/analysis-dark.png) | |

## Install
<!-- cheese:install -->
Not yet: there are no releases. Build from source (see [Development](#development)).

Nightly builds: the pre-releases on the [releases page](https://github.com/CheeseSolutions/CheeseBoard/releases); a nightly install updates to newer nightlies.
<!-- /cheese:install -->

## Updating
In-app updates for Setup.exe, portable, AppImage and macOS installs; package-manager installs show a notice and update
through the package manager. Nightly builds: install one from the releases page; it updates to newer nightlies (the
"Nightly builds" setting).

## Development
Prerequisites: the .NET 11 SDK (`global.json`: 11.0.100 or a later feature band) on Linux, Windows or macOS.
Packaging on Linux also needs `squashfs-tools` (AppImage) and nfpm or podman/docker (.deb, .rpm).

```sh
dotnet build
dotnet test
dotnet run --project src/CheeseBoard.App
dotnet tool restore                                # once: the cheese tool and vpk
dotnet cheese publish -r linux-x64                 # self-contained publish + the size budget in cheese.json
dotnet cheese package -r linux-x64 --version 0.1.0 # every package format of the RID, on its own OS
```

## Contributing
PRs welcome. Sign off commits (`git commit -s`, DCO) and add a changelog fragment (`changes/unreleased/`). See
[CONTRIBUTING.md](CONTRIBUTING.md).

## License
<!-- cheese:footer -->
[GPL-3.0-or-later](LICENSE). Part of the [CheeseHub](https://github.com/CheeseSolutions/CheeseHub) suite.
<!-- /cheese:footer -->
