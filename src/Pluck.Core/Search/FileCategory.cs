namespace Pluck.Core.Search;

public enum FileFilter
{
    All,
    Documents,
    Images,
}

public static class FileCategory
{
    private static readonly HashSet<string> Documents = new(StringComparer.OrdinalIgnoreCase)
    {
        "pdf", "doc", "docx", "docm", "dot", "dotx", "odt", "rtf", "txt", "md", "tex", "pages",
        "xls", "xlsx", "xlsm", "csv", "tsv", "ods", "ppt", "pptx", "odp", "epub",
    };

    private static readonly HashSet<string> Images = new(StringComparer.OrdinalIgnoreCase)
    {
        "png", "jpg", "jpeg", "jfif", "pjpeg", "pjp", "gif", "bmp", "webp", "svg", "svgz",
        "tif", "tiff", "heic", "heif", "avif", "ico", "psd", "raw", "xbm",
    };

    public static bool IsDocument(string extension) => Documents.Contains(extension);

    public static bool IsImage(string extension) => Images.Contains(extension);

    public static bool Passes(FileFilter filter, string extension) => filter switch
    {
        FileFilter.Documents => IsDocument(extension),
        FileFilter.Images => IsImage(extension),
        _ => true,
    };
}
