using System.Diagnostics;
using Pluck.Core.History;
using Pluck.Core.Indexing;
using Pluck.Core.Search;
using Xunit.Abstractions;

namespace Pluck.Core.Tests;

public sealed class SearchEngineTests : IDisposable
{
    private const string Root = @"C:\Users\me\Documents";
    private static readonly DateTime Old = DateTime.UtcNow.AddYears(-1);

    private readonly TempFolder _temp = new();
    private readonly IndexStore _store;
    private readonly FileIndex _index = new();
    private readonly UsageBook _usage;
    private readonly SearchEngine _engine;
    private readonly ITestOutputHelper _output;

    public SearchEngineTests(ITestOutputHelper output)
    {
        _output = output;
        _store = new IndexStore(System.IO.Path.Combine(_temp.Path, "index.db"));
        _usage = new UsageBook(_store);
        _engine = new SearchEngine(_index, _usage);
    }

    public void Dispose()
    {
        _store.Dispose();
        _temp.Dispose();
    }

    [Fact]
    public void Browsing_the_top_of_a_drive_reads_the_drive_itself()
    {
        var windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        var drive = System.IO.Path.GetPathRoot(windows)!;

        var response = _engine.Search(new SearchRequest("", "app.exe") { Folders = true, Parent = drive.TrimEnd('\\') });

        var paths = response.Groups.Single().Hits.Select(h => h.Entry.Path).ToList();
        Assert.Equal(drive, paths[0]);
        Assert.Contains(windows, paths, StringComparer.OrdinalIgnoreCase);
    }

    private string Add(string relative, bool folder = false)
    {
        var path = $@"{Root}\{relative}";
        _index.Upsert([new IndexEntry(path, Root, folder, 100, Old)]);
        return path;
    }

    private static List<string> Names(SearchResponse response) =>
        [.. response.Groups.SelectMany(g => g.Hits).Select(h => h.Entry.Name)];

    [Fact]
    public void A_date_filter_keeps_only_what_is_new()
    {
        Add("report old.pdf");
        var yesterday = $@"{Root}\report yesterday.pdf";
        var now = $@"{Root}\report now.pdf";
        _index.Upsert([
            new IndexEntry(yesterday, Root, false, 100, DateTime.UtcNow.AddDays(-1)),
            new IndexEntry(now, Root, false, 100, DateTime.UtcNow),
        ]);
        var since = DateTime.UtcNow.AddHours(-1);

        var typed = _engine.Search(new SearchRequest("report", "chrome.exe") { SinceUtc = since });
        var blank = _engine.Search(new SearchRequest("", "chrome.exe") { SinceUtc = DateTime.UtcNow.AddDays(-7) });

        Assert.Equal(["report now.pdf"], Names(typed));
        Assert.Equal(["report now.pdf", "report yesterday.pdf"], Names(blank));
        Assert.Equal("Newest first", Assert.Single(blank.Groups).Label);
    }

    [Fact]
    public void A_file_that_arrived_today_is_dated_today_however_old_its_contents()
    {
        var path = _temp.File("unzipped.txt");
        File.SetLastWriteTimeUtc(path, Old);

        var entry = Crawler.ToEntry(new FileInfo(path), _temp.Path)!;

        Assert.True(entry.ModifiedUtc > DateTime.UtcNow.AddMinutes(-5));
    }

    [Fact]
    public void Recent_use_outranks_a_better_name_match()
    {
        Add("invoice.pdf");
        var used = Add(@"Finance\old invoice copy.pdf");
        _usage.Record(used, "chrome.exe", PickAction.Open, DateTime.UtcNow);

        var names = Names(_engine.Search(new SearchRequest("invoice", "chrome.exe")));

        Assert.Equal(["old invoice copy.pdf", "invoice.pdf"], names);
    }

    [Fact]
    public void History_in_the_calling_app_outranks_history_elsewhere()
    {
        var mine = Add("report a.pdf");
        var other = Add("report b.pdf");
        var when = DateTime.UtcNow.AddDays(-3);
        _usage.Record(other, "word.exe", PickAction.Open, when);
        _usage.Record(mine, "chrome.exe", PickAction.Open, when);

        Assert.Equal("report a.pdf", Names(_engine.Search(new SearchRequest("report", "chrome.exe")))[0]);
        Assert.Equal("report b.pdf", Names(_engine.Search(new SearchRequest("report", "word.exe")))[0]);
    }

    [Fact]
    public void Frequent_picks_get_their_own_group()
    {
        for (var i = 0; i < 4; i++)
        {
            var path = Add($"invoice_{i}.pdf");
            _usage.Record(path, "chrome.exe", PickAction.Open, DateTime.UtcNow);
        }

        var response = _engine.Search(new SearchRequest("invo", "chrome.exe"));

        Assert.Equal(["Best matches", "Often picked in chrome.exe"], response.Groups.Select(g => g.Label));
        Assert.Equal(4, response.Total);
        Assert.Equal(4, response.Shown);
    }

