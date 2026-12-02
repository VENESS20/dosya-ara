using System.Collections;
using System.Collections.Concurrent;
using DosyaAra.App.Services;
using DosyaAra.App.ViewModels;
using DosyaAra.Core.Index;

namespace DosyaAra.Tests.IndexV2;

[Collection("IndexV2")]
public sealed class NameViewModelTests
{
    internal sealed class Actions : IFileActions
    {
        public string? Opened, Shown, Copied;
        public void OpenDefault(string path) => Opened = path;
        public void ShowInExplorer(string path) => Shown = path;
        public void CopyPath(string path) => Copied = path;
    }
    private sealed class Immediate : IUiDispatcher { public void Post(Action action) => action(); }
    private sealed class QueueUi : IUiDispatcher
    {
        public readonly ConcurrentQueue<Action> Queue = new();
        public void Post(Action action) => Queue.Enqueue(action);
        public void Pump() { while (Queue.TryDequeue(out var action)) action(); }
    }
    internal static CompactFileIndex Snapshot(int count)
    {
        var builder = new IndexSnapshotBuilder(); int root = builder.AddRoot(@"C:\fixture");
        for (int i = 0; i < count; i++) builder.Add(root, $"file{i:D6}.txt", i, DateTime.UtcNow);
        return builder.Build();
    }
    [Fact]
    public async Task Status_notifications_without_snapshot_changes_preserve_current_results()
    {
        var snapshot = Snapshot(100); using var vm = new NameSearchViewModel(() => snapshot, new Actions(), new Immediate());
        await vm.SearchNowAsync(); var results = vm.Results; Assert.NotNull(results);
        for (int i = 0; i < 8; i++) vm.NotifyIndexChanged();
        await Task.Delay(400); Assert.Same(results, vm.Results);
    }

