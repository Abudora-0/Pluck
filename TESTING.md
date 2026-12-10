# Manual checks

Things the automated tests can't cover. Install the latest release first, and check the log (tray menu, Open log) if something fails.

## Apps

In each app, open the file dialog and save dialog. The panel should appear beside it, and Enter should fill the dialog.

- [ ] Chrome: attach a file on any upload page (Ctrl+O also opens a dialog), then Ctrl+S on a page
- [ ] Discord: the + button in a chat, then Upload a File
- [ ] Slack: the + button, then upload from your computer
- [ ] Photoshop: Ctrl+O, then Ctrl+Shift+S
- [ ] In Chrome, Discord or Slack, drag a picture from the panel into the chat or upload box (open the panel with Ctrl+Alt+O)

## Screens

- [ ] Windows Settings, System, Display, Scale: try 100% and 150%. The panel should keep the same proportions and nothing should be cut off.
- [ ] With a second monitor: move a dialog to it. The panel should follow and sit beside it.
- [ ] With two monitors at different scales, move the dialog between them.

## Windows

- [ ] Right-click the tray icon: Settings, Rescan folders, Open log, Check for updates and Quit Pluck should be listed in the app's colours. Check for updates should say you have the newest Pluck.
- [ ] Apps running as administrator: run this in PowerShell and approve the prompt. Pluck should say it can't help in that app.

  ```powershell
  Start-Process powershell -Verb RunAs -ArgumentList '-NoProfile -Command "Add-Type -AssemblyName System.Windows.Forms; (New-Object System.Windows.Forms.OpenFileDialog).ShowDialog()"'
  ```

- [ ] In File Explorer, select a test file, press Ctrl+Alt+M, pick a folder and press Enter (move), or Ctrl+Enter (copy). Ctrl+Z in Explorer should undo it.

## Rarely reached

- [ ] After a couple of minutes idle, press Ctrl+Alt+O and type at once. The letters should reach the search box.
- [ ] If a dialog ever can't be filled, Pluck should say so and put the path on the clipboard.