    [Fact]
    public void Filter_and_folder_view_limit_what_comes_back()
    {
        Add("trip.pdf");
        Add("trip.png");
        Add("trip photos", folder: true);

        Assert.Equal(["trip.png"], Names(_engine.Search(new SearchRequest("trip", "a") { Filter = FileFilter.Images })));
        Assert.Equal(["trip.pdf"], Names(_engine.Search(new SearchRequest("trip", "a") { Filter = FileFilter.Documents })));
        Assert.Equal(["trip photos"], Names(_engine.Search(new SearchRequest("trip", "a") { Folders = true })));
    }

    [Fact]
    public void Tokens_can_match_the_folder_path()
    {
        Add(@"Finance\2026\summary.pdf");
        Add(@"Photos\summary.pdf");

        var response = _engine.Search(new SearchRequest("finance summ", "a"));

        Assert.Equal(1, response.Total);
        var hit = response.Groups[0].Hits[0];
        Assert.Equal([0, 1, 2, 3], hit.NameMatches);
    }

    [Fact]
    public void Path_matching_ignores_everything_above_the_indexed_folder()
    {
        Add("notes.txt");
        Assert.Equal(0, _engine.Search(new SearchRequest("users", "a")).Total);
    }

    [Fact]
    public void Empty_query_offers_what_was_last_used_in_the_app()
    {
        var path = Add("resume.docx");
        Add("other.docx");
        _usage.Record(path, "chrome.exe", PickAction.Open, DateTime.UtcNow);

        var response = _engine.Search(new SearchRequest("", "chrome.exe"));

        Assert.Equal("Last used in chrome.exe", Assert.Single(response.Groups).Label);
        Assert.Equal(["resume.docx"], Names(response));
    }

    [Fact]
    public void Save_mode_lists_pinned_folders_first()
    {
        var saved = Add("Downloads", folder: true);
        var pinned = Add("Invoices", folder: true);
        Add("Finance", folder: true);
        _usage.Record(saved, "chrome.exe", PickAction.Save, DateTime.UtcNow);
        _usage.TogglePin(pinned);

        var request = new SearchRequest("fin", "chrome.exe") { Folders = true, Action = PickAction.Save };
        var response = _engine.Search(request);

        Assert.Equal(["Best matches", "Pinned & often used"], response.Groups.Select(g => g.Label));
        Assert.Equal(["Finance", "Invoices", "Downloads"], Names(response));
    }

    [Fact]
    public void Browsing_shows_only_direct_children()
    {
        var finance = Add("Finance", folder: true);
        Add(@"Finance\2026", folder: true);
        Add(@"Finance\2026\Deep", folder: true);
        Add(@"Finance Old", folder: true);

        var request = new SearchRequest("", "a") { Folders = true, Action = PickAction.Save, Parent = finance };

        Assert.Equal(["Finance", "2026"], Names(_engine.Search(request)));
    }

    [Fact]
    public void Browsing_a_folder_outside_the_index_reads_it_from_disk()
    {
        var outside = System.IO.Path.Combine(_temp.Path, "Projects");
        Directory.CreateDirectory(System.IO.Path.Combine(outside, "Alpha"));
        Directory.CreateDirectory(System.IO.Path.Combine(outside, "Beta"));
        File.WriteAllText(System.IO.Path.Combine(outside, "notes.txt"), "x");

        var request = new SearchRequest("", "a") { Folders = true, Action = PickAction.Save, Parent = outside };

        Assert.Equal(["Projects", "Alpha", "Beta"], Names(_engine.Search(request)));
        Assert.Equal(["notes.txt"], Names(_engine.Search(request with { Folders = false })));
    }

    [Fact]
    public void Searching_200k_entries_stays_within_the_keystroke_budget()
    {
        string[] words = ["report", "invoice", "photo", "draft", "notes", "budget", "scan", "meeting"];
        var entries = Enumerable.Range(0, 200_000).Select(i => new IndexEntry(
            $@"{Root}\{words[i % 8]} folder {i % 500}\{words[(i / 8) % 8]}_{words[(i / 64) % 8]}_{i}.pdf", Root, false, i, Old));
        _index.Upsert(entries);
        _index.Snapshot();
        _engine.Search(new SearchRequest("warm up", "a"));

        var worst = TimeSpan.Zero;
        foreach (var query in new[] { "i", "in", "inv", "invo", "budget scan", "rpt" })
        {
            var clock = Stopwatch.StartNew();
            _engine.Search(new SearchRequest(query, "a"));
            _output.WriteLine($"{query}: {clock.Elapsed.TotalMilliseconds:0.0} ms");
            if (clock.Elapsed > worst) worst = clock.Elapsed;
        }

        // The target is 50 ms. The margin allows for a loaded build machine and a debug build.
        Assert.True(worst < TimeSpan.FromMilliseconds(250), $"Slowest query took {worst.TotalMilliseconds:0} ms");
    }
}
