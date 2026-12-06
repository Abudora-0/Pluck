namespace Pluck.Panel;

/// <summary>Files waiting for a destination, and what Enter should do with them.</summary>
internal sealed record TransferSource(IReadOnlyList<string> Items, string Folder, bool CopyByDefault);
