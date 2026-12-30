<p align="center">
  <img src="docs/assets/duck-hero.gif" width="240" alt="DuckTape duck bobbing on the water">
</p>

<h1 align="center">This duck keeps your music down</h1>

<p align="center"><strong>Version 0.7.5</strong> · Windows 10/11 x64 · GPL-3.0-or-later</p>

<p align="center">
  <a href="https://github.com/Huivsky/DuckTape/releases/latest"><img src="https://img.shields.io/github/v/release/Huivsky/DuckTape?label=release&color=blue" alt="Latest release"></a>
  <a href="https://github.com/Huivsky/DuckTape/releases"><img src="https://img.shields.io/github/downloads/Huivsky/DuckTape/total?label=downloads" alt="Downloads"></a>
  <a href="https://github.com/Huivsky/DuckTape/blob/main/LICENSE"><img src="https://img.shields.io/github/license/Huivsky/DuckTape?label=license" alt="License"></a>
  <img src="https://img.shields.io/badge/Windows%2010%2F11-x64-0078D6?logo=windows" alt="Windows 10/11 x64">
  <a href="https://github.com/Huivsky/scoop-ducktape"><img src="https://img.shields.io/badge/Scoop-ducktape-2D7BB8" alt="Scoop"></a>
  <a href="https://community.chocolatey.org/packages/ducktape"><img src="https://img.shields.io/badge/Chocolatey-ducktape-8B2332" alt="Chocolatey"></a>
</p>

<p align="center">
  <a href="https://github.com/Huivsky/DuckTape/releases/latest/download/DuckTape-Setup.exe"><img src="docs/assets/download-button.svg" width="440" height="72" alt="Download DuckTape for Windows"></a>
</p>

<p align="center"><sub>Installer, about 126 MB · <a href="https://github.com/Huivsky/DuckTape/releases/latest">all releases and SHA-256</a> · <a href="docs/BETA.md">how to help with testing</a></sub></p>

<p align="center"><a href="README.md">Русский</a> · <strong>English</strong></p>

DuckTape automatically lowers Spotify, Yandex Music, a browser or a game when someone talks in Discord, Telegram or another voice chat. Volume returns smoothly on its own, and there are also profiles, hotkeys, microphone mode, tray controls and auto-updates.

## Why DuckTape

You are listening to music in Spotify, Yandex Music or a browser, and a friend starts talking in Discord, Telegram or another voice chat. DuckTape smoothly lowers the music while the voice is active and brings the volume back when the conversation ends. No need to open the Windows volume mixer or pause the music every time.

## Installation

1. Download [DuckTape-Setup.exe](https://github.com/Huivsky/DuckTape/releases/latest/download/DuckTape-Setup.exe).
2. Run the installer and go through the short tutorial. Administrator rights are not required.
3. Turn DuckTape on with the power button.

Or install with Scoop:

```powershell
scoop bucket add ducktape https://github.com/Huivsky/scoop-ducktape
scoop install ducktape
```

Or install with Chocolatey:

```powershell
choco install ducktape
```

WinGet: the `Hoovsky.DuckTape` package is awaiting moderation, and `winget install Hoovsky.DuckTape` will work after it is approved.

Copies installed through Scoop, WinGet or Chocolatey update through the package manager (`scoop update ducktape`, `winget upgrade Hoovsky.DuckTape`, `choco upgrade ducktape`), not through the built-in updater.

The build is currently unsigned, so Windows SmartScreen may warn about an unknown publisher. Click "More info" and "Run anyway". The installer SHA-256 is listed on the [release page](https://github.com/Huivsky/DuckTape/releases/latest). If an antivirus flags the file, do not disable protection: follow the [antivirus guide](docs/ANTIVIRUS.md) (in Russian).

## Voice on the left, music on the right

<p align="center">
  <img src="docs/assets/tape.gif" width="827" alt="DuckTape sound tape: voice ducks Yandex Music to 20%, music returns to 100%, then the target disappears and its waveform trace vanishes">
</p>

<p align="center"><sub>While someone is speaking in a voice chat, the music stays audible but quieter. When the conversation ends, the volume returns smoothly.</sub></p>

## Quick setup without numbers

<p align="center">
  <img src="docs/assets/quick-setup.gif" width="880" alt="Three Quick Setup cards: voice sensitivity, ducking level and a reaction speed switch with an explanation">
</p>

<p align="center"><sub>Voice sensitivity, ducking level and reaction speed are adjusted with sliders and ready-made presets. Fine tuning stays in the settings.</sub></p>

## Your own apps and levels

<p align="center">
  <img src="docs/assets/apps.png" width="797" alt="List of apps that get quieter: Yandex Music, Chrome, Spotify, VLC">
</p>

<p align="center"><sub>Each target has its own level and volume limit: Yandex Music can be ducked harder than a browser or a game.</sub></p>

## Feedback

Version `0.7.5`: the main scenario works, and the installer and auto-updates are ready. Report bugs and ideas in [Issues](https://github.com/Huivsky/DuckTape/issues/new/choose), and report vulnerabilities privately as described in [docs/SECURITY.md](docs/SECURITY.md).

If you tested DuckTape, please fill in the short [Google Form](https://docs.google.com/forms/d/e/1FAIpQLScDw4sP0ufDLYdqi-VLXOiS8ds2zU-w1ld52MbgaGNtlb-vpw/viewform): 9 questions, about a minute. The Leave feedback link is also available in Settings and in What's new. Details and the question list are in [docs/FEEDBACK.md](docs/FEEDBACK.md).

## Documentation

[Guide (RU)](docs/GUIDE.md) · [building from source (RU)](docs/DEVELOPMENT.md) · [changelog (RU)](docs/CHANGELOG.md) · [privacy (RU)](docs/PRIVACY.md) · [code signing (RU)](docs/CODE_SIGNING_POLICY.md) · [antivirus (RU)](docs/ANTIVIRUS.md) · [distribution (RU)](docs/DISTRIBUTION.md) · [third-party notices](docs/THIRD-PARTY-NOTICES.md)

## Code signing policy

DuckTape builds are currently unsigned: the SignPath Foundation application was not approved, and code signing is not connected. Windows SmartScreen may warn about an unknown publisher. Full policy: [docs/CODE_SIGNING_POLICY.md](docs/CODE_SIGNING_POLICY.md).

## License

Copyright © 2026 Hoovsky.

DuckTape is distributed under the terms of the **GNU General Public License version 3 or any later version** (`GPL-3.0-or-later`). Full text: [LICENSE](LICENSE). The source code is open and the ready-to-use builds are free.
