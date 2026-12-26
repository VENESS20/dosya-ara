using DosyaAra.App.Services;
using DosyaAra.App.ViewModels;
using DosyaAra.Core.Index;

namespace DosyaAra.Tests.IndexV2;

/// <summary>Regressions for the block scan, incremental orders, change queue and never-restarted searches.</summary>
[Collection("IndexV2")]
public sealed class IndexSpeedTests
{
    private static string Fold(string text) => new(text.Select(c => c is 'I' or 'İ' or 'ı' or 'i' ? 'I' : char.ToUpperInvariant(c)).ToArray());
    private static int[] Live(CompactFileIndex index) => Enumerable.Range(0, index.Count)
        .Where(id => (index[id].Flags & (IndexEntryFlags.Root | IndexEntryFlags.Deleted)) == 0).ToArray();

    private static IndexSnapshotBuilder Large(int count, Random random)
    {
        // More than one name block and enough entries for the parallel path; neighbours form words across name borders.
        string[] pieces = ["rap", "or", "RAPOR", "İş", "ış", "IŞIK", "txt", ".txt", ".md", "Kelvin", "K", "a", "ab", "ba", "çalışma", "ſ", "x"];
        var builder = new IndexSnapshotBuilder(); int root = builder.AddRoot(@"C:\fixture"); var parents = new List<int> { root };
        for (int i = 0; i < count; i++)
        {
            string name = string.Concat(Enumerable.Range(0, random.Next(1, 5)).Select(_ => pieces[random.Next(pieces.Length)]));
            bool directory = i % 9 == 0;
            int id = builder.Add(parents[random.Next(Math.Max(0, parents.Count - 40), parents.Count)], name, directory ? 0 : random.Next(50), DateTime.UnixEpoch.AddDays(random.Next(20)),
                directory ? IndexEntryFlags.Directory : IndexEntryFlags.None);
            if (directory) parents.Add(id);
        }
        return builder;
    }

    [Fact]
    public void Block_scan_matches_an_independent_reference_for_every_kind_of_literal()
    {
        var index = Large(40_000, new Random(41)).Build(); var ids = Live(index); var engine = new IndexSearchEngine();
        var names = ids.ToDictionary(id => id, id => Fold(index.GetName(id).ToString())); var paths = ids.ToDictionary(id => id, id => Fold(index.GetPath(id)));
        bool Has(Dictionary<int, string> source, int id, string text) => source[id].Contains(Fold(text), StringComparison.Ordinal);
        bool Folder(int id) => (index[id].Flags & IndexEntryFlags.Directory) != 0;
        var cases = new (string Query, Func<int, bool> Expected)[]
        {
            ("rapor", id => Has(names, id, "rapor")), ("i", id => Has(names, id, "i")), ("İŞ", id => Has(names, id, "İŞ")), ("k", id => Has(names, id, "k")),
            ("s", id => Has(names, id, "s")), ("orrap", id => Has(names, id, "orrap")), ("abba txt", id => Has(names, id, "abba") && Has(names, id, "txt")),
            ("rapor !md", id => Has(names, id, "rapor") && !Has(names, id, "md")), ("*.txt", id => names[id].EndsWith(".TXT")),
            ("rap*md", id => names[id].StartsWith("RAP") && names[id].EndsWith("MD") && names[id].Length >= 5), ("ext:txt", id => !Folder(id) && names[id].EndsWith(".TXT")),
            ("klasor:rapor", id => Folder(id) && Has(names, id, "rapor")), ("dosya:ışık", id => !Folder(id) && Has(names, id, "ışık")),
            ("yol:rapor", id => Has(paths, id, "rapor")), ("yol:or\\rap", id => Has(paths, id, "or\\rap")), ("yol:fixture\\a", id => Has(paths, id, "fixture\\a")),
            ("yol:x\\", id => Has(paths, id, "x\\")), ("!yol:a", id => !Has(paths, id, "a")), ("yol:C:\\", _ => true), ("or\\rap", id => Has(paths, id, "or\\rap")), ("C:\\fixture\\a", id => Has(paths, id, "C:\\fixture\\a")),
            ("yok-böyle", _ => false)
        };
        foreach (var (query, expected) in cases)
        {
            var wanted = ids.Where(expected).ToArray();
            foreach (var sort in Enum.GetValues<IndexSort>())
            {
                var found = engine.Search(index, IndexQueryParser.Parse(query), sort); Assert.True(found.Succeeded);
                Assert.True(wanted.SequenceEqual(found.Ids.Order()), $"{query} / {sort}: {wanted.Length} beklenirken {found.Ids.Count} sonuç");
            }
        }
    }

