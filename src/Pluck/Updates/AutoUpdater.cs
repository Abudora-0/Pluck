using System.Diagnostics;
using Pluck.Core.Settings;
using Pluck.Setup;

namespace Pluck.Updates;

/// <summary>
/// Decides when to look for a new version and when to put it in. A copy that Setup installed updates itself
/// once nothing of Pluck is on screen. A copy from a zip only says that a new version is out.
/// </summary>
internal sealed class AutoUpdater : IDisposable
{
    // PLUCK_UPDATE_SECONDS shortens every wait for the test.
    private static readonly int Hurry =
        int.TryParse(Environment.GetEnvironmentVariable("PLUCK_UPDATE_SECONDS"), out var seconds) ? seconds : 0;
    private static readonly TimeSpan FirstCheck = Wait(TimeSpan.FromMinutes(1));
    private static readonly TimeSpan Daily = Wait(TimeSpan.FromHours(24));
    private static readonly TimeSpan UntilQuiet = Wait(TimeSpan.FromMinutes(1));

    private readonly System.Windows.Forms.Timer _timer = new();
    private readonly Updater _updater = new();
    private readonly AppSettings _settings;
    private readonly Action _save;
    private readonly Func<bool> _quiet;
    private readonly Action<string> _tell;
    private readonly Action _exit;

    private (Version Version, string Path)? _downloaded;
    private bool _askedFor;
    private bool _checking;

    public AutoUpdater(AppSettings settings, Action save, Func<bool> quiet, Action<string> tell, Action exit)
    {
        (_settings, _save, _quiet, _tell, _exit) = (settings, save, quiet, tell, exit);
        AnnounceUpdate();
        _timer.Tick += async (_, _) => await Tick();
        Schedule(FirstCheck);
    }

    /// <summary>Setup put this copy here, so Setup can replace it.</summary>
    public static bool IsInstalledCopy => Installer.Find() is { } installed
        && Path.TrimEndingDirectorySeparator(Path.GetFullPath(installed.Directory))
            .Equals(Path.TrimEndingDirectorySeparator(AppContext.BaseDirectory), StringComparison.OrdinalIgnoreCase);

    /// <summary>"Check for updates" in the tray menu, which works with automatic updates off too.</summary>
    public async Task CheckNow()
    {
        await Check(askedFor: true);
        InstallWhenQuiet();
    }

    private async Task Tick()
    {
        _timer.Stop();
        // Setup is often still closing when the new version starts, so its file can outlast the first clean up.
        if (_downloaded is null && !_checking) Updater.CleanUp();
        if (_downloaded is null && _settings.AutoUpdate) await Check(askedFor: false);
        if (_downloaded is null) Schedule(Daily);
        else InstallWhenQuiet();
    }

    private async Task Check(bool askedFor)
    {
        if (_checking) return;
        _checking = true;
        try
        {
            var release = await _updater.Newer();
            if (release is null)
            {
                if (askedFor) _tell($"You have the newest Pluck, {Installer.Version}.");
                return;
            }

            var version = release.Version.ToString();
            if (!IsInstalledCopy)
            {
                // A zip is wherever someone put it, so they replace it themselves.
                if (askedFor) OpenDownloadPage();
                else if (_settings.UpdateSeen != version) _tell($"Pluck {version} is out. Check for updates in the tray menu opens the download page.");
                _settings.UpdateSeen = version;
                _save();
                return;
            }

            // An install that failed is not tried again by itself, or Pluck would restart over and over.
            if (!askedFor && _settings.UpdateTried == version) return;
            if (askedFor) _tell($"Getting Pluck {version}. It installs once no file dialog is open.");
            _downloaded = (release.Version, await Task.Run(() => _updater.Download(release)));
            _askedFor = askedFor;
        }
        catch (Exception e)
        {
            Log.Write($"Update check failed: {e.Message}");
            if (askedFor) _tell("Pluck couldn't check for updates. Details are in the log.");
        }
        finally
        {
            _checking = false;
        }
    }

    private void InstallWhenQuiet()
    {
        if (_downloaded is not { } update) return;
        // Switched off while it was waiting.
        if (!_settings.AutoUpdate && !_askedFor)
        {
            _downloaded = null;
            Schedule(Daily);
            return;
        }
        if (!_quiet())
        {
            Schedule(UntilQuiet);
            return;
        }

        _timer.Stop();
        _settings.UpdateTried = update.Version.ToString();
        _save();
        Log.Write($"Installing Pluck {update.Version}");
        try
        {
            Updater.Install(update.Path);
        }
        catch (System.ComponentModel.Win32Exception e)
        {
            // Antivirus can refuse to start an installer that is not code signed.
            Log.Write($"Starting the installer failed: {e.Message}");
            _tell($"Windows wouldn't start the Pluck {update.Version} installer. Check for updates in the tray menu tries again.");
            _downloaded = null;
            Schedule(Daily);
            return;
        }
        _exit();
    }

    /// <summary>The first run after an update says so, then tidies the download away.</summary>
    private void AnnounceUpdate()
    {
        Updater.CleanUp();
        if (_settings.LastVersion == Installer.Version) return;
        if (Version.TryParse(_settings.LastVersion, out var last) && last < Version.Parse(Installer.Version))
            _tell($"Pluck updated to {Installer.Version}.");
        _settings.LastVersion = Installer.Version;
        _save();
    }

    private void Schedule(TimeSpan wait)
    {
        _timer.Stop();
        _timer.Interval = (int)wait.TotalMilliseconds;
        _timer.Start();
    }

    private static TimeSpan Wait(TimeSpan normal) => Hurry > 0 ? TimeSpan.FromSeconds(Hurry) : normal;

    private static void OpenDownloadPage() =>
        Process.Start(new ProcessStartInfo($"{Installer.Site}/#download") { UseShellExecute = true })?.Dispose();

    public void Dispose()
    {
        _timer.Dispose();
        _updater.Dispose();
    }
}
