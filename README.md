<p align="center">
  <img src="assets/banner.png" alt="Pluck: fast file search beside every Windows Open and Save dialog" width="720">
</p>

<p align="center">
  <a href="https://pluck-ochre.vercel.app"><img src="https://img.shields.io/badge/website-pluck--ochre.vercel.app-ffffff?style=flat-square&labelColor=000000" alt="Website"></a>
  <img src="https://img.shields.io/badge/version-0.6.1-333333?style=flat-square&labelColor=000000" alt="Version 0.6.1">
  <img src="https://img.shields.io/badge/Windows-10%20%7C%2011-333333?style=flat-square&labelColor=000000" alt="Windows 10 and 11">
  <img src="https://img.shields.io/badge/.NET-10-333333?style=flat-square&labelColor=000000" alt=".NET 10">
  <img src="https://img.shields.io/badge/telemetry-none-333333?style=flat-square&labelColor=000000" alt="No telemetry">
  <img src="https://img.shields.io/badge/license-PolyForm%20Noncommercial-333333?style=flat-square&labelColor=000000" alt="PolyForm Noncommercial license">
</p>

<p align="center">
  <a href="https://pluck-ochre.vercel.app">Website and live demo</a> ·
  <a href="https://pluck-ochre.vercel.app/download">Download</a> ·
  <a href="https://pluck-ochre.vercel.app/docs">Docs</a> ·
  <a href="https://github.com/Abudora-0/Pluck/releases">Releases</a>
</p>

<p align="center">
  <b>English</b> |
  <a href="docs/i18n/README.ur.md">اردو</a> |
  <a href="docs/i18n/README.hi.md">हिन्दी</a> |
  <a href="docs/i18n/README.es.md">Español</a> |
  <a href="docs/i18n/README.zh-CN.md">简体中文</a> |
  <a href="docs/i18n/README.ar.md">العربية</a> |
  <a href="docs/i18n/README.fr.md">Français</a> |
  <a href="docs/i18n/README.pt-BR.md">Português</a>
</p>

Pluck is a small Windows tray app that saves you the folder hunt when another app asks for a file. It puts a search panel next to any Open, Save or Select Folder dialog. Type part of a name, press Enter, and Pluck writes the path into the dialog's file name box and confirms it.

