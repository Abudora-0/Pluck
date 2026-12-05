using System.Drawing.Drawing2D;
using Pluck.Interop;

namespace Pluck.Shell;

/// <summary>The row shift mark: three rounded bars with the middle one slid right.</summary>
internal static class Logo
{
    public static Icon Icon(int size, bool lightBackground)
    {
        using var bitmap = new Bitmap(size, size);
        using (var g = Graphics.FromImage(bitmap))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.ScaleTransform(size / 40f, size / 40f);
            g.TranslateTransform(-5, -4);
            var rest = ColorTranslator.FromHtml(lightBackground ? "#A9ACE0" : "#55579A");
            var middle = ColorTranslator.FromHtml(lightBackground ? "#3A2BD6" : "#FFD84A");
            Bar(g, rest, 6, 9, 28);
            Bar(g, middle, 14, 20, 30);
            Bar(g, rest, 6, 31, 22);
        }

        var handle = bitmap.GetHicon();
        try
        {
            using var borrowed = System.Drawing.Icon.FromHandle(handle);
            return (Icon)borrowed.Clone();
        }
        finally
        {
            Native.DestroyIcon(handle);
        }
    }

    private static void Bar(Graphics g, Color color, float x, float y, float width)
    {
        using var brush = new SolidBrush(color);
        using var path = Shapes.Rounded(new RectangleF(x, y, width, 8), 4);
        g.FillPath(brush, path);
    }
}
