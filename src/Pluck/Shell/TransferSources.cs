using Pluck.Interop;
using Pluck.Panel;

namespace Pluck.Shell;

/// <summary>Finds the files the user means: what is selected in File Explorer, or what was cut or copied.</summary>
internal static class TransferSources
{
    public const string ExplorerClass = "CabinetWClass";

    private const string DropEffectFormat = "Preferred DropEffect";
    private const int DropEffectMove = 2;
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(3);

    /// <summary>Must run on the UI thread, which owns the clipboard.</summary>
    public static async Task<TransferSource?> Find(nint explorer)
    {
        var selected = explorer == 0 ? null : await Task.Run(() => ReadSelection(explorer));
        var clipboard = ReadClipboard();

        if (selected is { Items.Count: > 0 })
        {
            // Select, then Ctrl+C: the clipboard knows whether this was meant as a copy.
            var same = clipboard is not null && clipboard.Value.Items.Count == selected.Items.Count
                && !clipboard.Value.Items.Except(selected.Items, StringComparer.OrdinalIgnoreCase).Any();
            return new TransferSource(selected.Items, selected.Folder, same && clipboard!.Value.Copy);
        }
        return clipboard is { } held
            ? new TransferSource(held.Items, Path.GetDirectoryName(held.Items[0]) ?? "", held.Copy)
            : null;
    }

    private static (List<string> Items, bool Copy)? ReadClipboard()
    {
        try
        {
            if (!Clipboard.ContainsFileDropList()) return null;
            var items = Clipboard.GetFileDropList().Cast<string>().Where(Exists).ToList();
            if (items.Count == 0) return null;
            var effect = Clipboard.GetDataObject()?.GetData(DropEffectFormat) is MemoryStream stream && stream.Length >= 4
                ? BitConverter.ToInt32(stream.ToArray(), 0)
                : 0;
            return (items, effect != 0 && (effect & DropEffectMove) == 0);
        }
        catch (Exception e) when (e is System.Runtime.InteropServices.ExternalException or InvalidOperationException)
        {
            // Another program holds the clipboard.
            return null;
        }
    }

    private sealed record Selection(string Folder, List<string> Items);

    /// <summary>Asks File Explorer through its automation interface, on a thread of its own in case it is slow.</summary>
    private static Selection? ReadSelection(nint window)
    {
        Selection? found = null;
        var thread = new Thread(() =>
        {
            try
            {
                found = Query(window);
            }
            catch (Exception e) when (e is System.Runtime.InteropServices.COMException or InvalidCastException
                or Microsoft.CSharp.RuntimeBinder.RuntimeBinderException)
            {
                Log.Write($"Reading the Explorer selection failed: {e.Message}");
            }
        }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return thread.Join(Patience) ? found : null;
    }

    private static Selection? Query(nint window)
    {
        dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("Shell.Application")!)!;
        var title = Native.Title(window);
        Selection? best = null;
        foreach (dynamic view in shell.Windows())
        {
            if ((nint)(int)view.HWND != window) continue;
            var folder = (string)view.Document.Folder.Self.Path;
            var items = new List<string>();
            foreach (dynamic item in view.Document.SelectedItems())
            {
                // Virtual places such as This PC have no path on disk.
                var path = (string)item.Path;
                if (Exists(path)) items.Add(path);
            }
            // With tabs, every tab reports the one window. The active tab is the one the title names.
            var name = Path.GetFileName(folder.TrimEnd('\\'));
            var active = name.Length > 0 && title.StartsWith(name, StringComparison.OrdinalIgnoreCase);
            if (active) return new Selection(folder, items);
            if (items.Count > 0 && best is null) best = new Selection(folder, items);
        }
        return best;
    }

    private static bool Exists(string path) => File.Exists(path) || Directory.Exists(path);
}
