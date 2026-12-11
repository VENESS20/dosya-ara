using System.Windows.Controls;
using System.Windows.Threading;
using DosyaAra.App;
using DosyaAra.App.Services;
using DosyaAra.App.ViewModels;
using DosyaAra.Core.FileSystem;
using DosyaAra.Core.Index;

namespace DosyaAra.Tests.IndexV2;

[Collection("IndexV2")]
public sealed class NameIntegrationTests
{
    private sealed class NoActions : IFileActions
    {
        public void CopyPath(string path) { }
        public void OpenDefault(string path) { }
        public void ShowInExplorer(string path) { }
    }
    [Fact]
    public async Task Name_mode_switches_to_explicit_content_scope_and_settings_keep_v2_fields()
    {
        using var fixture = new IndexFixture();
        for (int i = 0; i < 5; i++) File.WriteAllText(Path.Combine(fixture.Root, $"file-{i}.txt"), "before\nneedle\nafter");
        var snapshot = (await new FileIndexBuilder().BuildAsync(new() { Roots = [fixture.Root] }, new ActiveUser())).Index;
        await StaTest.Run(async () =>
        {
            var actions = new NoActions(); var ui = new WpfUiDispatcher(Dispatcher.CurrentDispatcher);
            var model = new MainViewModel(new WindowsSearchFileSystem(), actions, ui);
            using var names = new NameSearchViewModel(() => snapshot, actions, ui);
            var settings = new SettingsStore(Path.Combine(fixture.Root, "settings"));
            var window = new MainWindow(model) { Settings = settings };
            try
            {
                string[]? copied = null, dragged = null;
                window.ConfigureNameMode(names, true, paths => copied = paths.ToArray(), paths => dragged = paths.ToArray());
                window.ApplySettings(new() { IndexRoots = [fixture.Root], IndexExclusions = [".git"], Hotkey = "Ctrl+Shift+K", StartWithWindows = true,
                    Query = new() { Roots = [fixture.Root] }, NameQuery = "txt" });
                names.IsVisible = true; await names.SearchNowAsync();
                Assert.Equal(5, names.Results!.Count);
                var selected = new[] { names.Results[0], names.Results[1] };
                names.CopyPaths(selected); names.RequestDrag(selected);
                Assert.Equal(selected.Select(r => r.Path), copied); Assert.Equal(copied, dragged);
                await names.RequestFileScopeAsync(selected);
                Assert.False(window.IsNameMode); Assert.Equal(2, model.ExplicitFiles!.Count);
                model.ContentPattern = "needle"; await model.SearchAsync(); await model.ActiveSearch;
                Assert.Equal(2, model.Results.Count);
                var saved = settings.Load();
                Assert.Equal(new[] { fixture.Root }, saved.IndexRoots); Assert.Equal(new[] { ".git" }, saved.IndexExclusions);
                Assert.Equal("Ctrl+Shift+K", saved.Hotkey); Assert.True(saved.StartWithWindows);
                Assert.Null(saved.Query.ExplicitFiles); Assert.Empty(saved.Recent);
                model.SetExplicitFiles(null); Assert.False(model.HasFileScope);
                window.StopForegroundWork(); Assert.False(names.IsVisible); Assert.Null(names.Results);
                Assert.False(((ProgressBar)window.FindName("ContentProgress")).IsIndeterminate);
            }
            finally { window.Close(); }
        });
    }

    [Fact]
    public void Legacy_json_defaults_are_backward_compatible_and_transient_file_lists_are_not_persisted()
    {
        using var fixture = new IndexFixture();
        File.WriteAllText(Path.Combine(fixture.Root, "settings.json"), "{\"Width\":1200,\"Query\":{\"Roots\":[]},\"Recent\":[]}");
        var store = new SettingsStore(fixture.Root); var loaded = store.Load();
        Assert.Null(store.Warning); Assert.True(loaded.DefaultNameMode); Assert.False(loaded.StartWithWindows); Assert.Null(loaded.IndexRoots);
        Assert.Equal("Ctrl+Alt+Space", loaded.Hotkey);
        store.Save(loaded with { IndexRoots = [fixture.Root, @"\\server\share", "relative"], IndexExclusions = [".git", "\\", "/"], Hotkey = "invalid", Query = loaded.Query with { ExplicitFiles = [Path.Combine(fixture.Root, "selected.txt")] } });
        var again = store.Load(); Assert.Equal(new[] { fixture.Root }, again.IndexRoots);
        Assert.Equal(new[] { ".git" }, again.IndexExclusions);
        Assert.Null(again.Query.ExplicitFiles); Assert.Equal("Ctrl+Alt+Space", again.Hotkey);
    }

    [Fact]
    public void Index_shell_validation_allows_real_directories_but_preserves_legacy_file_and_script_guards()
    {
        using var fixture = new IndexFixture();
        Assert.Equal(fixture.Root, WindowsFileActions.ValidateIndexPath(fixture.Root, true));
        Assert.Throws<IOException>(() => WindowsFileActions.ValidatePath(fixture.Root, true));
        string script = Path.Combine(fixture.Root, "script.ps1"); File.WriteAllText(script, "owned fixture");
        Assert.Throws<IOException>(() => WindowsFileActions.ValidateIndexPath(script, true));
        Assert.Equal(script, WindowsFileActions.ValidateIndexPath(script, false));
    }
}
