namespace Pluck.Shell;

internal sealed class Tray : IDisposable
{
    private readonly NotifyIcon _icon;

    public Tray(Action openSettings, Action rescan, Action openLog, Action quit)
    {
        var menu = new ContextMenuStrip
        {
            Renderer = new MenuRenderer(),
            ShowImageMargin = false,
            Font = new Font("Segoe UI", 9.5f),
        };
        menu.Items.Add(Item("Settings", openSettings));
        menu.Items.Add(Item("Rescan folders", rescan));
        menu.Items.Add(Item("Open log", openLog));
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(Item("Quit Pluck", quit));

        _icon = new NotifyIcon
        {
            Icon = Logo.Icon(SystemInformation.SmallIconSize.Width, TaskbarIsLight()),
            Text = "Pluck",
            ContextMenuStrip = menu,
            Visible = true,
        };
        _icon.DoubleClick += (_, _) => openSettings();
    }

    public void Toast(string message) => _icon.ShowBalloonTip(5000, "Pluck", message, ToolTipIcon.None);

    public void Dispose()
    {
        _icon.Visible = false;
        _icon.Dispose();
    }

    private static ToolStripMenuItem Item(string text, Action run)
    {
        var item = new ToolStripMenuItem(text) { ForeColor = MenuRenderer.Text, Padding = new Padding(4) };
        item.Click += (_, _) => run();
        return item;
    }

    private static bool TaskbarIsLight()
    {
        using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(
            @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
        return key?.GetValue("SystemUsesLightTheme") is 1;
    }

    private sealed class MenuRenderer() : ToolStripProfessionalRenderer(new Colors())
    {
        public static readonly Color Text = ColorTranslator.FromHtml("#ECEBFF");
        private static readonly Color Hover = ColorTranslator.FromHtml("#383C94");

        protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
        {
            e.TextColor = Text;
            base.OnRenderItemText(e);
        }

        // The color table does not reach the highlight of a drop down item, which stays system blue.
        protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
        {
            if (!e.Item.Selected) return;
            using var brush = new SolidBrush(Hover);
            e.Graphics.FillRectangle(brush, 2, 0, e.Item.Width - 4, e.Item.Height);
        }
    }

    private sealed class Colors : ProfessionalColorTable
    {
        private static readonly Color Panel = ColorTranslator.FromHtml("#12144B");
        private static readonly Color Line = ColorTranslator.FromHtml("#24276B");

        public override Color ToolStripDropDownBackground => Panel;
        public override Color MenuBorder => Line;
        public override Color SeparatorDark => Line;
        public override Color SeparatorLight => Panel;
    }
}
