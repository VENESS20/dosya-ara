using System.Windows;
using DosyaAra.App.Services;
namespace DosyaAra.App;
public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        var store = new SettingsStore(SettingsStore.DefaultDirectory);
        var settings = store.Load();
        var window = new MainWindow { Settings = store }; MainWindow = window;
        window.ApplySettings(settings); window.Show();
        if (store.Warning is not null) MessageBox.Show(window, store.Warning, "DosyaAra — ayarlar", MessageBoxButton.OK, MessageBoxImage.Information);
    }
}
