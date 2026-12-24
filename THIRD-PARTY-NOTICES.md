# Third-party notices

The MIT license in `LICENSE` covers the original agterm-win code. The following components keep their own licenses. For the Microsoft SDK files in the release zip, see `MICROSOFT-TERMS.txt`.

This repository contains material from the first four projects below. The first three are under the MIT License, and the icon names are under CC BY 4.0. The rest are libraries that a published build carries beside the exe; their license texts are in the `licenses` folder.

## agterm

Source: https://github.com/umputun/agterm

Used in this repository:

- The control API: command names, arguments, results and error strings, the keymap grammar, the builtin action names and the settings and snapshot field names. `parity/surface.json` records them.
- Tests ported from agterm, in the `Ported` folders under `tests/`.
- The agent skill in `plugins/agterm/skills/agterm`, adapted to Windows.
- The `agterm` terminal theme in `src/AgTerm.Xterm/Themes/agterm`.
- `CONTRIBUTING.md`, adapted from upstream's contributing guide.

```
MIT License

Copyright (c) 2026 Umputun

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.
```

## xterm.js

Source: https://github.com/xtermjs/xterm.js

Used in this repository: `xterm.js`, `xterm.css`, `addon-fit.js`, `addon-search.js` and `addon-serialize.js` in `src/AgTerm.Xterm/Assets/vendor`. `MANIFEST.md` in that folder lists the versions.

```
Copyright (c) 2017-2019, The xterm.js authors (https://github.com/xtermjs/xterm.js)
Copyright (c) 2014-2016, SourceLair Private Company (https://www.sourcelair.com)
Copyright (c) 2012-2013, Christopher Jeffrey (https://github.com/chjj/)

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in
all copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN
THE SOFTWARE.
```

Two addons carry their own copyright line under the same license: `addon-fit` is Copyright (c) 2019, The xterm.js authors, and `addon-search` is Copyright (c) 2017, The xterm.js authors. `addon-serialize` has no notice of its own and is covered by the notice above.

## iTerm2-Color-Schemes

Source: https://github.com/mbadolato/iTerm2-Color-Schemes

Used in this repository: the Ghostty theme pack in `src/AgTerm.Xterm/Themes/ghostty`. `src/AgTerm.Xterm/Themes/SOURCE.md` names the archive it came from. The license text below is also kept beside the themes, as `LICENSE` in the `Themes` folder.

```
MIT License

Copyright (c) 2011 to Present Mark Badolato

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.

This license covers the iTerm-Color-Schemes repository collection of themes.

The copyright/license for each individual theme belongs to the author of that theme.
```

## Segoe Fluent Icons names

Source: https://github.com/MicrosoftDocs/windows-dev-docs, file `hub/apps/design/iconography/segoe-fluent-icons-font.md` on the `docs` branch. Copyright Microsoft. Licensed under Creative Commons Attribution 4.0 International (CC BY 4.0): https://creativecommons.org/licenses/by/4.0/

Used in this repository: the icon names and code points were extracted from that file into `src/AgTerm.Core/Icons/segoe-fluent-icons.tsv`. No other text or image of the file is included. `src/AgTerm.Core/Icons/SOURCE.md` names the commit and the regenerate command.

## .NET runtime

The .NET 10 runtime, published self-contained with the app. MIT License: `licenses\dotnet-runtime-LICENSE.txt`. Its third-party notices, copied from runtime 10.0.16: `licenses\dotnet-runtime-THIRD-PARTY-NOTICES.txt`. Those notices name two licenses without printing them: MsQuic (`msquic.dll` 2.5.12), MIT License: `licenses\msquic-LICENSE.txt`, and the Apache License 2.0: `licenses\Apache-2.0.txt`.

## Windows App SDK

Windows App SDK 2.7.2: the WinUI, Base, Foundation and InteractiveExperiences packages. Microsoft Software License Terms: `licenses\windows-app-sdk-license.txt`. Notices: `licenses\windows-app-sdk-winui-NOTICE.txt` and `licenses\windows-app-sdk-base-NOTICE.txt`. See also `MICROSOFT-TERMS.txt`.

## Windows SDK projections

`Microsoft.Windows.SDK.NET.dll` and `WinRT.Runtime.dll` from Microsoft.Windows.SDK.NET.Ref 10.0.26100.57. Microsoft Software License Terms for the Windows SDK: `licenses\windows-sdk-license.txt`. See also `MICROSOFT-TERMS.txt`.

## WebView2

Microsoft.Web.WebView2 1.0.3719.77: `Microsoft.Web.WebView2.Core.dll`, `Microsoft.Web.WebView2.Core.Projection.dll` and `WebView2Loader.dll`. BSD-style license: `licenses\webview2-LICENSE.txt`. Notices: `licenses\webview2-NOTICE.txt`.

## Markdig

Markdig 1.4.0 (`Markdig.dll`). BSD 2-Clause License: `licenses\markdig-LICENSE.txt`.

## System.CommandLine

System.CommandLine 2.0.10, compiled into `agtermctl.exe`. MIT License: `licenses\System.CommandLine-LICENSE.txt`.