    [Fact]
    public async Task Large_results_are_complete_and_row_cache_is_bounded()
    {
        var snapshot = Snapshot(100_001); using var vm = new NameSearchViewModel(() => snapshot, new Actions(), new Immediate());
        await vm.SearchNowAsync(); Assert.Equal(100_001, vm.Results!.Count); Assert.Equal(1000, vm.Results.CachedRowCount);
        for (int i = 1000; i < 3000; i++) Assert.NotNull(vm.Results[i].Name);
        Assert.Equal(1512, vm.Results.CachedRowCount);
        Assert.NotNull(vm.Results[100_000]);
    }
    [Fact]
    public async Task Hidden_query_and_index_updates_do_no_search_work_then_resume_latest_query()
    {
        int reads = 0; var snapshot = Snapshot(3);
        using var vm = new NameSearchViewModel(() => { Interlocked.Increment(ref reads); return snapshot; }, new Actions(), new Immediate());
        vm.IsVisible = false; vm.Query = "file000002"; vm.NotifyIndexChanged(); await vm.SearchNowAsync(); await Task.Delay(150);
        Assert.Equal(0, reads); vm.IsVisible = true; await vm.SearchNowAsync(); Assert.Single(vm.Results!); Assert.Equal("file000002.txt", vm.Results![0].Name);
    }
    [Fact]
    public async Task Parse_errors_are_explained_and_actions_use_row_paths()
    {
        var snapshot = Snapshot(2); var actions = new Actions(); using var vm = new NameSearchViewModel(() => snapshot, actions, new Immediate());
        vm.Query = "regex:["; await vm.SearchNowAsync(); Assert.NotEmpty(vm.Error!); Assert.Null(vm.Results);
        vm.Query = "file000001"; await vm.SearchNowAsync(); var row = Assert.Single(vm.Results!);
        vm.Open(row); vm.ShowInExplorer(row); vm.CopyPaths([row]); Assert.Equal(row.Path, actions.Opened); Assert.Equal(row.Path, actions.Shown); Assert.Equal(row.Path, actions.Copied);
    }
    [Fact]
    public async Task Scope_limit_rejects_whole_set_without_truncating_and_preserves_selected_files()
    {
        var snapshot = Snapshot(50_001); using var vm = new NameSearchViewModel(() => snapshot, new Actions(), new Immediate());
        IReadOnlyList<string>? scope = null; vm.FileScopeRequested += (_, paths) => scope = paths;
        await vm.SearchNowAsync(); await vm.RequestFileScopeAsync(); Assert.Null(scope); Assert.Contains("50.000", vm.Status);
        vm.NotifyIndexChanged(); await Task.Delay(150); Assert.Contains("50.000", vm.Status);
        await vm.RequestFileScopeAsync([vm.Results![0], vm.Results[1]]); Assert.Equal(2, scope!.Count);
    }
    [Fact]
    public async Task Older_query_publication_never_replaces_latest_and_dispatcher_owns_publication()
    {
        var snapshot = Snapshot(100); var ui = new QueueUi(); using var vm = new NameSearchViewModel(() => snapshot, new Actions(), ui);
        vm.Query = "file000001"; var first = vm.SearchNowAsync();
        await WaitQueued(ui); Assert.Null(vm.Results);
        vm.Query = "file000002"; var second = vm.SearchNowAsync();
        while (!first.IsCompleted || !second.IsCompleted) { ui.Pump(); await Task.Delay(5); }
        await Task.WhenAll(first, second); Assert.Equal("file000002.txt", Assert.Single(vm.Results!).Name);
    }
    [Fact]
    public async Task Replaced_snapshot_discards_already_computed_results()
    {
        var snapshot = Snapshot(1); var replacement = Snapshot(2); var ui = new QueueUi();
        using var vm = new NameSearchViewModel(() => snapshot, new Actions(), ui);
        var first = vm.SearchNowAsync(); await WaitQueued(ui); snapshot = replacement; ui.Pump(); await first;
        var latest = vm.SearchNowAsync(); while (!latest.IsCompleted) { ui.Pump(); await Task.Delay(5); }
        await latest; Assert.Equal(2, vm.Results!.Count);
    }
    [Fact]
    public async Task Hiding_releases_results_and_index_notifications_are_coalesced_without_hidden_posts()
    {
        var snapshot = Snapshot(100); var ui = new QueueUi();
        using var vm = new NameSearchViewModel(() => snapshot, new Actions(), ui);
        vm.Query = "file";
        var search = vm.SearchNowAsync();
        while (!search.IsCompleted) { ui.Pump(); await Task.Delay(5); }
        await search; Assert.NotNull(vm.Results);
        vm.IsVisible = false; Assert.Null(vm.Results); Assert.Equal("file", vm.Query);
        for (int i = 0; i < 100; i++) vm.NotifyIndexChanged();
        Assert.Empty(ui.Queue);
        vm.IsVisible = true;
        for (int i = 0; i < 100; i++) vm.NotifyIndexChanged();
        Assert.Single(ui.Queue);
        vm.IsVisible = false; ui.Pump(); Assert.Empty(ui.Queue); Assert.Null(vm.Results);
        vm.Dispose(); vm.NotifyIndexChanged(); Assert.Empty(ui.Queue);
    }
    [Fact]
    public async Task Result_position_is_constant_time_for_own_rows_and_rejects_old_collection_rows()
    {
        var snapshot = Snapshot(100_001); using var vm = new NameSearchViewModel(() => snapshot, new Actions(), new Immediate());
        await vm.SearchNowAsync();
        var first = vm.Results!; var last = first[100_000];
        Assert.Equal(100_000, ((IList)first).IndexOf(last)); Assert.True(((IList)first).Contains(last));
        for (int i = 1000; i < 2000; i++) _ = first[i]; // evict last from bounded cache
        Assert.Equal(100_000, ((IList)first).IndexOf(last));
        vm.Query = "file100000"; await vm.SearchNowAsync();
        Assert.Equal(-1, ((IList)vm.Results!).IndexOf(last));
        Assert.Equal(0, ((IList)vm.Results!).IndexOf(vm.Results![0]));
    }
    [Fact]
    public void Visual_regex_does_not_enumerate_past_fast_zero_width_first_match()
    {
        string name = new string('a', 200) + "!";
        var query = IndexQueryParser.Parse("regex:^|(a+)+$", regexTimeout: TimeSpan.FromMilliseconds(500));
        IndexQueryHighlighter.GetSpans("B", query); // warm the bounded visual clone
        var watch = System.Diagnostics.Stopwatch.StartNew();
        for (int i = 0; i < 3; i++) Assert.Empty(IndexQueryHighlighter.GetSpans(name, query));
        Assert.True(watch.ElapsedMilliseconds < 100, $"Visual regex took {watch.ElapsedMilliseconds} ms.");
    }
    [Fact]
    public async Task Repeated_completion_and_new_query_publications_keep_latest_owner_cancellable()
    {
        var snapshot = Snapshot(100); var ui = new QueueUi(); using var vm = new NameSearchViewModel(() => snapshot, new Actions(), ui);
        for (int i = 0; i < 30; i++)
        {
            vm.Query = $"file{i:D6}"; var old = vm.SearchNowAsync(); await WaitQueued(ui);
            ui.Pump(); // old completion can race the newer owner assignment
            vm.Query = "file000099"; var latest = vm.SearchNowAsync();
            vm.IsVisible = false;
            while (!old.IsCompleted || !latest.IsCompleted) { ui.Pump(); await Task.Delay(1); }
            await Task.WhenAll(old, latest); Assert.Null(vm.Results);
            vm.IsVisible = true;
        }
        vm.IsVisible = false;
    }
    private static async Task WaitQueued(QueueUi ui)
    { for (int i = 0; i < 1000 && ui.Queue.IsEmpty; i++) await Task.Delay(5); Assert.False(ui.Queue.IsEmpty); }
    [Theory]
    [InlineData("ışık", "IŞIK.txt", 0, 4)]
    [InlineData("\"iki kelime\"", "iki kelime.txt", 0, 10)]
    [InlineData("*.txt", "abc.txt", 0, 7)]
    [InlineData("ext:txt", "abc.txt", 4, 3)]
    [InlineData("regex:abc", "abc.txt", 0, 3)]
    public void Positive_query_spans_follow_parser(string query, string name, int start, int length)
    {
        var span = Assert.Single(IndexQueryHighlighter.GetSpans(name, IndexQueryParser.Parse(query))); Assert.Equal(start, span.Start); Assert.Equal(length, span.Length);
        Assert.Empty(IndexQueryHighlighter.GetSpans(name, IndexQueryParser.Parse("!absent yol:fixture")));
    }
}


