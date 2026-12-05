namespace Pluck.Core.Dialogs;

public readonly record struct ScreenRect(int Left, int Top, int Width, int Height)
{
    public int Right => Left + Width;
    public int Bottom => Top + Height;
}

public static class PanelPlacement
{
    /// <summary>Docks right of the dialog, then left, and otherwise overlaps its right side.</summary>
    public static ScreenRect Dock(ScreenRect dialog, int width, int height, ScreenRect workArea, int gap)
    {
        height = Math.Min(height, workArea.Height);

        int left;
        if (dialog.Right + gap + width <= workArea.Right) left = dialog.Right + gap;
        else if (dialog.Left - gap - width >= workArea.Left) left = dialog.Left - gap - width;
        else left = workArea.Right - width;

        var top = dialog.Top + (dialog.Height - height) / 2;
        top = Math.Clamp(top, workArea.Top, workArea.Bottom - height);
        return new ScreenRect(left, top, width, height);
    }
}