    [Fact]
    public void Parallel_sorts_and_incremental_orders_match_independent_order_with_recreated_entries()
    {
        var random = new Random(7); var index = Large(30_000, random).Build(); index.PrepareSearch(); AssertSorted(index);
        for (int round = 0; round < 3; round++)
        {
            var edit = new IndexSnapshotBuilder(index); var live = Live(index);
            foreach (int id in Enumerable.Range(0, 40).Select(_ => live[random.Next(live.Length)]).Distinct().Where(id => (index[id].Flags & IndexEntryFlags.Directory) == 0))
            {
                // A deleted and re-created file shares its path with the tombstone; case twins share the folded path.
                edit.Delete(id); edit.Add(index[id].Parent, index.GetName(id), 7, DateTime.UnixEpoch);
                if (round == 1) edit.Add(index[id].Parent, index.GetName(id).ToString().ToUpperInvariant(), 8, DateTime.UnixEpoch);
            }
            edit.Add(0, new string('u', 200 + round), 1, DateTime.UnixEpoch); // longer than every previous name
            index = edit.Build(); index.PrepareSearch(); AssertSorted(index);
        }
    }
    private static void AssertSorted(CompactFileIndex index)
    {
        var ids = Live(index); var engine = new IndexSearchEngine(); var all = IndexQueryParser.Parse("");
        var names = ids.ToDictionary(id => id, id => Fold(index.GetName(id).ToString())); var paths = ids.ToDictionary(id => id, id => Fold(index.GetPath(id)));
        IEnumerable<int> Ties(IOrderedEnumerable<int> rows) => rows.ThenBy(id => paths[id], StringComparer.Ordinal).ThenBy(id => id);
        Assert.Equal(Ties(ids.OrderBy(id => names[id], StringComparer.Ordinal)), engine.Search(index, all, IndexSort.Name).Ids);
        Assert.Equal(Ties(ids.OrderByDescending(id => names[id], StringComparer.Ordinal)), engine.Search(index, all, IndexSort.Name, true).Ids);
        Assert.Equal(Ties(ids.OrderBy(id => index[id].Size)), engine.Search(index, all, IndexSort.Size).Ids);
        Assert.Equal(Ties(ids.OrderByDescending(id => index[id].ModifiedUtcTicks)), engine.Search(index, all, IndexSort.Modified, true).Ids);
        Assert.Equal(ids.OrderByDescending(id => paths[id], StringComparer.Ordinal).ThenBy(id => id), engine.Search(index, all, IndexSort.Path, true).Ids);
        Assert.Equal(Ties(ids.OrderBy(id => names[id].Length)), engine.Search(index, all).Ids);
        // Few hits take the packed-key path, many hits the counting partition.
        var few = ids.Where(id => names[id].Contains("KELVINRAPOR")).ToArray(); Assert.InRange(few.Length, 1, index.Count / 16);
        Assert.Equal(Ties(few.OrderByDescending(id => names[id].StartsWith("KELVINRAPOR")).ThenBy(id => names[id].Length)), engine.Search(index, IndexQueryParser.Parse("kelvinrapor")).Ids);
        Assert.Equal(Ties(few.OrderBy(id => names[id].StartsWith("KELVINRAPOR")).ThenByDescending(id => names[id].Length)), engine.Search(index, IndexQueryParser.Parse("kelvinrapor"), IndexSort.Relevance, true).Ids);
    }

