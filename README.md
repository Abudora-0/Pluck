<p align="center">
  <img src="assets/banner.png" alt="Pluck: fast file search beside every Windows Open and Save dialog" width="720">
</p>

<p align="center">
  <a href="https://pluck-ochre.vercel.app"><img src="https://img.shields.io/badge/website-pluck--ochre.vercel.app-ffd84a?style=flat-square&labelColor=12144b" alt="Website"></a>
  <img src="https://img.shields.io/badge/version-0.1.0-3a2bd6?style=flat-square&labelColor=12144b" alt="Version 0.1.0">
  <img src="https://img.shields.io/badge/Windows-10%20%7C%2011-3a2bd6?style=flat-square&labelColor=12144b" alt="Windows 10 and 11">
  <img src="https://img.shields.io/badge/.NET-10-3a2bd6?style=flat-square&labelColor=12144b" alt=".NET 10">
  <img src="https://img.shields.io/badge/telemetry-none-3a2bd6?style=flat-square&labelColor=12144b" alt="No telemetry">
</p>

<p align="center">
  <a href="https://pluck-ochre.vercel.app">Website and live demo</a> ·
  <a href="https://pluck-ochre.vercel.app/#download">Download</a> ·
  <a href="https://github.com/Abudora-0/Pluck/releases">Releases</a>
</p>

Pluck is a small Windows tray app that saves you the folder hunt when another app asks for a file. It puts a search panel next to any Open or Save dialog. Type part of a name, press Enter, and Pluck writes the path into the dialog's file name box and confirms it.

Your files stay on your PC. Pluck makes no network calls and has no telemetry.

![The Pluck panel beside an Open dialog, from the demo on the website](assets/demo.png)

## Download

| Build | Size | Needs |
| --- | --- | --- |
| [Standalone](https://pluck-ochre.vercel.app/downloads/Pluck-0.1.0-win-x64-standalone.zip) | 62 MB | Nothing extra. Start here. |
| [Small](https://pluck-ochre.vercel.app/downloads/Pluck-0.1.0-win-x64.zip) | 2 MB | [.NET 10 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/10.0) |

Unzip either one and run `Pluck.exe`. You need Windows 10 or 11 (64-bit) and the Microsoft Edge WebView2 Runtime, which current Windows already has. The builds aren't code signed, so SmartScreen may stop you the first time. Choose More info, then Run anyway.

The same zips are attached to each [GitHub release](https://github.com/Abudora-0/Pluck/releases), with SHA-256 checksums on the website and in the release notes.

## Using it

Pluck lives in the tray. On first launch it indexes Desktop, Documents and Downloads. Right click the tray icon for Settings, Rescan folders, Open log and Quit. Starting Pluck a second time opens Settings.

| Key | What it does |
| --- | --- |
| Up, Down | Move through results |
| Enter | Open mode: pick the file. Save mode: save into the folder |
| Tab | Open mode: switch between files and folders. With no results: search every local drive |
| Right arrow | Save mode: open the selected folder |
| Left arrow or Backspace on an empty search | Leave the folder |
| Ctrl+N | Add a folder to the index |
| Ctrl+P | Save mode: pin or unpin the selected folder |
| Esc | Dismiss and return to the dialog |
| Ctrl+Space | On a dialog: bring the panel back or focus it. In the panel: hide it |

Ctrl+Space is only registered while a file dialog or the panel is active, so it keeps its usual meaning everywhere else. You can change it in Settings.

## How it works

Pluck listens for new windows with `SetWinEventHook`. Anything with the class `#32770` gets a closer look through UI Automation, and it counts as a file dialog if it has a file name box and an Open or Save button. Folder pickers are ignored.

To fill the dialog, Pluck writes the path through UI Automation and presses the default button. If that fails it types the path instead, and if typing fails too it copies the path to the clipboard and tells you.

The index is held in memory for fuzzy matching and saved in SQLite, with `FileSystemWatcher` keeping each folder current. Results are ranked by how recently you used them, then by your history in the app that opened the dialog, then by how well the name matches.

The panel is drawn with WebView2, which would otherwise talk to Microsoft in the background. Pluck turns those services off and blocks all name resolution for its browser processes.

## Where it stores things

Everything is in `%LOCALAPPDATA%\Pluck`:

- `settings.json` holds your indexed folders, hotkey, excluded apps and the start with Windows setting
- `index.db` holds the file index, pick history and pins
- `pluck.log` records detected dialogs and errors
- `WebView2\` is the browser profile used by the panel

Set the `PLUCK_DATA` environment variable to use a different folder, which is handy for testing.

## Limits

Pluck doesn't work with apps running as administrator or with custom file dialogs that aren't the standard Windows ones. It doesn't index network drives, cloud drives or a whole drive. The goal is under 50 ms per keystroke. Typical queries meet it, but some fuzzy queries over 200,000 entries take 75 to 100 ms.

Tested so far: Open and Save dialogs from PowerShell (current and old style) and the upload and save dialogs in Microsoft Edge, all at 125% display scaling. These still need checking:

- dialogs in Chrome, Office, Discord, Slack, Photoshop and Notepad
- the tray menu, global hotkey, Add folder picker, searching every drive, excluded apps, start with Windows, and the typing and clipboard fallbacks
- other display scales and multiple monitors

## Building from source

You'll need the .NET 10 SDK.

```powershell
dotnet build Pluck.slnx
```

```powershell
dotnet run --project src/Pluck
```

To make a copy you can keep outside the source folder:

```powershell
dotnet publish src/Pluck -c Release -r win-x64 --self-contained false -o publish
```

Unit tests:

```powershell
dotnet test tests/Pluck.Core.Tests
```

The dialog tests open real Windows file dialogs and fill them. Run them on an unlocked desktop and leave the keyboard and mouse alone until they finish.

```powershell
dotnet run --project tests/Pluck.DialogTests
```

## Project layout

- `src/Pluck.Core` has the index, folder watching, fuzzy search, ranking, history and settings, with no UI
- `src/Pluck` has the tray app, dialog detection and filling, and the WebView2 panel and settings windows in `wwwroot`
- `tests` has the unit tests and the dialog tests
- `site` is the landing page, plain HTML, CSS and JavaScript

The site is deployed by hand because the download zips aren't kept in git. Copy them into `site/downloads`, then run:

```powershell
vercel deploy --prod --cwd site
```

## Fonts

Gloock, Bricolage Grotesque, Familjen Grotesk and Spline Sans Mono are bundled under the SIL Open Font License. See [LICENSES.txt](src/Pluck/wwwroot/fonts/LICENSES.txt).
