using DosyaAra.App.Controls;
using DosyaAra.App.Services;
using DosyaAra.Core.Search;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
namespace DosyaAra.Tests;
public sealed class PresentationAndSettingsTests
{
    [Fact]
    public async Task Settings_junction_target_is_neither_read_nor_overwritten()
    {
        using var tree = new TempTree(); var target = Path.Combine(tree.Root, "target"); Directory.CreateDirectory(target);
        var file = Path.Combine(target, "settings.json"); File.WriteAllText(file, "{\"Width\":1666}");
        var junction = Path.Combine(tree.Root, "settings-link");
        var start = new ProcessStartInfo("cmd.exe") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var argument in new[] { "/c", "mklink", "/J", junction, target }) start.ArgumentList.Add(argument);
        using var process = Process.Start(start)!; await process.WaitForExitAsync(); Assert.Equal(0, process.ExitCode);
        try
        {
            var store = new SettingsStore(junction); Assert.Equal(1400, store.Load().Width); Assert.NotNull(store.Warning);
            Assert.Throws<IOException>(() => store.Save(new() { Width = 1800 })); Assert.Equal("{\"Width\":1666}", File.ReadAllText(file));
        }
        finally { Directory.Delete(junction); }
    }

    [Fact]
    public void Settings_directory_is_pinned_during_use_and_released_afterwards()
    {
        using var tree = new TempTree(); var directory = Path.Combine(tree.Root, "settings", "nested");
        using (var lease = SettingsStore.AcquireDirectory(directory, true))
        {
            Assert.NotNull(lease); Assert.Throws<IOException>(() => Directory.Move(directory, directory + "-moved"));
            using var writer = CreateFileW(directory, 0x40000000, 0x7, IntPtr.Zero, 3, 0x02200000, IntPtr.Zero);
            Assert.True(writer.IsInvalid, "The empty settings directory must reject reparse-data write handles.");
            new SettingsStore(directory).Save(new());
        }
        Directory.Move(directory, directory + "-moved"); Assert.True(File.Exists(Path.Combine(directory + "-moved", "settings.json")));
    }
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true, ExactSpelling = true)]
    private static extern SafeFileHandle CreateFileW(string path, uint access, uint share, IntPtr security, uint mode, uint flags, IntPtr template);
    [Fact]
    public void Long_line_preview_keeps_match_visible_and_preserves_offsets_without_changing_source()
    {
        var original = new string('x', 300000) + "needle" + new string('y', 1000);
        var snippet = HighlightSnippet.Create(original, [new(300000, 6)], 400);
        Assert.True(snippet.IsTrimmed); Assert.InRange(snippet.Text.Length, 1, 404);
        var span = Assert.Single(snippet.Spans); Assert.Equal("needle", snippet.Text.Substring(span.Start, span.Length));
        var zero = HighlightSnippet.Create("abc", [new(0, 0), new(3, 0)], 400); Assert.Equal(2, zero.Spans.Count);
    }
    [Fact]
    public void Settings_roundtrip_history_corrupt_json_and_failed_write_stay_in_own_fixture()
    {
        using var tree = new TempTree(); var store = new SettingsStore(Path.Combine(tree.Root, "settings"));
        var query = new SearchOptions { Roots = [tree.Root], ContentPattern = "İğne", NamePattern = "*.txt", UseRegex = true };
        store.Save(new() { Query = query, Width = 1234, Height = 777, Recent = Enumerable.Range(0, 20).Select(_ => new RecentSearch(query, DateTimeOffset.UtcNow)).ToArray() });
        var saved = store.Load(); Assert.Equal("İğne", saved.Query.ContentPattern); Assert.Equal(12, saved.Recent.Count); Assert.Equal(1234, saved.Width);
        File.WriteAllText(store.FilePath, "{broken"); Assert.Empty(store.Load().Query.Roots); Assert.NotNull(store.Warning);
        var blocked = tree.File("file-not-directory", "keep"); Assert.Throws<IOException>(() => new SettingsStore(blocked).Save(new())); Assert.Equal("keep", File.ReadAllText(blocked));
        var protectedFile = tree.File("hardlink-target.txt", "keep");
        File.Delete(store.FilePath);
        Assert.True(CreateHardLinkW(store.FilePath, protectedFile, IntPtr.Zero));
        Assert.Throws<IOException>(() => store.Save(new())); Assert.Equal("keep", File.ReadAllText(protectedFile));
    }
    [Fact]
    public void Shell_special_names_links_and_executables_are_rejected_without_launching_anything()
    {
        using var tree = new TempTree(); var ordinary = tree.File("note.txt", "keep");
        Assert.Equal(ordinary, WindowsFileActions.ValidatePath(ordinary, true));
        var executable = tree.File("test.exe", "not executable"); Assert.Throws<IOException>(() => WindowsFileActions.ValidatePath(executable, true));
        Assert.Throws<IOException>(() => WindowsFileActions.ShellPath(ordinary + "."));
        Assert.Throws<IOException>(() => WindowsFileActions.ShellPath(Path.Combine(tree.Root, "CON.txt")));
        Assert.Throws<IOException>(() => WindowsFileActions.ValidatePath(@"\\example.invalid\share\note.txt", true));
        Assert.Equal("keep", File.ReadAllText(ordinary)); Assert.Equal("not executable", File.ReadAllText(executable));
    }
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true, ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CreateHardLinkW(string path, string existing, IntPtr security);
}
