using Pluck.Core.Dialogs;
using Pluck.Core.Display;
using Pluck.Core.Search;
using Pluck.Core.Settings;

namespace Pluck.Core.Tests;

public class RulesTests
{
    [Theory]
    [InlineData("1148", "&Open", DialogMode.Open)]
    [InlineData("FileNameControlHost", "&Save", DialogMode.Save)]
    [InlineData("FileNameControlHost", "Speichern", DialogMode.Save)]
    [InlineData("1148", "Öffnen", DialogMode.Open)]
    [InlineData("1152", "&Save", DialogMode.Save)]
    public void Classifies_file_dialogs(string nameBox, string button, DialogMode expected) =>
        Assert.Equal(expected, DialogRules.Classify(nameBox, button));

    [Theory]
    [InlineData("Select Folder")]
    [InlineData("&Select folder")]
    public void Recognises_folder_pickers(string button) =>
        Assert.Equal(DialogMode.Folder, DialogRules.Classify("1152", button));

    [Fact]
    public void Other_windows_are_ignored() => Assert.Null(DialogRules.Classify(null, "OK"));

    [Theory]
    [InlineData("All files (*.*)", FileFilter.All)]
    [InlineData("Image files (*.png;*.jpg;*.jpeg)", FileFilter.Images)]
    [InlineData("Custom Files (*.pdf;*.docx)", FileFilter.Documents)]
    [InlineData("Custom Files (*.pdf;*.png)", FileFilter.All)]
    [InlineData("Image Files", FileFilter.Images)]
    [InlineData("Text Documents", FileFilter.Documents)]
    [InlineData("", FileFilter.All)]
    public void Reads_the_dialog_file_type(string text, FileFilter expected) =>
        Assert.Equal(expected, DialogRules.FilterFor(text));

    [Theory]
    [InlineData("Text files (*.txt)", "txt")]
    [InlineData("All files (*.*)", "")]
    [InlineData("PDF", "")]
    public void Knows_the_extension_a_file_type_adds(string text, string expected) =>
        Assert.Equal(expected, DialogRules.TypeExtension(text));

    [Fact]
    public void Panel_docks_right_then_left_then_inside()
    {
        var work = new ScreenRect(0, 0, 1920, 1040);

        var right = PanelPlacement.Dock(new ScreenRect(200, 200, 700, 500), 460, 660, work, 12);
        var left = PanelPlacement.Dock(new ScreenRect(1100, 200, 700, 500), 460, 660, work, 12);
        var inside = PanelPlacement.Dock(new ScreenRect(100, 0, 1750, 1040), 460, 660, work, 12);

        Assert.Equal(912, right.Left);
        Assert.Equal(628, left.Left);
        Assert.Equal(1460, inside.Left);
        Assert.Equal(120, right.Top);
    }

    [Fact]
    public void Panel_stays_inside_the_work_area()
    {
        var work = new ScreenRect(-1280, 0, 1280, 600);
        var placed = PanelPlacement.Dock(new ScreenRect(-1200, 500, 400, 300), 460, 660, work, 12);

        Assert.Equal(0, placed.Top);
        Assert.Equal(600, placed.Height);
    }

    [Theory]
    [InlineData("ctrl+space", "Ctrl+Space")]
    [InlineData("Shift+Ctrl+k", "Ctrl+Shift+K")]
    [InlineData("F9", "F9")]
    [InlineData("Alt+`", "Alt+`")]
    public void Parses_hotkeys(string input, string expected) =>
        Assert.Equal(expected, HotkeySpec.TryParse(input)?.Text);

    [Theory]
    [InlineData("K")]
    [InlineData("Shift+K")]
    [InlineData("Ctrl")]
    [InlineData("Ctrl+Banana")]
    [InlineData("")]
    public void Rejects_hotkeys_that_would_get_in_the_way(string input) => Assert.Null(HotkeySpec.TryParse(input));

    [Fact]
    public void Formats_row_details()
    {
        var now = new DateTime(2026, 12, 5, 12, 0, 0);
        Assert.Equal("Today", Format.When(now.AddHours(-2), now));
        Assert.Equal("Mon", Format.When(new DateTime(2026, 11, 30), now));
        Assert.Equal("Nov 21", Format.When(new DateTime(2026, 11, 21), now));
        Assert.Equal("2024", Format.When(new DateTime(2024, 3, 1), now));
        Assert.Equal("284 KB", Format.Size(284 * 1024));
        Assert.Equal("2.1 MB", Format.Size(2_202_010));

        var crumb = Format.Parent(@"C:\Users\me\Documents\Finance\2026\Invoices\a.pdf", @"C:\Users\me");
        Assert.Equal(new Breadcrumb("Documents › Finance › 2026 ›", "Invoices"), crumb);
        Assert.Equal("This PC", Format.Parent(@"C:\Users\me\Downloads", @"C:\Users\me").Tail);
        Assert.Equal([[0, 2], [5, 1]], Format.Ranges([0, 1, 5]));
    }

    [Fact]
    public void Settings_survive_a_round_trip_and_a_broken_file()
    {
        using var temp = new TempFolder();
        var store = new SettingsStore(Path.Combine(temp.Path, "settings.json"));
        store.Save(new AppSettings { Folders = [@"D:\Projects"], ExcludedApps = ["Code.exe"] });

        var loaded = store.Load(() => new AppSettings());
        Assert.Equal([@"D:\Projects"], loaded.Folders);
        Assert.True(loaded.IsExcluded("code.exe"));

        temp.File("settings.json", "{ not json");
        Assert.Empty(store.Load(() => new AppSettings()).Folders);
    }
}
