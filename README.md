<p align="center">
  <img src="assets/banner.png" alt="Pluck: fast file search beside every Windows Open and Save dialog" width="720">
</p>

<p align="center">
  <a href="https://pluck-ochre.vercel.app"><img src="https://img.shields.io/badge/website-pluck--ochre.vercel.app-ffd84a?style=flat-square&labelColor=12144b" alt="Website"></a>
  <img src="https://img.shields.io/badge/version-0.3.1-3a2bd6?style=flat-square&labelColor=12144b" alt="Version 0.3.1">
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
| [Installer](https://pluck-ochre.vercel.app/downloads/Pluck-Setup-0.3.1-win-x64.exe) | 68 MB | Nothing extra. Start here. |
| [Standalone zip](https://pluck-ochre.vercel.app/downloads/Pluck-0.3.1-win-x64-standalone.zip) | 63 MB | Nothing extra. Portable. |
| [Small zip](https://pluck-ochre.vercel.app/downloads/Pluck-0.3.1-win-x64.zip) | 2 MB | [.NET 10 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/10.0). Portable. |

The installer puts Pluck in `%LOCALAPPDATA%\Programs\Pluck` for you only, so Windows does not ask for administrator rights. It adds a Start menu shortcut and an entry in Installed apps, and running it again updates Pluck and keeps your settings. To remove Pluck, use Installed apps, or run `Pluck.exe --uninstall` from the install folder. For a zip, unzip it anywhere and run `Pluck.exe`. You need Windows 10 or 11 (64-bit) and the Microsoft Edge WebView2 Runtime, which current Windows already has. The builds aren't code signed, so SmartScreen may stop you the first time. Choose More info, then Run anyway.

The same files are attached to each [GitHub release](https://github.com/Abudora-0/Pluck/releases), with SHA-256 checksums on the website and in the release notes.

## Using it

Pluck lives in the tray. On first launch it indexes Desktop, Documents and Downloads. Right click the tray icon for Settings, Rescan folders, Open log and Quit. Starting Pluck a second time opens Settings.

| Key | What it does |
| --- | --- |
| Up, Down, Page Up, Page Down | Move through results |
| Enter | Open mode: pick the file. Save mode: save into the folder. If the dialog has no file name yet, it only moves the dialog to the folder and leaves the cursor in the name box |
| Ctrl+Enter | Open mode: move the dialog to the folder of the selected file without picking it |
| Tab | Open mode: switch between files and folders. In Save and Move or copy, or with no results: search every local drive |
| Ctrl+E | Search every local drive, even when the index has some results |
| Right arrow | Open the selected folder (Save mode and the folders view in Open mode) |
| Shift+Enter | Look inside the selected folder, even from the middle of a typed name. On a file, show the files beside it. Ctrl+Shift+Enter does the same |
| Left arrow or Backspace on an empty search | Leave the folder |
| Ctrl+N | Add a folder to the index |
| Ctrl+P | Save mode: pin or unpin the selected folder |
| Esc | Dismiss and return to the dialog |
| Ctrl+Alt+M | In File Explorer: move the selected files to a folder you search for (see below) |
| Ctrl+Space | On a dialog: bring the panel back or focus it. In the panel: hide it |

Ctrl+Space is only registered while a file dialog or the panel is active, so it keeps its usual meaning everywhere else. You can change it in Settings.

Settings also has a Theme choice, Black and white (the default) or Indigo, and it applies at once.

## Moving and copying files

Pluck can also be the destination picker for File Explorer. Select files in an Explorer window and press Ctrl+Alt+M. The same panel opens beside the window, you search for a folder the way you do in Save mode, and Enter moves the files there. Ctrl+Enter copies them instead.

- If you cut or copied files with Ctrl+X or Ctrl+C, Pluck uses those, and a copied selection defaults to Copy.
- Windows does the work, so you get its progress window, its name conflict prompts and the Recycle Bin. Ctrl+Z in Explorer undoes a move.
- Pluck refuses a folder that is already there and a folder that would go inside itself.
- Settings can change the shortcut and add a "Move or copy with Pluck" entry to the right-click menu. On Windows 11 it sits under Show more options.

It reads the selection from the front Explorer window. With several tabs open it uses the one showing, and virtual places such as This PC have no files to move.

## How it works

Pluck listens for new windows with `SetWinEventHook`. Anything with the class `#32770` gets a closer look through UI Automation, and it counts as a file dialog if it has a file name box and an Open or Save button. Folder pickers are ignored.

To fill the dialog, Pluck writes the path through UI Automation and presses the default button. If that fails it types the path instead, and if typing fails too it copies the path to the clipboard and tells you.

The index is held in memory for fuzzy matching and saved in SQLite, with `FileSystemWatcher` keeping each folder current. Results are ranked by how recently you used them, then by your history in the app that opened the dialog, then by how well the name matches.

The panel is drawn with WebView2, which would otherwise talk to Microsoft in the background. Pluck turns those services off and blocks all name resolution for its browser processes.

## Where it stores things

Everything is in `%LOCALAPPDATA%\Pluck`:

- `settings.json` holds your indexed folders, hotkeys, excluded apps, theme, the right-click entry and the start with Windows setting
- `index.db` holds the file index, pick history and pins
- `pluck.log` records detected dialogs and errors
- `WebView2\` is the browser profile used by the panel

Set the `PLUCK_DATA` environment variable to use a different folder, which is handy for testing.

## Limits

Pluck doesn't work with apps running as administrator or with custom file dialogs that aren't the standard Windows ones. It doesn't index network drives, cloud drives or a whole drive. Folder pickers (Select Folder) are left alone.

## Performance

Measured on an 8 core PC at 125% display scaling, with the panel running as in normal use:

- A keystroke in the panel to painted results takes about 30 ms in a 55,000 entry index, and no more than about 95 ms for the slowest query tried
- Searching the in-memory index alone takes 5 to 25 ms for most queries in a synthetic 200,000 entry index, and up to about 55 ms for the hardest fuzzy ones
- The panel is on screen roughly 0.1 to 0.5 s after a dialog opens
- Starting up takes about 4 s including WebView2, and indexing 55,000 files takes about 6 s
- Idle CPU is effectively zero. Memory is about 130 MB for Pluck plus 100 to 300 MB of WebView2 processes

Searching every local drive finds files within about half a second and finishes the whole walk in about 5 to 8 s.

## Tested

Open and Save dialogs from PowerShell (current and old style), Microsoft Edge, Notepad, Paint and Word (Open and Save), all at 125% display scaling on Windows 11. Moving and copying from File Explorer (move, copy, cut, undo, right-click launch). Also the tray menu, the global hotkey, Add folder, searching every drive, excluded apps, start with Windows, rename and pin, live index updates and the typing fallback. Still unchecked:

- Chrome, Discord, Slack and Photoshop
- the clipboard fallback, used when typing fails too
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

The installer is the standalone build with the app's pages packed inside it. Publish it, then rename `Pluck.exe` to `Pluck-Setup-<version>-win-x64.exe`. The name is what makes it run as Setup, and it installs per user with no administrator rights. The installed copy removes itself with `Pluck.exe --uninstall`.

```powershell
dotnet publish src/Pluck -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -p:Installer=true -o dist/setup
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
- `src/Pluck` has the tray app, dialog detection and filling, the installer in `Setup`, and the WebView2 panel, settings and setup windows in `wwwroot`
- `tests` has the unit tests and the dialog tests
- `site` is the landing page, plain HTML, CSS and JavaScript

The site is deployed by hand because the download zips aren't kept in git. Copy them into `site/downloads`, then run:

```powershell
vercel deploy --prod --cwd site
```

## Fonts

Gloock, Bricolage Grotesque, Familjen Grotesk and Spline Sans Mono are bundled under the SIL Open Font License. See [LICENSES.txt](src/Pluck/wwwroot/fonts/LICENSES.txt).
