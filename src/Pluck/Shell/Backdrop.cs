using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using Pluck.Core.Dialogs;
using Pluck.Interop;

namespace Pluck.Shell;

/// <summary>
/// A click-through layered window behind the panel. It draws the smooth 16px corners, the 1px border
/// and the deep shadow, none of which a window hosting a browser control can do itself.
/// </summary>
internal sealed class Backdrop : Form
{
    public const int Radius = 16;
    private const int ShadowReach = 60;
    private const int Drop = 22;

    private ScreenRect _drawn;

    public Backdrop()
    {
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        AutoScaleMode = AutoScaleMode.None;
    }

    protected override bool ShowWithoutActivation => true;

    protected override CreateParams CreateParams
    {
        get
        {
            var p = base.CreateParams;
            // Topmost is set here: the TopMost property activates the window when it is shown.
            p.ExStyle |= Native.WsExTopMost | Native.WsExLayered | Native.WsExTransparent
                | Native.WsExToolWindow | Native.WsExNoActivate;
            return p;
        }
    }

    protected override void WndProc(ref Message m)
    {
        // Size is set explicitly from the dialog's DPI.
        if (m.Msg == Native.WmDpiChanged) return;
        base.WndProc(ref m);
    }

    public void Draw(ScreenRect panel, float scale)
    {
        if (panel == _drawn) return;
        _drawn = panel;

        var margin = (int)(ShadowReach * scale);
        var width = panel.Width + margin * 2;
        var height = panel.Height + margin * 2;
        using var bitmap = new Bitmap(width, height, PixelFormat.Format32bppPArgb);
        using (var g = Graphics.FromImage(bitmap))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            var body = new RectangleF(margin, margin, panel.Width, panel.Height);
            DrawShadow(g, body, margin - Drop * scale, scale);

            using var outline = Shapes.Rounded(body, Radius * scale);
            using var border = new SolidBrush(ColorTranslator.FromHtml("#24276B"));
            g.FillPath(border, outline);
            using var inner = Shapes.Rounded(RectangleF.Inflate(body, -scale, -scale), (Radius - 1) * scale);
            using var fill = new SolidBrush(ColorTranslator.FromHtml("#12144B"));
            g.FillPath(fill, inner);
        }
        Present(bitmap, panel.Left - margin, panel.Top - margin);
    }

    private static void DrawShadow(Graphics g, RectangleF body, float spread, float scale)
    {
        const int Steps = 24;
        var shadow = body with { Y = body.Y + Drop * scale };
        using var brush = new SolidBrush(Color.FromArgb(7, 0, 0, 0));
        // Stacked translucent shapes add up to a soft falloff.
        for (var i = Steps; i > 0; i--)
        {
            var grow = spread * i / Steps;
            using var path = Shapes.Rounded(RectangleF.Inflate(shadow, grow, grow), Radius * scale + grow);
            g.FillPath(brush, path);
        }
    }

    private void Present(Bitmap bitmap, int x, int y)
    {
        var screen = GetDC(0);
        var memory = CreateCompatibleDC(screen);
        var handle = bitmap.GetHbitmap(Color.FromArgb(0));
        var previous = SelectObject(memory, handle);
        try
        {
            var position = new Point(x, y);
            var size = bitmap.Size;
            var source = Point.Empty;
            var blend = new BlendFunction { SourceConstantAlpha = 255, AlphaFormat = 1 };
            UpdateLayeredWindow(Handle, screen, ref position, ref size, memory, ref source, 0, ref blend, 2);
        }
        finally
        {
            SelectObject(memory, previous);
            DeleteObject(handle);
            DeleteDC(memory);
            ReleaseDC(0, screen);
        }
    }

    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    private struct BlendFunction
    {
        public byte BlendOp, BlendFlags, SourceConstantAlpha, AlphaFormat;
    }

    [DllImport("user32.dll")]
    private static extern bool UpdateLayeredWindow(nint hwnd, nint screen, ref Point position, ref Size size,
        nint source, ref Point sourcePosition, int key, ref BlendFunction blend, int flags);

    [DllImport("user32.dll")]
    private static extern nint GetDC(nint hwnd);

    [DllImport("user32.dll")]
    private static extern int ReleaseDC(nint hwnd, nint dc);

    [DllImport("gdi32.dll")]
    private static extern nint CreateCompatibleDC(nint dc);

    [DllImport("gdi32.dll")]
    private static extern nint SelectObject(nint dc, nint item);

    [DllImport("gdi32.dll")]
    private static extern bool DeleteObject(nint item);

    [DllImport("gdi32.dll")]
    private static extern bool DeleteDC(nint dc);
}
