<div align="center">
  <img src="packaging/icon/icon.svg" width="128" alt="CheeseBoard icon">

  # CheeseBoard

  **TODO: one line on what CheeseBoard is and for whom.**

  <!-- cheese:badges -->
  [![CI](https://img.shields.io/github/actions/workflow/status/CheeseSolutions/CheeseBoard/ci.yml?branch=main&label=CI)](https://github.com/CheeseSolutions/CheeseBoard/actions/workflows/ci.yml)
  [![Nightly](https://img.shields.io/github/v/release/CheeseSolutions/CheeseBoard?include_prereleases&label=nightly)](https://github.com/CheeseSolutions/CheeseBoard/releases)
  [![License: GPL-3.0-or-later](https://img.shields.io/badge/license-GPL--3.0--or--later-blue)](LICENSE)
  ![Platforms: Linux | Windows | macOS](https://img.shields.io/badge/platforms-Linux%20%7C%20Windows%20%7C%20macOS-lightgrey)
  <!-- /cheese:badges -->
</div>

TODO: two or three sentences on the problem CheeseBoard solves and why it is nice.

## Features
- TODO

## Screenshots
Not yet.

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
dotnet cheese publish -r linux-x64                 # Native AOT publish + the size budget in cheese.json
dotnet cheese package -r linux-x64 --version 0.1.0 # every package format of the RID, on its own OS
```

## Contributing
PRs welcome. Sign off commits (`git commit -s`, DCO) and add a changelog fragment (`changes/unreleased/`). See
[CONTRIBUTING.md](CONTRIBUTING.md).

## License
<!-- cheese:footer -->
[GPL-3.0-or-later](LICENSE). Part of the [CheeseHub](https://github.com/CheeseSolutions/CheeseHub) suite.
<!-- /cheese:footer -->
