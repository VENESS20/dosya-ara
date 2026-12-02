using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using DosyaAra.App.Controls;
using DosyaAra.App.Services;
using DosyaAra.App.ViewModels;

namespace DosyaAra.Tests.IndexV2;

[Collection("IndexV2")]
public sealed class NameWindowTests
{
    [Fact]
    public Task Hundred_thousand_rows_remain_virtualized_and_input_runs_during_search() => StaTest.Run(async () =>
    {
        var snapshot = NameViewModelTests.Snapshot(100_001);
        using var vm = new NameSearchViewModel(() => snapshot, new NameViewModelTests.Actions(), new WpfUiDispatcher(Dispatcher.CurrentDispatcher));
        var view = new NameSearchView(vm); var window = new Window { Width = 1200, Height = 700, Content = view, ShowInTaskbar = false };
        try
        {
            window.Show();
            var search = vm.SearchNowAsync(); bool inputRan = false, inputDuringSearch = false;
            await Dispatcher.CurrentDispatcher.InvokeAsync(() => { inputRan = true; inputDuringSearch = !search.IsCompleted; }, DispatcherPriority.Input);
            Assert.True(inputRan); Assert.True(inputDuringSearch); await search;
            window.UpdateLayout(); await Dispatcher.CurrentDispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
            var list = (ListView)view.FindName("ResultList");
            Assert.Equal(100_001, list.Items.Count); Assert.True(VirtualizingPanel.GetIsVirtualizing(list));
            Assert.NotNull(list.ItemContainerGenerator.ContainerFromIndex(0)); Assert.Null(list.ItemContainerGenerator.ContainerFromIndex(100_000));
            Assert.True(vm.Results!.CachedRowCount <= 1512);
            list.SelectedItems.Add(vm.Results[0]); list.SelectedItems.Add(vm.Results[1]);
            IReadOnlyList<string>? scope = null; vm.FileScopeRequested += (_, paths) => scope = paths;
            await vm.RequestFileScopeAsync(list.SelectedItems.Cast<NameSearchRow>()); Assert.Equal(2, scope!.Count);
        }
        finally { window.Close(); }
    });
    [Fact]
    public Task Lazy_pathological_visual_regex_rows_do_not_block_input() => StaTest.Run(async () =>
    {
        var builder = new DosyaAra.Core.Index.IndexSnapshotBuilder(); int root = builder.AddRoot(@"C:\fixture");
        for (int i = 0; i < 1000; i++) builder.Add(root, $"B{i:D4}", 0, DateTime.UtcNow);
        string longName = new string('a', 200) + "!";
        for (int i = 0; i < 3; i++) builder.Add(root, longName + i, 1, DateTime.UtcNow);
        var snapshot = builder.Build();
        using var vm = new NameSearchViewModel(() => snapshot, new NameViewModelTests.Actions(), new WpfUiDispatcher(Dispatcher.CurrentDispatcher));
        vm.Query = "regex:^|(a+)+$";
        vm.Sort = DosyaAra.Core.Index.IndexSort.Size; // long names sort after the 1000 short warmup rows
        await vm.SearchNowAsync(); Assert.Equal(1003, vm.Results!.Count);
        // Choose the three long rows directly; the initial 1000 names warm the visual regex cache.
        var lazyPositions = Enumerable.Range(0, vm.Results.Count).Where(i => i >= 1000).ToArray();
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var dispatcher = Dispatcher.CurrentDispatcher;
        var input = dispatcher.InvokeAsync(() => watch.ElapsedMilliseconds, DispatcherPriority.Input);
        foreach (int position in lazyPositions) _ = vm.Results[position].Spans;
        long inputDelay = await input;
        Assert.True(inputDelay < 100, $"Input waited {inputDelay} ms for lazy visual highlights.");
    });
}




