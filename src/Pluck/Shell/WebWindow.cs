using System.Text.Json;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;
using Pluck.Core.Dialogs;
using Pluck.Interop;

namespace Pluck.Shell;

/// <summary>
/// A frameless window showing one local page. A floating window is the overlay panel: topmost, no taskbar
/// entry, with the drawn backdrop behind it.
/// </summary>
internal sealed class WebWindow : Form
{
    // The .example top level domain never resolves, so nothing can leave the machine through it.
    private const string Origin = "https://pluck.example/";
    private const int DwmwaWindowCornerPreference = 33;
    private const int DwmwcpRound = 2;

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private readonly bool _floating;
    private readonly Backdrop? _backdrop;
    private WebView2 _web = NewView();
    private TaskCompletionSource _ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private float _scale = 1;
    private CoreWebView2Environment? _environment;
    private string _page = "";
    private string? _root;
    private Task? _waking;

    public WebWindow(bool floating)
    {
        _floating = floating;
        Text = "Pluck";
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.Manual;
        AutoScaleMode = AutoScaleMode.None;
        BackColor = Theme.Current.Panel;
        ShowInTaskbar = !floating;
        Controls.Add(_web);
        if (floating)
        {
            _backdrop = new Backdrop();
            Owner = _backdrop;
        }
        Theme.Changed += OnThemeChanged;
    }

    private void OnThemeChanged()
    {
        BackColor = Theme.Current.Panel;
        _web.DefaultBackgroundColor = Theme.Current.Panel;
        Post(new { type = "theme", theme = Theme.Current.Id });
    }

    public event Action<JsonElement>? Message;
    public event Action? CloseRequested;

    /// <summary>True for this window and the backdrop drawn behind it.</summary>
    public bool Owns(nint hwnd) => hwnd == Handle || (_backdrop is { IsHandleCreated: true } && hwnd == _backdrop.Handle);

    /// <summary>Completes once the page has loaded and asked for its data.</summary>
    public Task Ready => _ready.Task;

    protected override bool ShowWithoutActivation => _floating;

    protected override CreateParams CreateParams
    {
        get
        {
            var p = base.CreateParams;
            // Topmost is set here: the TopMost property activates the window when it is shown.
            if (_floating) p.ExStyle |= Native.WsExToolWindow | Native.WsExTopMost;
            return p;
        }
    }

    private static WebView2 NewView() => new() { Dock = DockStyle.Fill, DefaultBackgroundColor = Theme.Current.Panel };

    /// <summary>True once <see cref="Sleep"/> has let the browser go. <see cref="Wake"/> loads the page again.</summary>
    public bool IsAsleep { get; private set; }

    /// <summary>Lets go of the browser behind a hidden window, which frees most of the memory it holds.</summary>
    public void Sleep()
    {
        if (IsAsleep || Visible || _environment is null) return;
        IsAsleep = true;
        ReplaceView();
    }

