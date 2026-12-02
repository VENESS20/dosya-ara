using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using DosyaAra.App;
using DosyaAra.App.Services;
using DosyaAra.App.ViewModels;
using DosyaAra.Core.FileSystem;
using DosyaAra.Core.Index;

namespace DosyaAra.Tests.IndexV2;

[Collection("IndexV2")]
public sealed class NameRenderTests
{
    [Fact]
    public Task Render_name_mode_artifact_without_reading_user_files() => StaTest.Run(async () =>
    {
        var builder = new IndexSnapshotBuilder(); int root = builder.AddRoot(@"C:\Örnek Belgeler", DateTime.UtcNow);
        for (int i = 0; i < 100_000; i++) builder.Add(root, $"rapor-2026-{i:000000}.txt", 1024L * (i % 150), DateTime.UtcNow.AddDays(-(i % 30)));
        var snapshot = builder.Build(); var ui = new WpfUiDispatcher(Dispatcher.CurrentDispatcher);
        var model = new MainViewModel(new WindowsSearchFileSystem(), new WindowTests.NoActions(), ui);
        using var names = new NameSearchViewModel(() => snapshot, new WindowTests.NoActions(), ui);
        var window = new MainWindow(model);
        try
        {
            window.ConfigureNameMode(names, true, _ => { }, _ => { }); names.IsVisible = true; names.Query = "rapor ext:txt";
            await names.SearchNowAsync(); Assert.Equal(100_000, names.Results!.Count);
            var content = WindowTests.Draw(window);
            var bitmap = new RenderTargetBitmap(1400, 900, 96, 96, PixelFormats.Pbgra32); bitmap.Render(content);
            string project = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", ".."));
            if (!File.Exists(Path.Combine(project, "docs", "SPEC-V2.md"))) throw new InvalidOperationException("Proje kökü doğrulanamadı.");
            string artifact = Path.Combine(project, "work", "v2-name-preview.png");
            using var output = File.Create(artifact); var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(bitmap)); encoder.Save(output);
            Assert.True(names.Results.CachedRowCount <= 1512);
        }
        finally { window.Close(); }
    });
}