Your files stay on your PC and there is no telemetry. The one thing Pluck does online is ask GitHub for a new version, which you can [turn off](#updates).

![The Pluck panel beside an Open dialog, from the demo on the website](assets/demo.png)

## Download

| Build | Size | Needs |
| --- | --- | --- |
| [Installer](https://github.com/Abudora-0/Pluck/releases/download/v0.6.1/Pluck-Setup-0.6.1-win-x64.exe) | 68 MB | Nothing extra. Start here. |
| [Standalone zip](https://github.com/Abudora-0/Pluck/releases/download/v0.6.1/Pluck-0.6.1-win-x64-standalone.zip) | 63 MB | Nothing extra. Portable. |
| [Small zip](https://github.com/Abudora-0/Pluck/releases/download/v0.6.1/Pluck-0.6.1-win-x64.zip) | 2 MB | [.NET 10 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/10.0). Portable. |

The installer puts Pluck in `%LOCALAPPDATA%\Programs\Pluck` for you only, so Windows does not ask for administrator rights. It adds a Start menu shortcut and an entry in Installed apps, and running it again updates Pluck and keeps your settings. To remove Pluck, use Installed apps, or run `Pluck.exe --uninstall` from the install folder. For a zip, unzip it anywhere and run `Pluck.exe`. You need Windows 10 or 11 (64-bit) and the Microsoft Edge WebView2 Runtime, which current Windows already has. The builds aren't code signed yet, so SmartScreen may stop you the first time. Choose More info, then Run anyway.

For scripts and package managers, `Pluck-Setup-<version>-win-x64.exe --silent` installs with the default options and no window, and `--dir <folder>` picks the folder. A renamed copy needs `--install` as well. `Pluck.exe --uninstall --silent` removes it quietly and keeps your settings.

These come straight from the [GitHub releases](https://github.com/Abudora-0/Pluck/releases), with SHA-256 checksums on the website and in the release notes.

## Updates

An installed Pluck keeps itself up to date. A minute after it starts, and once a day after that, it asks GitHub for the latest release. When there is a newer one it downloads the installer, waits until no file dialog or Pluck window is open, installs it and starts again. Your settings and history stay.

Pluck only installs a file signed with its author's update key, so a download that was swapped or damaged is thrown away. Turn automatic updates off in Settings and Pluck stays offline until you choose Check for updates in the tray menu. A copy run from a zip never replaces itself; it tells you when a new version is out.

## Using it

Pluck lives in the tray. On first launch it indexes Desktop, Documents and Downloads. Right click the tray icon for Settings, Rescan folders, Open log, Check for updates and Quit. Check for updates looks for a new version straight away. Starting Pluck a second time opens Settings.

| Key | What it does |
| --- | --- |
| Up, Down, Page Up, Page Down | Move through results |
| Enter | Open mode: pick the file. Save mode: save into the folder. If the dialog has no file name yet, it only moves the dialog to the folder and leaves the cursor in the name box |
| Ctrl+Enter | Open mode: move the dialog to the folder of the selected file without picking it |
| Ctrl+M or Ctrl+click | When the dialog takes several files: mark or unmark a file. Enter then picks every marked file. Marked files have to be in one folder |
| Tab | Open mode: switch between files and folders. In Save and Move or copy, or with no results: search every local drive |
| Ctrl+E | Search every local drive, even when the index has some results |
| Ctrl+T | Show only files from today, then from this week, then everything again |
| Ctrl+Shift+C | Copy the path of the selected file, or of every marked file |
| Right arrow | Open the selected folder (Save mode and the folders view in Open mode) |
| Shift+Enter | Look inside the selected folder, even from the middle of a typed name. On a file, show the files beside it. Ctrl+Shift+Enter does the same |
| Left arrow or Backspace on an empty search | Leave the folder |
| Ctrl+N | Add a folder to the index |
| Ctrl+P | Save mode: pin or unpin the selected folder |
| Esc | Dismiss and return to the dialog |
| Ctrl+Alt+O | Anywhere: open any file or folder you search for (see below) |
| Ctrl+Alt+M | In File Explorer: move the selected files to a folder you search for (see below) |
| Ctrl+Space | On a dialog: bring the panel back or focus it. In the panel: hide it |

Ctrl+Space is only registered while a file dialog or the panel is active, so it keeps its usual meaning everywhere else. You can change it in Settings.

Select Folder pickers get the folders view, and Enter hands the folder to the app.

Pictures show a small thumbnail, drawn by Windows the same way File Explorer draws them. A file that is only in the cloud gets one only if Windows already has it, so Pluck never makes anything download.

The Today and This week buttons keep only files that changed or arrived in that time, so something you just downloaded or unzipped is one click away. With nothing typed they list the newest first.

You can also drag a result out of the panel and drop it into a chat, an upload box or anywhere else that takes files. It is copied, never moved.

Settings also has a Theme choice, Black and white (the default), Indigo or Light, and it applies at once.

## Opening anything

Press Ctrl+Alt+O anywhere and the panel opens on its own, in the middle of the screen. Search the way you do beside a dialog, and Enter opens the file or folder with its usual app. Ctrl+Enter shows it in File Explorer instead, Tab switches to folders and Esc closes the panel. You can change the shortcut in Settings.

## Moving and copying files

Pluck can also be the destination picker for File Explorer. Select files in an Explorer window and press Ctrl+Alt+M. The same panel opens beside the window, you search for a folder the way you do in Save mode, and Enter moves the files there. Ctrl+Enter copies them instead.

- If you cut or copied files with Ctrl+X or Ctrl+C, Pluck uses those, and a copied selection defaults to Copy.
- Windows does the work, so you get its progress window, its name conflict prompts and the Recycle Bin. Ctrl+Z in Explorer undoes a move.
- Pluck refuses a folder that is already there and a folder that would go inside itself.
- Settings can change the shortcut and add a "Move or copy with Pluck" entry to the right-click menu. On Windows 11 it sits under Show more options.

It reads the selection from the front Explorer window. With several tabs open it uses the one showing, and virtual places such as This PC have no files to move.

## How it works

<p align="center">
  <img src="assets/how-it-works.svg" alt="Pluck sees a file dialog open, docks a search panel beside it, finds the file from its index, and fills in the dialog.">
</p>

Pluck listens for new windows with `SetWinEventHook`. Anything with the class `#32770` gets a closer look through UI Automation, and it counts as a file dialog if it has a file name box and an Open, Save or Select Folder button.

To fill the dialog, Pluck writes the path through UI Automation and presses the default button. If that fails it types the path instead, and if typing fails too it copies the path to the clipboard and tells you.

The index is held in memory for fuzzy matching and saved in SQLite, with `FileSystemWatcher` keeping each folder current. Results are ranked by how recently you used them, then by your history in the app that opened the dialog, then by how well the name matches.

The panel is drawn with WebView2, which would otherwise talk to Microsoft in the background. Pluck turns those services off and blocks all name resolution for its browser processes. After two minutes without a dialog it closes the browser processes to give their memory back, and loads them again on the next dialog.

## Where it stores things

Everything is in `%LOCALAPPDATA%\Pluck`:

- `settings.json` holds your indexed folders, hotkeys, excluded apps, theme, the right-click entry and the start with Windows setting
- `index.db` holds the file index, pick history and pins
- `pluck.log` records detected dialogs and errors
- `WebView2\` is the browser profile used by the panel

Set the `PLUCK_DATA` environment variable to use a different folder, which is handy for testing.

## Limits

Windows keeps Pluck out of apps running as administrator. Pluck tells you once per app when that happens, and starting Pluck as administrator works around it. Custom file dialogs that aren't the standard Windows ones are not supported. It doesn't index network drives, cloud drives or a whole drive.

## Performance

Measured on an 8 core PC at 125% display scaling, with the panel running as in normal use:

- A keystroke in the panel to painted results takes about 30 ms in a 55,000 entry index, and no more than about 95 ms for the slowest query tried
- Searching the in-memory index alone takes 5 to 25 ms for most queries in a synthetic 200,000 entry index, and up to about 55 ms for the hardest fuzzy ones
- The panel is on screen roughly 0.1 to 0.5 s after a dialog opens
- Starting up takes about 4 s including WebView2, and indexing 55,000 files takes about 6 s
- Idle CPU is effectively zero. Memory is about 130 MB for Pluck plus 100 to 300 MB of WebView2 processes, and the WebView2 part is released after two minutes idle. The first dialog after that shows the panel at once and its results about 3 to 5 s later

Searching every local drive finds files within about half a second and finishes the whole walk in about 5 to 8 s.

## Tested

Open and Save dialogs from PowerShell (current and old style), Microsoft Edge, Notepad, Paint and Word (Open and Save), all at 125% display scaling on Windows 11. Moving and copying from File Explorer (move, copy, cut, undo, right-click launch). Also the tray menu, the global hotkey, Add folder, searching every drive, excluded apps, start with Windows, rename and pin, live index updates and the typing fallback. In 0.4.0: VLC (Open with several files, and its Select Folder picker), LocalSend (a Flutter app), Brave's Save dialog, the Ctrl+Alt+O launcher and the panel reloading after it was unloaded for being idle. In 0.5.0: image thumbnails, the Today and This week filters, copying a path and dragging a picture from the panel into VLC. In 0.6.0: an installed copy updating itself from a test feed, waiting while a dialog was open, and refusing a swapped download. Still unchecked:

- Chrome, Discord, Slack and Photoshop
- the notice for apps that run as administrator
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

The release script builds all three downloads for the version in `Directory.Build.props` into `dist`, prints their sizes and SHA-256, and writes the winget manifest to `packaging/winget`.

```powershell
.\scripts
elease.ps1
```

The script also signs the installer with the update key, and the `.sig` file it writes has to be attached to the GitHub release next to the installer, or installed copies will not take the release. The key lives in `%USERPROFILE%\.pluck\update-key.pem`, outside the repository. Back it up: without it, no new release can reach the copies already installed. A fork makes its own with `dotnet run scripts/sign-update.cs -- --new-key` and puts the public half in `src/Pluck/Updates/Updater.cs`.

The installer is the standalone build with the app's pages packed inside it. Its name, `Pluck-Setup-<version>-win-x64.exe`, or the `--install` switch is what makes it run as Setup, and it installs per user with no administrator rights.

### Code signing

The script signs every exe once a code signing certificate is in your certificate store. Set its thumbprint before running it:

```powershell
$env:PLUCK_SIGN_THUMBPRINT = '<certificate thumbprint>'
```

It needs `signtool.exe` from the Windows SDK and timestamps with DigiCert unless `PLUCK_SIGN_TIMESTAMP` names another server. A certificate on a hardware token or in a cloud HSM works the same way, as long as Windows lists it under your personal certificates. Without a thumbprint the files are left unsigned and the script says so.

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

Vercel deploys `site` on every push to `main`. The page links straight to the files on the GitHub release, so after publishing one, update the version, sizes, SHA-256 and links in `site/index.html` and in this file, then push.

## Privacy

Pluck sends no telemetry and has no accounts. It goes online only to look for updates: it asks GitHub for the latest release and downloads it from there. As with any web request, GitHub sees your IP address, and the request says which Pluck version is asking. Nothing about your files is sent, and turning automatic updates off stops the daily check. Your index, history and settings stay in `%LOCALAPPDATA%\Pluck` and leave your PC only if you copy them yourself. The website has no analytics or cookies.

## Contributing

Bug reports, ideas and pull requests are welcome. [CONTRIBUTING.md](CONTRIBUTING.md) explains how to send one, and the [code of conduct](CODE_OF_CONDUCT.md) applies to everyone taking part. Please report security problems the way [SECURITY.md](SECURITY.md) describes.

## License

Pluck is released under the [PolyForm Noncommercial License 1.0.0](LICENSE). You can use, change and share it for free for noncommercial purposes. Selling it or using it commercially is not allowed.

## Fonts

Gloock, Bricolage Grotesque, Familjen Grotesk and Spline Sans Mono are bundled under the SIL Open Font License. See [LICENSES.txt](src/Pluck/wwwroot/fonts/LICENSES.txt).
