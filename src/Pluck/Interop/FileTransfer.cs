using System.Runtime.InteropServices;

namespace Pluck.Interop;

internal enum TransferOutcome
{
    Done,
    Cancelled,
    Failed,
}

/// <summary>
/// Moves or copies with the shell's own file operation, so Windows shows its usual progress and
/// replace or skip prompts, and Undo in File Explorer can take a move back.
/// </summary>
internal static class FileTransfer
{
    private const uint Move = 0x1;
    private const uint Copy = 0x2;
    private const ushort AllowUndo = 0x40;
    private const int Cancelled = 0x75;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct Operation
    {
        public nint Window;
        public uint Function;
        public string From;
        public string To;
        public ushort Flags;
        [MarshalAs(UnmanagedType.Bool)] public bool AnyAborted;
        public nint NameMappings;
        public string? Title;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHFileOperationW(ref Operation operation);

    /// <summary>Runs on its own thread, because the shell shows prompts and a progress window while it works.</summary>
    public static Task<TransferOutcome> Run(IReadOnlyList<string> items, string destination, bool copy)
    {
        var done = new TaskCompletionSource<TransferOutcome>();
        var thread = new Thread(() =>
        {
            try
            {
                done.SetResult(Perform(items, destination, copy));
            }
            catch (Exception e)
            {
                done.SetException(e);
            }
        }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return done.Task;
    }

    private static TransferOutcome Perform(IReadOnlyList<string> items, string destination, bool copy)
    {
        // The shell wants each list as paths separated by nulls, ending with two.
        var operation = new Operation
        {
            Function = copy ? Copy : Move,
            From = string.Join('\0', items) + "\0\0",
            To = destination + "\0\0",
            Flags = AllowUndo,
        };
        var result = SHFileOperationW(ref operation);
        if (result == Cancelled || (result == 0 && operation.AnyAborted)) return TransferOutcome.Cancelled;
        return result == 0 ? TransferOutcome.Done : TransferOutcome.Failed;
    }
}