    private void ReplaceView()
    {
        Controls.Remove(_web);
        _web.Dispose();
        _web = NewView();
        Controls.Add(_web);
        _ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    /// <summary>Loads the page again after <see cref="Sleep"/>, and completes once it is ready for messages.</summary>
    public Task Wake() => IsAsleep ? _waking ??= WakeUp() : Task.CompletedTask;

    private async Task WakeUp()
    {
        try
        {
            await LoadPage(_environment!, _page, _root);
            await Ready.WaitAsync(TimeSpan.FromSeconds(20));
            IsAsleep = false;
        }
        catch
        {
            // The next try starts on a fresh view, or this one's handlers would be attached twice.
            ReplaceView();
            throw;
        }
        finally
        {
            _waking = null;
        }
    }

    public async Task LoadPage(CoreWebView2Environment environment, string page, string? root = null)
    {
        _environment = environment;
        _page = page;
        _root = root;
        _ = Handle;
        await _web.EnsureCoreWebView2Async(environment);
        var core = _web.CoreWebView2;

        var settings = core.Settings;
        settings.AreDefaultContextMenusEnabled = false;
        settings.AreBrowserAcceleratorKeysEnabled = false;
        settings.IsStatusBarEnabled = false;
        settings.IsZoomControlEnabled = false;
        settings.IsPinchZoomEnabled = false;
        settings.IsSwipeNavigationEnabled = false;
        settings.IsGeneralAutofillEnabled = false;
        settings.IsPasswordAutosaveEnabled = false;
        settings.IsReputationCheckingRequired = false;
        settings.IsNonClientRegionSupportEnabled = !_floating;
#if !DEBUG
        settings.AreDevToolsEnabled = false;
#endif

        core.SetVirtualHostNameToFolderMapping("pluck.example", root ?? AppPaths.Web, CoreWebView2HostResourceAccessKind.DenyCors);
        core.NavigationStarting += (_, e) => e.Cancel = !e.Uri.StartsWith(Origin, StringComparison.OrdinalIgnoreCase);
        core.NewWindowRequested += (_, e) => e.Handled = true;
        core.WebMessageReceived += (_, e) =>
        {
            using var document = JsonDocument.Parse(e.WebMessageAsJson);
            var message = document.RootElement.Clone();
            if (message.GetProperty("type").GetString() == "ready") _ready.TrySetResult();
            Message?.Invoke(message);
        };
        if (_floating)
        {
            core.AddWebResourceRequestedFilter($"{Thumbnails.Origin}*", CoreWebView2WebResourceContext.Image);
            core.WebResourceRequested += (_, e) => ServeThumbnail(core, e);
        }
        core.ProcessFailed += (_, e) =>
        {
            Log.Write($"WebView2 process failed: {e.ProcessFailedKind}");
            if (e.ProcessFailedKind == CoreWebView2ProcessFailedKind.RenderProcessExited) core.Reload();
        };
        // The page paints in the right colours from its first frame, so the theme goes in the address.
        core.Navigate($"{Origin}{page}?theme={Theme.Current.Id}");
    }

    private static async void ServeThumbnail(CoreWebView2 core, CoreWebView2WebResourceRequestedEventArgs e)
    {
        try
        {
            using var deferral = e.GetDeferral();
            var png = Thumbnails.PathFrom(e.Request.Uri) is { } path ? await Thumbnails.Png(path) : null;
            e.Response = png is null
                ? core.Environment.CreateWebResourceResponse(null, 204, "No Picture", "")
                : core.Environment.CreateWebResourceResponse(
                    new MemoryStream(png), 200, "OK", "Content-Type: image/png\r\nCache-Control: max-age=600");
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.Runtime.InteropServices.COMException)
        {
            // The panel was unloaded while the picture was on its way.
        }
    }

    public void Post(object message)
    {
        if (_web.CoreWebView2 is { } core) core.PostWebMessageAsJson(JsonSerializer.Serialize(message, Json));
    }

    /// <summary>Shows the window at an exact pixel rectangle.</summary>
    public void Reveal(ScreenRect bounds, float scale, bool activate)
    {
        _scale = scale;
        if (_backdrop is not null)
        {
            _backdrop.Draw(bounds, scale);
            if (!_backdrop.Visible) _backdrop.Show();
            // The content sits inside the 1px border the backdrop draws.
            var edge = Math.Max(1, (int)Math.Round(scale));
            bounds = new ScreenRect(bounds.Left + edge, bounds.Top + edge, bounds.Width - edge * 2, bounds.Height - edge * 2);
        }

        Place(bounds);
        if (!Visible) Show();
        // Moving to a monitor with another DPI can resize the window once, so place it again.
        Place(bounds);
        if (activate) TakeFocus();
    }

    public void Conceal()
    {
        if (Visible) Hide();
        _backdrop?.Hide();
    }

    public void TakeFocus()
    {
        Native.Focus(Handle);
        _web.Focus();
        Post(new { type = "focus" });
    }

    private void Place(ScreenRect r) =>
        Native.SetWindowPos(Handle, 0, r.Left, r.Top, r.Width, r.Height, Native.SwpNoActivate | Native.SwpNoZOrder);

    protected override void OnActivated(EventArgs e)
    {
        base.OnActivated(e);
        _web.Focus();
    }

    protected override void OnSizeChanged(EventArgs e)
    {
        base.OnSizeChanged(e);
        if (!_floating || Width <= 0 || Height <= 0) return;
        using var path = Shapes.Rounded(new RectangleF(0, 0, Width, Height), (Backdrop.Radius - 1) * _scale);
        var old = Region;
        Region = new Region(path);
        old?.Dispose();
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        if (_floating) return;
        var preference = DwmwcpRound;
        DwmSetWindowAttribute(Handle, DwmwaWindowCornerPreference, ref preference, sizeof(int));
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        // Alt+F4 on the panel dismisses it. The window itself is reused for the next dialog.
        if (_floating && e.CloseReason == CloseReason.UserClosing)
        {
            e.Cancel = true;
            CloseRequested?.Invoke();
            return;
        }
        base.OnFormClosing(e);
    }

    protected override void WndProc(ref Message m)
    {
        if (_floating && m.Msg == Native.WmDpiChanged) return;
        base.WndProc(ref m);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            Theme.Changed -= OnThemeChanged;
            _web.Dispose();
            Owner = null;
            _backdrop?.Dispose();
        }
        base.Dispose(disposing);
    }

    [System.Runtime.InteropServices.DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(nint hwnd, int attribute, ref int value, int size);
}