    [Fact]
    public async Task Fast_scan_lists_exactly_what_the_background_scan_lists()
    {
        using var fixture = new IndexFixture();
        for (int i = 0; i < 30; i++)
        {
            string folder = Directory.CreateDirectory(Path.Combine(fixture.Root, $"klasör {i % 5}", $"İç-{i}")).FullName;
            for (int file = 0; file < i * 12; file++) File.WriteAllText(Path.Combine(folder, $"dosya ışık {file}.txt"), new string('x', file));
        }
        Directory.CreateDirectory(Path.Combine(fixture.Root, "boş"));
        async Task<string[]> Scan(bool fast)
        {
            var built = (await new FileIndexBuilder().BuildAsync(new() { Roots = [fixture.Root], Fast = fast }, new ActiveUser())).Index;
            return Live(built).Select(id => $"{built.GetPath(id)}|{built[id].Size}|{built[id].Flags}").Order(StringComparer.Ordinal).ToArray();
        }
        var expected = new DirectoryInfo(fixture.Root).EnumerateFileSystemInfos("*", SearchOption.AllDirectories).Select(x => $"{x.FullName}|{(x as FileInfo)?.Length ?? 0}").Order(StringComparer.Ordinal);
        var normal = await Scan(false);
        Assert.Equal(expected, normal.Select(x => x[..x.LastIndexOf('|')]).Order(StringComparer.Ordinal)); Assert.Equal(normal, await Scan(true));
    }

    private sealed class User : IUserStateProvider { internal volatile bool Paused; public bool ShouldPauseBackgroundWork => Paused; }

    [Fact]
    public async Task Thousands_of_changes_during_a_pause_are_applied_without_another_full_scan()
    {
        using var fixture = new IndexFixture(); var user = new User();
        await using var live = new LiveFileIndex(new() { Roots = [fixture.Root] }, userState: user); await live.StartAsync();
        user.Paused = true;
        // The old queue held 4096 paths and then rescanned the whole drive, which overflowed it again.
        for (int i = 0; i < 4500; i++) File.WriteAllText(Path.Combine(fixture.Root, $"yeni-{i}.txt"), "");
        user.Paused = false;
        Assert.True(await Eventually(() => live.Snapshot.SearchableCount == 4500)); Assert.Equal(1, live.Status.FullScans);
    }

    [Fact]
    public async Task Hidden_window_defers_orders_but_the_next_search_is_complete_and_sorted()
    {
        using var fixture = new IndexFixture();
        await using var live = new LiveFileIndex(new() { Roots = [fixture.Root] }, userState: new User()) { PreparesOrders = false }; await live.StartAsync();
        foreach (string name in new[] { "b.txt", "a.txt", "c.txt" }) File.WriteAllText(Path.Combine(fixture.Root, name), "");
        Assert.True(await Eventually(() => live.Snapshot.SearchableCount == 3)); var index = live.Snapshot;
        Assert.Equal(["a.txt", "b.txt", "c.txt"], new IndexSearchEngine().Search(index, IndexQueryParser.Parse(".txt"), IndexSort.Path).Ids.Select(id => index.GetName(id).ToString()));
    }

    private sealed class Immediate : IUiDispatcher { public void Post(Action action) => action(); }

    [Fact]
    public async Task Search_results_appear_even_when_the_index_changes_during_every_search()
    {
        // Each read returns a new snapshot, like a busy disk. Restarting would never publish anything.
        using var model = new NameSearchViewModel(() => NameViewModelTests.Snapshot(3), new NameViewModelTests.Actions(), new Immediate());
        model.Query = "file000001"; Assert.True(await Eventually(() => model.Results?.Count == 1));
    }

