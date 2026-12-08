using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using Pluck.Core.Dialogs;
using Pluck.Core.Search;
using Pluck.Dialogs;

// Opens real Open, Save and Select Folder dialogs in another process, then detects and fills them the way Pluck does.
if (args is ["--pick-folder", var initial])
{
    // Windows PowerShell only has the old tree style folder browser, so this program shows the modern one itself.
    string? chosen = null;
    var thread = new Thread(() =>
    {
        using var picker = new FolderBrowserDialog { InitialDirectory = initial };
        using var owner = new Form { TopMost = true };
        chosen = picker.ShowDialog(owner) == DialogResult.OK ? picker.SelectedPath : null;
    });
    thread.SetApartmentState(ApartmentState.STA);
    thread.Start();
    thread.Join();
    Console.OutputEncoding = Encoding.UTF8;
    Console.WriteLine(chosen is null ? "CANCEL" : "OK:" + chosen);
    return 0;
}

var work = Path.Combine(Path.GetTempPath(), "pluck-dialog-tests");
var elsewhere = Path.Combine(work, "elsewhere folder");
var start = Path.Combine(work, "start");
Directory.CreateDirectory(elsewhere);
Directory.CreateDirectory(start);
Environment.SetEnvironmentVariable("PLUCK_DATA", Path.Combine(work, "data"));

var picture = Path.Combine(elsewhere, "holiday photo ü.png");
File.WriteAllText(picture, "x");
var second = Path.Combine(elsewhere, "second.png");
File.WriteAllText(second, "x");
// No extension, like the name the dialog shows when Explorer hides extensions. The dialog adds it.
var saved = Path.Combine(elsewhere, "Report_final");

var cases = new[]
{
    new Case("Open", "OpenFileDialog", "$d.Filter = 'Image files (*.png;*.jpg)|*.png;*.jpg|All files (*.*)|*.*'",
        DialogMode.Open, "", FileFilter.Images, picture),
    new Case("Save", "SaveFileDialog", "$d.Filter = 'Text files (*.txt)|*.txt'; $d.FileName = 'Report_final.txt'",
        DialogMode.Save, "Report_final.txt", FileFilter.Documents, saved) { Added = ".txt" },
    new Case("Open, old style", "OpenFileDialog", "$d.AutoUpgradeEnabled = $false",
        DialogMode.Open, "", FileFilter.All, picture),
    new Case("Save, old style", "SaveFileDialog", "$d.AutoUpgradeEnabled = $false; $d.FileName = 'Report_final.txt'",
        DialogMode.Save, "Report_final.txt", FileFilter.All, saved),
    new Case("Open several", "OpenFileDialog", "$d.Multiselect = $true",
        DialogMode.Open, "", FileFilter.All, $"\"{picture}\" \"{second}\"") { Many = true, Expected = $"{picture}|{second}" },
    new Case("Select folder", "", "", DialogMode.Folder, "", FileFilter.All, elsewhere) { PicksFolder = true },
};

var failures = 0;
foreach (var test in cases)
{
    var problems = Run(test);
    Console.WriteLine($"{(problems.Count == 0 ? "PASS" : "FAIL")}  {test.Name}");
    foreach (var problem in problems) Console.WriteLine($"      {problem}");
    if (problems.Count > 0) failures++;
}
return failures;

