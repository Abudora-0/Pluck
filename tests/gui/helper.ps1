# A long running helper for the feature tests: one command per input line, one JSON answer per command.
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes, System.Windows.Forms
Add-Type -TypeDefinition @'
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
public static class W {
  public delegate bool Callback(IntPtr hwnd, IntPtr p);
  [StructLayout(LayoutKind.Sequential)] public struct Rect { public int L, T, R, B; }
  [DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
  [DllImport("user32.dll")] public static extern bool EnumWindows(Callback c, IntPtr p);
  [DllImport("user32.dll")] public static extern bool EnumChildWindows(IntPtr h, Callback c, IntPtr p);
  [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr h);
  [DllImport("user32.dll")] public static extern bool IsWindow(IntPtr h);
  [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
  [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
  [DllImport("user32.dll")] public static extern bool BringWindowToTop(IntPtr h);
  [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr h, out int pid);
  [DllImport("kernel32.dll")] public static extern uint GetCurrentThreadId();
  [DllImport("user32.dll")] public static extern bool AttachThreadInput(uint a, uint b, bool attach);
  [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int GetClassName(IntPtr h, StringBuilder s, int n);
  [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int GetWindowText(IntPtr h, StringBuilder s, int n);
  [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out Rect r);
  [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);
  [DllImport("user32.dll")] public static extern bool PostMessage(IntPtr h, uint m, IntPtr w, IntPtr l);
  [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern IntPtr SendMessage(IntPtr h, uint m, IntPtr w, string l);
  [DllImport("user32.dll")] public static extern void keybd_event(byte vk, byte scan, uint flags, IntPtr extra);
  [DllImport("user32.dll")] public static extern int GetDlgCtrlID(IntPtr h);
  public static List<IntPtr> All() { var l = new List<IntPtr>(); EnumWindows((h, p) => { l.Add(h); return true; }, IntPtr.Zero); return l; }
  public static List<IntPtr> Children(IntPtr parent) { var l = new List<IntPtr>(); EnumChildWindows(parent, (h, p) => { l.Add(h); return true; }, IntPtr.Zero); return l; }
  public static bool Focus(IntPtr h) {
    int pid; var other = GetWindowThreadProcessId(GetForegroundWindow(), out pid); var mine = GetCurrentThreadId();
    AttachThreadInput(mine, other, true);
    keybd_event(0x12, 0, 0, IntPtr.Zero); keybd_event(0x12, 0, 2, IntPtr.Zero);
    BringWindowToTop(h); var ok = SetForegroundWindow(h);
    AttachThreadInput(mine, other, false);
    return ok;
  }
}
'@
[W]::SetProcessDPIAware() | Out-Null
[Console]::OutputEncoding = [Text.Encoding]::UTF8

function Get-Info([IntPtr]$h) {
  $owner = 0
  [W]::GetWindowThreadProcessId($h, [ref]$owner) | Out-Null
  $c = New-Object System.Text.StringBuilder 256; [W]::GetClassName($h, $c, 256) | Out-Null
  $t = New-Object System.Text.StringBuilder 256; [W]::GetWindowText($h, $t, 256) | Out-Null
  $r = New-Object W+Rect; [W]::GetWindowRect($h, [ref]$r) | Out-Null
  [ordered]@{ hwnd = [int64]$h; pid = $owner; class = $c.ToString(); title = $t.ToString()
    visible = [W]::IsWindowVisible($h); left = $r.L; top = $r.T; right = $r.R; bottom = $r.B }
}

function Get-Windows([int]$process) {
  @([W]::All() | Where-Object { [W]::IsWindowVisible($_) } | ForEach-Object { Get-Info $_ } | Where-Object { $_.pid -eq $process })
}

while ($null -ne ($line = [Console]::In.ReadLine())) {
  $q = $line | ConvertFrom-Json
  $answer = $null
  try {
    switch ($q.cmd) {
      'front' { $answer = Get-Info ([W]::GetForegroundWindow()) }
      'windows' { $answer = @(Get-Windows $q.pid) }
      'info' { $answer = Get-Info ([IntPtr]$q.hwnd) }
      'focus' { [W]::Focus([IntPtr]$q.hwnd) | Out-Null; Start-Sleep -Milliseconds 200; $answer = Get-Info ([W]::GetForegroundWindow()) }
      'move' { $answer = [W]::SetWindowPos([IntPtr]$q.hwnd, [IntPtr]::Zero, $q.x, $q.y, 0, 0, 0x0015) }
      'close' { $answer = [W]::PostMessage([IntPtr]$q.hwnd, 0x0010, [IntPtr]::Zero, [IntPtr]::Zero) }
      'chord' {
        # Keys are only ever sent while one of the test's own processes is in front.
        $front = Get-Info ([W]::GetForegroundWindow())
        if ($q.allowed -notcontains $front.pid) { $answer = @{ sent = $false; front = $front } }
        else {
          foreach ($k in $q.keys) { [W]::keybd_event($k, 0, 0, [IntPtr]::Zero) }
          $back = @($q.keys); [array]::Reverse($back)
          foreach ($k in $back) { [W]::keybd_event($k, 0, 2, [IntPtr]::Zero) }
          $answer = @{ sent = $true }
        }
      }
      'select' {
        # Sets an Explorer window's selection through its own automation object, as keys may not reach the file list.
        $view = @((New-Object -ComObject Shell.Application).Windows()) | Where-Object { $_.HWND -eq $q.hwnd } | Select-Object -First 1
        # A window still loading picks its own first item, so this repeats until the selection holds.
        for ($try = 0; $try -lt 8; $try++) {
          $items = @($view.Document.Folder.Items())
          $want = if ($q.all) { $items.Count } else { 0 }
          $view.Document.SelectItem($items[0], 4) | Out-Null
          $view.Document.SelectItem($items[0], 0) | Out-Null
          if ($q.all) { foreach ($item in $items) { $view.Document.SelectItem($item, 1) | Out-Null } }
          Start-Sleep -Milliseconds 500
          if ($items.Count -gt 0 -and $view.Document.SelectedItems().Count -eq $want) { break }
        }
        $answer = @{ selected = $view.Document.SelectedItems().Count; items = $items.Count }
      }
      'clip' {
        # Puts a window's selection on the clipboard the way Explorer's Copy or Cut does.
        $view = @((New-Object -ComObject Shell.Application).Windows()) | Where-Object { $_.HWND -eq $q.hwnd } | Select-Object -First 1
        $files = New-Object System.Collections.Specialized.StringCollection
        foreach ($item in @($view.Document.SelectedItems())) { [void]$files.Add($item.Path) }
        $data = New-Object System.Windows.Forms.DataObject
        $data.SetFileDropList($files)
        $effect = if ($q.cut) { 2 } else { 5 }
        $data.SetData('Preferred DropEffect', (New-Object IO.MemoryStream (, [BitConverter]::GetBytes([int]$effect))))
        [System.Windows.Forms.Clipboard]::SetDataObject($data, $true)
        $answer = @{ files = $files.Count }
      }
      'pickFolder' {
        # Fills the modern folder picker: its "Folder:" edit is control 1152, its confirm button is 1.
        $dialog = [IntPtr]$q.hwnd
        $kids = [W]::Children($dialog)
        $edit = $kids | Where-Object { [W]::GetDlgCtrlID($_) -eq 1152 -and (Get-Info $_).class -eq 'Edit' } | Select-Object -First 1
        $button = $kids | Where-Object { [W]::GetDlgCtrlID($_) -eq 1 -and (Get-Info $_).class -eq 'Button' } | Select-Object -First 1
        if (-not $edit -or -not $button) { $answer = @{ ok = $false; classes = @($kids | ForEach-Object { "$((Get-Info $_).class):$([W]::GetDlgCtrlID($_))" }) } }
        else {
          [W]::SendMessage($edit, 0x000C, [IntPtr]::Zero, [string]$q.path) | Out-Null
          $label = (Get-Info $button).title
          # BM_CLICK, because this button offers no automation pattern.
          [W]::PostMessage($button, 0x00F5, [IntPtr]::Zero, [IntPtr]::Zero) | Out-Null
          $answer = @{ ok = $true; button = $label }
        }
      }
    }
  } catch { $answer = @{ error = "$_" } }
  [Console]::Out.WriteLine((ConvertTo-Json -InputObject $answer -Compress -Depth 5))
}