    [Fact]
    public async Task Index_changes_that_do_not_affect_the_rows_keep_the_list_and_real_changes_replace_it()
    {
        var first = NameViewModelTests.Snapshot(50); var current = first; int replaced = 0;
        using var model = new NameSearchViewModel(() => current, new NameViewModelTests.Actions(), new Immediate());
        model.Query = "file00001"; await model.SearchNowAsync(); var shown = model.Results; Assert.Equal(10, shown!.Count);
        model.Refreshed += () => replaced++;
        var edit = new IndexSnapshotBuilder(first); edit.Add(0, "ilgisiz.txt", 1, DateTime.UtcNow); current = edit.Build(); model.NotifyIndexChanged();
        Assert.True(await Eventually(() => model.Status.StartsWith("51 "))); Assert.Same(shown, model.Results); Assert.Equal(0, replaced);
        edit = new(current); edit.Add(0, "file000010-kopya.txt", 1, DateTime.UtcNow); current = edit.Build(); model.NotifyIndexChanged();
        Assert.True(await Eventually(() => model.Results!.Count == 11)); Assert.Equal(1, replaced);
        // A full scan renumbers entries: the same number and record can then belong to another file.
        NameSearchRow[] rows; var time = DateTime.UtcNow;
        var one = new IndexSnapshotBuilder(); one.AddRoot("C:\\", time); one.Add(0, "rapor-a.txt", 5, time); one.Add(0, "rapor-b.txt", 5, time);
        var two = new IndexSnapshotBuilder(); two.AddRoot("C:\\", time); two.Add(0, "rapor-b.txt", 5, time); two.Add(0, "rapor-a.txt", 5, time);
        current = one.Build(); model.Query = "rapor"; await model.SearchNowAsync(); var before = model.Results!; rows = [before[0]];
        current = two.Build(); model.NotifyIndexChanged();
        Assert.True(await Eventually(() => !ReferenceEquals(before, model.Results)));
        Assert.Equal(rows[0].Path, model.Results![Assert.Single(model.Results.PositionsOf(rows))].Path);
    }
    [Fact]
    public void Update_after_a_scan_extends_the_order_even_when_the_builder_was_created_first()
    {
        var first = NameViewModelTests.Snapshot(60_000);
        var edit = new IndexSnapshotBuilder(first); // the live index creates its builder before the order exists
        first.PrepareSearch();
        for (int round = 0; round < 3; round++)
        {
            edit.Add(0, $"yeni-{round}.txt", 1, DateTime.UtcNow); var next = edit.Build(); edit = new(next);
            var checks = new CountingState(); next.PrepareSearch(userState: checks);
            Assert.InRange(checks.Calls, 1, 400); // a full rebuild compares every entry and checks about a thousand times
        }
    }
    private sealed class CountingState : IUserStateProvider
    { internal int Calls; public bool ShouldPauseBackgroundWork { get { Interlocked.Increment(ref Calls); return false; } } }

    [Fact]
    public async Task Garbage_collection_does_not_leave_the_background_worker_at_normal_priority()
    {
        using var tree = new TempTree(); var state = new CollectingState();
        await using var live = new LiveFileIndex(new() { Roots = [tree.Root] }, userState: state);
        await live.StartAsync(); File.WriteAllText(Path.Combine(tree.Root, "yeni.txt"), "x");
        Assert.True(await Eventually(() => live.Status.UpdateBatches > 0));
        Assert.True(state.Collections > 0); Assert.NotEmpty(state.Levels);
        // -1 is the below-normal level of the fast first scan, -4 is background mode afterwards; 0 would be normal.
        Assert.All(state.Levels, level => Assert.True(level is -1 or -4, "level " + level)); Assert.Equal(-4, state.Levels.Last());
    }
    private sealed class CollectingState : IUserStateProvider
    {
        internal int Collections; internal readonly System.Collections.Concurrent.ConcurrentQueue<int> Levels = new();
        public bool ShouldPauseBackgroundWork
        {
            get
            {
                if (Thread.CurrentThread.Name != "DosyaAra canlı dizin") return false;
                int level = GetThreadPriority(GetCurrentThread()); Levels.Enqueue(level);
                if (level == -4 && Collections < 20) { GC.Collect(0); Collections++; }
                return false;
            }
        }
        [System.Runtime.InteropServices.DllImport("kernel32.dll")] private static extern IntPtr GetCurrentThread();
        [System.Runtime.InteropServices.DllImport("kernel32.dll")] private static extern int GetThreadPriority(IntPtr thread);
    }
    private static async Task<bool> Eventually(Func<bool> condition)
    {
        var clock = System.Diagnostics.Stopwatch.StartNew();
        while (!condition() && clock.Elapsed < TimeSpan.FromSeconds(8)) await Task.Delay(15);
        return condition();
    }
}
