using Pluck.Core.Indexing;

namespace Pluck.Core.Tests;

public sealed class IndexerTests : IDisposable
{
    private readonly TempFolder _temp = new();
    private readonly TempFolder _data = new();

    public void Dispose()
    {
        _temp.Dispose();
        _data.Dispose();
    }

    private string Database => Path.Combine(_data.Path, "index.db");

    private static async Task WaitFor(Func<bool> condition)
    {
        for (var i = 0; i < 100 && !condition(); i++) await Task.Delay(100);
        Assert.True(condition(), "The index did not catch up in time.");
    }

    [Fact]
    public async Task Scans_a_folder_and_skips_noise()
    {
        var kept = _temp.File(@"docs\a.txt");
        _temp.File(@"node_modules\package\index.js");
        _temp.File(@".git\config");
        _temp.File("~$a.docx");
        var index = new FileIndex();
        using var store = new IndexStore(Database);
        using var indexer = new Indexer(index, store);

        indexer.SetRoots([_temp.Path]);
        await indexer.WhenIdle();

        Assert.NotNull(index.Find(kept));
        Assert.NotNull(index.Find(_temp.Path));
        Assert.Equal(3, index.Count);
        Assert.Equal(FolderState.Done, Assert.Single(indexer.Status).State);
    }

    [Fact]
    public async Task Follows_changes_and_remembers_them()
    {
        var index = new FileIndex();
        using (var store = new IndexStore(Database))
        using (var indexer = new Indexer(index, store))
        {
            indexer.SetRoots([_temp.Path]);
            await indexer.WhenIdle();

            var created = _temp.File(@"new\report.pdf");
            await WaitFor(() => index.Find(created) is not null);

            var folder = Path.Combine(_temp.Path, "new");
            var renamed = Path.Combine(_temp.Path, "renamed");
            Directory.Move(folder, renamed);
            await WaitFor(() => index.Find(Path.Combine(renamed, "report.pdf")) is not null && index.Find(created) is null);

            _temp.File("gone.txt");
            await WaitFor(() => index.Find(Path.Combine(_temp.Path, "gone.txt")) is not null);
            File.Delete(Path.Combine(_temp.Path, "gone.txt"));
            await WaitFor(() => index.Find(Path.Combine(_temp.Path, "gone.txt")) is null);
            await indexer.WhenIdle();
        }

        using var reopened = new IndexStore(Database);
        var names = reopened.LoadEntries().Select(e => e.Name).Order().ToList();
        Assert.Contains("report.pdf", names);
        Assert.Contains("renamed", names);
        Assert.DoesNotContain("new", names);
        Assert.DoesNotContain("gone.txt", names);
    }

    [Fact]
    public async Task Removing_a_folder_forgets_its_files()
    {
        _temp.File("a.txt");
        var index = new FileIndex();
        using var store = new IndexStore(Database);
        using var indexer = new Indexer(index, store);
        indexer.SetRoots([_temp.Path]);
        await indexer.WhenIdle();

        indexer.SetRoots([]);
        await indexer.WhenIdle();

        Assert.Equal(0, index.Count);
        Assert.Empty(store.LoadEntries());
    }

    [Fact]
    public void Nested_folders_collapse_into_their_parent()
    {
        var roots = Indexer.Normalize([@"D:\Projects\", @"D:\Projects\Pluck", @"D:\Projects2", @"d:\projects"]);
        Assert.Equal([@"D:\Projects", @"D:\Projects2"], roots);
    }
}
