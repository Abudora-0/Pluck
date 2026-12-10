using System.Collections.Concurrent;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using Pluck.Core.Indexing;
using Pluck.Core.Search;

namespace Pluck.Shell;

/// <summary>
/// Small pictures for image results, from the same thumbnail cache File Explorer uses.
/// The shell's picture providers want a single threaded apartment, so one thread is kept for them.
/// </summary>
internal static class Thumbnails
{
    /// <summary>The panel page asks for pictures here. The window answers, nothing goes to a network.</summary>
    public const string Origin = "https://thumbs.pluck.example/";

    private const int Pixels = 96;
    private const int ThumbnailOnly = 0x8;
    private const int InCacheOnly = 0x10;
    // Online only files in OneDrive and the like: asking for their picture would download them.
    private const FileAttributes OnlineOnly =
        FileAttributes.Offline | (FileAttributes)0x00040000 | (FileAttributes)0x00400000;

    private static readonly BlockingCollection<(string Path, TaskCompletionSource<byte[]?> Done)> Queue = [];

    static Thumbnails()
    {
        var thread = new Thread(Serve) { IsBackground = true, Name = "Thumbnails" };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
    }

    /// <summary>The address of a result's picture, or nothing when it is not a kind Windows can draw.</summary>
    public static string Url(IndexEntry entry)
    {
        if (entry.IsDirectory || !Offers(entry.Extension)) return "";
        // The date is only there so a changed file is not shown with its old picture.
        return $"{Origin}?v={entry.ModifiedUtc.Ticks}&path={Uri.EscapeDataString(entry.Path)}";
    }

    public static string? PathFrom(string url)
    {
        var at = url.IndexOf("&path=", StringComparison.Ordinal);
        if (at < 0) return null;
        var path = Uri.UnescapeDataString(url[(at + "&path=".Length)..]);
        return Offers(Path.GetExtension(path).TrimStart('.')) ? path : null;
    }

    /// <summary>The picture as a PNG, or null when Windows has none to give.</summary>
    public static Task<byte[]?> Png(string path)
    {
        var done = new TaskCompletionSource<byte[]?>(TaskCreationOptions.RunContinuationsAsynchronously);
        Queue.Add((path, done));
        return done.Task;
    }

    // Windows draws no thumbnails for SVG, so those keep showing their size.
    private static bool Offers(string extension) =>
        FileCategory.IsImage(extension) && !extension.StartsWith("svg", StringComparison.OrdinalIgnoreCase);

    private static void Serve()
    {
        foreach (var (path, done) in Queue.GetConsumingEnumerable())
        {
            try
            {
                done.SetResult(Draw(path));
            }
            catch (Exception e) when (e is COMException or IOException or UnauthorizedAccessException or ArgumentException or ExternalException)
            {
                done.SetResult(null);
            }
        }
    }

    private static byte[] Draw(string path)
    {
        var flags = (File.GetAttributes(path) & OnlineOnly) != 0 ? ThumbnailOnly | InCacheOnly : ThumbnailOnly;
        SHCreateItemFromParsingName(path, 0, typeof(IShellItemImageFactory).GUID, out var item);
        try
        {
            Marshal.ThrowExceptionForHR(item.GetImage(new Size(Pixels, Pixels), flags, out var handle));
            try
            {
                return Encode(handle);
            }
            finally
            {
                DeleteObject(handle);
            }
        }
        finally
        {
            Marshal.ReleaseComObject(item);
        }
    }

    /// <summary>GDI+ reads the bitmap as opaque, so transparent pictures need their alpha channel read back.</summary>
    private static byte[] Encode(nint handle)
    {
        using var opaque = Image.FromHbitmap(handle);
        var data = opaque.LockBits(new Rectangle(Point.Empty, opaque.Size), ImageLockMode.ReadOnly, opaque.PixelFormat);
        var transparent = false;
        using var png = new MemoryStream();
        try
        {
            if (Image.GetPixelFormatSize(data.PixelFormat) == 32)
            {
                // Some providers leave the channel empty on pictures that are not transparent at all.
                for (var y = 0; y < data.Height && !transparent; y++)
                for (var x = 0; x < data.Width && !transparent; x++)
                    transparent = Marshal.ReadByte(data.Scan0, y * data.Stride + x * 4 + 3) != 0;
            }
            if (transparent)
            {
                using var alpha = new Bitmap(data.Width, data.Height, data.Stride, PixelFormat.Format32bppPArgb, data.Scan0);
                alpha.Save(png, ImageFormat.Png);
            }
        }
        finally
        {
            opaque.UnlockBits(data);
        }
        if (!transparent) opaque.Save(png, ImageFormat.Png);
        return png.ToArray();
    }

    [ComImport, Guid("bcc18b79-ba16-442f-80c4-8a59c30c463b"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellItemImageFactory
    {
        [PreserveSig] int GetImage(Size size, int flags, out nint bitmap);
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = false)]
    private static extern void SHCreateItemFromParsingName(
        string path, nint bindContext, [MarshalAs(UnmanagedType.LPStruct)] Guid riid, out IShellItemImageFactory item);

    [DllImport("gdi32.dll")]
    private static extern bool DeleteObject(nint handle);
}