List<string> Run(Case test)
{
    var script = $$"""
        [Console]::OutputEncoding = [Text.Encoding]::UTF8
        Add-Type -AssemblyName System.Windows.Forms
        $d = New-Object System.Windows.Forms.{{test.Type}}
        $d.InitialDirectory = '{{start}}'
        {{test.Setup}}
        $owner = New-Object System.Windows.Forms.Form -Property @{ TopMost = $true }
        if ($d.ShowDialog($owner) -eq 'OK') { 'OK:' + ($d.FileNames -join '|') } else { 'CANCEL' }
        """;
    var info = new ProcessStartInfo(test.PicksFolder ? Environment.ProcessPath! : "powershell.exe")
    {
        RedirectStandardOutput = true,
        StandardOutputEncoding = Encoding.UTF8,
        RedirectStandardError = true,
        CreateNoWindow = true,
    };
    var arguments = test.PicksFolder
        ? new[] { "--pick-folder", start }
        : ["-NoProfile", "-Sta", "-EncodedCommand", Convert.ToBase64String(Encoding.Unicode.GetBytes(script))];
    foreach (var argument in arguments) info.ArgumentList.Add(argument);

    using var process = Process.Start(info)!;
    // PowerShell writes progress noise there; drain it so it cannot fill up and stall the script.
    process.BeginErrorReadLine();
    var problems = new List<string>();
    try
    {
        DialogInfo? dialog = null;
        var clock = Stopwatch.StartNew();
        while (dialog is null && clock.Elapsed < TimeSpan.FromSeconds(20) && !process.HasExited)
        {
            Thread.Sleep(100);
            dialog = TopWindows.Of(process.Id).Select(DialogInspector.Inspect).FirstOrDefault(d => d is not null);
        }
        if (dialog is null)
        {
            problems.Add("The dialog was not detected.");
            return problems;
        }

        // Let the dialog finish setting itself up, as it would before a person could react.
        Thread.Sleep(500);
        dialog = DialogInspector.Inspect(dialog.Handle)!;
        Console.WriteLine($"      {dialog.ProcessName} {dialog.Mode} name=\"{dialog.FileName}\" type=\"{dialog.FileType}\"");

        if (dialog.Mode != test.Mode) problems.Add($"Mode was {dialog.Mode}.");
        if (dialog.Multiple != test.Many) problems.Add($"Multiple was {dialog.Multiple}.");
        // Explorer settings decide whether the extension is shown.
        if (dialog.FileName != test.FileName && dialog.FileName != Path.GetFileNameWithoutExtension(test.FileName))
            problems.Add($"File name was \"{dialog.FileName}\".");
        if (DialogRules.FilterFor(dialog.FileType) != test.Filter) problems.Add($"Filter came from \"{dialog.FileType}\".");

        var result = DialogFiller.Fill(dialog.Handle, test.Target);
        Console.WriteLine($"      fill: {result}");
        if (result != FillResult.Confirmed) problems.Add($"Fill result was {result}.");

        var output = process.StandardOutput.ReadToEndAsync();
        if (!output.Wait(TimeSpan.FromSeconds(10))) problems.Add("The dialog did not close.");
        else if (output.Result.Trim() != "OK:" + (test.Expected ?? test.Target + test.Added))
            problems.Add($"The app received \"{output.Result.Trim()}\".");
        return problems;
    }
    finally
    {
        if (!process.WaitForExit(1000)) process.Kill(entireProcessTree: true);
    }
}

internal sealed record Case(
    string Name, string Type, string Setup, DialogMode Mode, string FileName, FileFilter Filter, string Target)
{
    /// <summary>What the dialog is expected to append to the path it was given.</summary>
    public string Added { get; init; } = "";

    /// <summary>An Open dialog that takes several files.</summary>
    public bool Many { get; init; }

    /// <summary>What the app should receive, when it is not simply the target.</summary>
    public string? Expected { get; init; }

    /// <summary>Shows a modern Select Folder picker from this program instead of a PowerShell dialog.</summary>
    public bool PicksFolder { get; init; }
}

internal static class TopWindows
{
    private delegate bool Callback(nint hwnd, nint parameter);

    [DllImport("user32.dll")]
    private static extern bool EnumWindows(Callback callback, nint parameter);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(nint hwnd, out int process);

    public static List<nint> Of(int processId)
    {
        var found = new List<nint>();
        EnumWindows((hwnd, _) =>
        {
            GetWindowThreadProcessId(hwnd, out var owner);
            if (owner == processId) found.Add(hwnd);
            return true;
        }, 0);
        return found;
    }
}
