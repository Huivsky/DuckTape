# Third-party notices

DuckTape is licensed under the GNU General Public License v3.0 or later (see `LICENSE`).
This file lists third-party components distributed with DuckTape or required to run it.
Their licenses stay with their authors.

Last verified: 8 December 2026, against the restored package graph of `src/DuckTape/DuckTape.csproj`.

## NAudio 2.2.1 and its component packages

DuckTape references `NAudio` 2.2.1. The restore graph pulls in these packages, all by Mark Heath
and contributors, all under the MIT license:

| Package | Version | License |
|---|---|---|
| NAudio | 2.2.1 | MIT |
| NAudio.Asio | 2.2.1 | MIT |
| NAudio.Core | 2.2.1 | MIT |
| NAudio.Midi | 2.2.1 | MIT |
| NAudio.Wasapi | 2.2.1 | MIT |
| NAudio.WinForms | 2.2.1 | MIT |
| NAudio.WinMM | 2.2.1 | MIT |

- Project: https://github.com/naudio/NAudio
- Copyright: © Mark Heath 2023 (license text below states "Copyright 2020 Mark Heath")

License text, copied verbatim from `naudio/2.2.1/license.txt` in the local NuGet cache:

```text
Copyright 2020 Mark Heath

Permission is hereby granted, free of charge, to any person obtaining a copy of this software and associated documentation files (the "Software"), to deal in the Software without restriction, including without limitation the rights to use, copy, modify, merge, publish, distribute, sublicense, and/or sell copies of the Software, and to permit persons to whom the Software is furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY, FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM, OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE SOFTWARE.
```

MIT is compatible with GPL-3.0-or-later: MIT-licensed parts may be combined into a GPLv3 work,
and this notice preserves the required copyright and permission text.

## Build-time only

`Microsoft.NET.ILLink.Tasks` 10.0.15 comes from the .NET SDK and is used during publish.
It is not redistributed inside DuckTape builds.

## .NET runtime (portable build only)

DuckTape targets .NET 10 on Windows.

- The framework-dependent build (`dist/DuckTape-win-x64`) does **not** bundle the runtime.
  The user installs the .NET Desktop Runtime from Microsoft under Microsoft's own terms.
- The self-contained build (`dist/DuckTape-win-x64-portable`) embeds Microsoft .NET runtime
  components. Their distribution is governed by Microsoft's .NET Library license terms
  and the applicable third-party notices shipped with the installed SDK/runtime:
  - `C:\Program Files\dotnet\LICENSE.txt`
  - `C:\Program Files\dotnet\ThirdPartyNotices.txt`

The DuckTape publish process copies those two files next to the portable executable as
`DOTNET-LICENSE.txt` and `DOTNET-THIRD-PARTY-NOTICES.txt`. Installers and release archives
must preserve them alongside the executable.

## Assets

Icons, the duck mascot, the HTML concepts in `design/` and all drawings in `MainWindow.xaml`
were made for this project and fall under the project license. The name "DuckTape" and the
duck mark are not licensed by GPLv3; trademark rights, if any, stay with the author.
