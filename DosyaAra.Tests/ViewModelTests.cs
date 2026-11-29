using DosyaAra.App.Services;
using DosyaAra.App.ViewModels;

namespace DosyaAra.Tests;
public sealed class ViewModelTests
{
    private sealed class Ui : IUiDispatcher
    {
        private readonly System.Collections.Concurrent.ConcurrentQueue<Action> queue = new();
        public void Post(Action action) => queue.Enqueue(action);
        public void Pump() { while (queue.TryDequeue(out var action)) action(); }
    }
    private sealed class Actions : IFileActions
    {
        public string? Shown, Copied, Opened;
        public void ShowInExplorer(string path) => Shown = path;
        public void CopyPath(string path) => Copied = path;
        public void OpenDefault(string path) => Opened = path;
    }
    [Fact]
    public async Task All_filters_results_preview_and_readonly_actions_are_wired()
    {
        var fs = new FakeFileSystem(); var path = fs.File("a.txt", "before\nneedle\nafter"); var ui = new Ui(); var actions = new Actions();
        var vm = new MainViewModel(fs, actions, ui); vm.AddRoot(fs.Root); vm.AddRoot(fs.Root);
        vm.ContentPattern = "needle"; vm.NamePattern = "*.txt"; vm.Extensions = "txt; .cs"; vm.MinimumBytes = "1"; vm.MaximumBytes = "100";
        Assert.Single(vm.Roots); var options = vm.BuildOptions(); Assert.Equal(new[] { "txt", ".cs" }, options.Extensions); Assert.Equal(100, options.MaximumBytes);
        await vm.SearchAsync(); ui.Pump(); Assert.False(vm.IsSearching); Assert.True(vm.Progress.IsFinal); Assert.Empty(vm.Issues);
        var file = Assert.Single(vm.Results); vm.Select(Assert.Single(file.Children)); Assert.Equal(2, vm.PreviewLine!.LineNumber);
        Assert.Equal("before", vm.PreviewLine.Before); Assert.Equal(path, vm.PreviewPath);
        vm.ShowSelected(); vm.CopySelected(); vm.OpenSelected(); Assert.Equal(path, actions.Shown); Assert.Equal(path, actions.Copied); Assert.Equal(path, actions.Opened);
    }
    [Fact]
    public async Task Invalid_input_preserves_previous_results_and_late_progress_cannot_replace_final_state()
    {
        var fs = new FakeFileSystem(); fs.File("a", "needle"); var ui = new Ui(); var vm = new MainViewModel(fs, new Actions(), ui);
        vm.AddRoot(fs.Root); vm.ContentPattern = "needle"; await vm.SearchAsync(); var first = vm.Results[0]; ui.Pump();
        Assert.Contains("tamamlandı", vm.Status, StringComparison.OrdinalIgnoreCase);
        vm.MinimumBytes = "not a number"; await vm.SearchAsync(); Assert.Same(first, Assert.Single(vm.Results)); Assert.Contains("boyut", vm.Status, StringComparison.OrdinalIgnoreCase);
        vm.MinimumBytes = ""; vm.UseRegex = true; vm.ContentPattern = "["; await vm.SearchAsync(); Assert.Same(first, Assert.Single(vm.Results)); Assert.False(vm.IsSearching);
    }
    [Fact]
    public async Task Live_results_can_be_pumped_before_search_ends_and_cancel_keeps_partial_counts()
    {
        var fs = new FakeFileSystem(); for (int i = 0; i < 100; i++) fs.File($"f{i}", "needle");
        fs.BeforeOpen = (_, token) => { token.WaitHandle.WaitOne(20); token.ThrowIfCancellationRequested(); };
        var ui = new Ui(); var vm = new MainViewModel(fs, new Actions(), ui); vm.AddRoot(fs.Root); vm.ContentPattern = "needle";
        var task = vm.SearchAsync();
        for (int i = 0; i < 100 && vm.Results.Count == 0; i++) { await Task.Delay(10); ui.Pump(); }
        Assert.True(vm.IsSearching); Assert.NotEmpty(vm.Results); vm.Select(vm.Results[0]); var selected = vm.Selected;
        vm.Cancel(); await task; ui.Pump(); Assert.Equal(vm.Results.Count, vm.Progress.FilesMatched); Assert.Same(selected, vm.Selected); Assert.Contains("İptal", vm.Status);
    }
}
