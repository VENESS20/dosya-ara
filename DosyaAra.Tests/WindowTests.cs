using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using DosyaAra.App;
using DosyaAra.App.Controls;
using DosyaAra.App.Services;
using DosyaAra.App.ViewModels;
namespace DosyaAra.Tests;
public sealed class WindowTests
{
    internal sealed class NoActions : IFileActions
    {
        public void ShowInExplorer(string path) => throw new InvalidOperationException();
        public void CopyPath(string path) => throw new InvalidOperationException();
        public void OpenDefault(string path) => throw new InvalidOperationException();
    }
    internal static FrameworkElement Draw(MainWindow window)
    {
        var content = (FrameworkElement)window.Content; content.Measure(new Size(1400, 900)); content.Arrange(new Rect(0, 0, 1400, 900)); content.UpdateLayout();
        var bitmap = new RenderTargetBitmap(1400, 900, 96, 96, PixelFormats.Pbgra32); bitmap.Render(content);
        return content;
    }
    [Fact]
    public Task Real_window_templates_search_tree_highlights_selection_history_and_settings_are_connected() => StaTest.Run(async () =>
    {
        using var tree = new TempTree(); var fs = new FakeFileSystem(); fs.File("note.txt", "before\nneedle NEEDLE\nafter");
        var model = new MainViewModel(fs, new NoActions(), new WpfUiDispatcher(Dispatcher.CurrentDispatcher)); model.AddRoot(fs.Root); model.ContentPattern = "needle";
        var store = new SettingsStore(Path.Combine(tree.Root, "settings"));
        var window = new MainWindow(model) { Settings = store };
        try
        {
            Draw(window); await model.SearchAsync(); Draw(window);
            var results = (TreeView)window.FindName("ResultTree");
            var item = Assert.IsType<TreeViewItem>(results.ItemContainerGenerator.ContainerFromIndex(0)); item.IsExpanded = true;
            Draw(window);
            var line = Assert.IsType<TreeViewItem>(item.ItemContainerGenerator.ContainerFromIndex(0)); line.IsSelected = true;
            Draw(window); Assert.Equal(2, model.PreviewLine!.LineNumber); Assert.Equal("before", model.PreviewBefore); Assert.Equal("after", model.PreviewAfter);
            Assert.True(window.RecordResultFrame()); Assert.NotNull(model.FirstDisplayedMilliseconds);
            Assert.Single(window.Recent); Assert.Equal("needle", store.Load().Query.ContentPattern);
            var highlight = new HighlightedText { ContentText = "needle NEEDLE", Spans = model.PreviewLine.Spans }; Assert.True(highlight.Inlines.Count >= 2);
            model.MinimumBytes = "invalid"; // closing must retain the last valid saved query
        }
        finally { window.Close(); }
        Assert.Equal("needle", store.Load().Query.ContentPattern);
    });
    [Fact]
    public Task Final_result_delivery_yields_to_ui_input_between_batches() => StaTest.Run(async () =>
    {
        var fs = new FakeFileSystem(); for (int i = 0; i < 5000; i++) fs.File($"f{i}.txt", "");
        var model = new MainViewModel(fs, new NoActions(), new DeferredDispatcher()); model.AddRoot(fs.Root);
        bool posted = false, inputWhileSearching = false;
        model.FileAdded += (_, _) =>
        {
            if (posted) return; posted = true;
            Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.Input, () => inputWhileSearching = model.IsSearching);
        };
        await model.SearchAsync();
        await Dispatcher.CurrentDispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
        Assert.Equal(5000, model.Results.Count); Assert.True(inputWhileSearching, "Final delivery must yield to UI input before completing.");
    });
    private sealed class DeferredDispatcher : IUiDispatcher { public void Post(Action action) { } }

    [Fact]
    public Task Twenty_thousand_name_results_remain_virtualized() => StaTest.Run(async () =>
    {
        var fs = new FakeFileSystem(); for (int i = 0; i < 20000; i++) fs.File($"file{i}.txt", "");
        var model = new MainViewModel(fs, new NoActions(), new WpfUiDispatcher(Dispatcher.CurrentDispatcher)); model.AddRoot(fs.Root);
        var window = new MainWindow(model);
        try
        {
            Draw(window); await model.SearchAsync(); Draw(window);
            var tree = (TreeView)window.FindName("ResultTree"); Assert.Equal(20000, model.Results.Count);
            Assert.NotNull(tree.ItemContainerGenerator.ContainerFromIndex(0)); Assert.Null(tree.ItemContainerGenerator.ContainerFromIndex(19999));
        }
        finally { window.Close(); }
    });
}
