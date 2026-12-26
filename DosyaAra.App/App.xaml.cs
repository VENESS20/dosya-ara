using System.IO;
using System.Windows;
using DosyaAra.App.Services;
using DosyaAra.App.ViewModels;
using DosyaAra.Core.Index;

namespace DosyaAra.App;

public partial class App : Application
{
    private SingleInstanceGate? instance;
    private DesktopLifetime? lifetime;
    private WindowsDesktopIntegration? desktop;
    private LiveFileIndex? index;
    private NameSearchViewModel? names;
    private MainWindow? main;
    private WindowSettings settings = new();
    private readonly SemaphoreSlim configuration = new(1, 1);
    private bool exiting;
    private WindowState restoreState = WindowState.Normal;

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e); OrtakTema.Tema.Kur(this, vurguAcik: "#0B6FB5", vurguKoyu: "#5CBEFF"); ShutdownMode = ShutdownMode.OnExplicitShutdown;
        try
        {
            var dispatcher = new WpfUiDispatcher(Dispatcher);
            instance = new SingleInstanceGate(dispatcher, () => lifetime?.Show(), Environment.GetEnvironmentVariable("DOSYAARA_INSTANCE_NAME"), () => _ = ExitAsync());
            if (e.Args.Contains("--quit", StringComparer.Ordinal))
            {
                if (!instance.IsPrimary) instance.RequestExitPrimary();
                instance.Dispose(); instance = null; Shutdown(); return;
            }
            if (!instance.IsPrimary) { instance.ActivatePrimary(); instance.Dispose(); instance = null; Shutdown(); return; }
            var store = new SettingsStore(SettingsStore.DefaultDirectory); settings = store.Load();
            if (Environment.GetEnvironmentVariable("DOSYAARA_INDEX_ROOTS") is not null)
                settings = settings with { IndexRoots = IndexPreferences.DefaultRoots(), Query = settings.Query with { Roots = IndexPreferences.DefaultRoots(), ExplicitFiles = null } };
            main = new MainWindow { Settings = store, TrayModeEnabled = true }; MainWindow = main;
            main.ApplySettings(settings);
            restoreState = main.WindowState == WindowState.Minimized ? WindowState.Normal : main.WindowState;
            bool startInTray = e.Args.Contains("--tray", StringComparer.Ordinal);
            lifetime = new DesktopLifetime(ShowMainWindow, () => main.Hide(), () => main.StopForegroundWork(), initiallyVisible: !startInTray);
            main.StateChanged += (_, _) => { if (main.WindowState != WindowState.Minimized) restoreState = main.WindowState; };
            main.ReindexRequested += (_, _) => index?.RequestRescan();
            main.IndexSettingsApplied += async (_, changed) => await ApplyPreferencesAsync(changed);
            await ConfigureIndexAsync(settings, settings.DefaultNameMode, fastStart: !startInTray);
            if (exiting) return;
            desktop = new WindowsDesktopIntegration(main, lifetime, () => index?.RequestRescan(), () => _ = ExitAsync(),
                HotkeyGesture.TryParse(settings.Hotkey, out var gesture) ? gesture : HotkeyGesture.Default);
            main.SetDesktopWarning(desktop.HotkeyWarning ?? store.Warning);
            if (!startInTray) ShowMainWindow();
        }
        catch (Exception ex)
        {
            if (main is not null)
            {
                if (desktop is null) { main.TrayModeEnabled = false; ShutdownMode = ShutdownMode.OnMainWindowClose; }
                main.SetDesktopWarning("Başlatma tamamlanamadı: " + ex.Message); main.Show();
            }
            else { MessageBox.Show(ex.Message, "DosyaAra — başlatılamadı", MessageBoxButton.OK, MessageBoxImage.Information); Shutdown(1); }
        }
    }
    private void ShowMainWindow()
    {
        if (exiting || main is null) return;
        if (main.WindowState == WindowState.Minimized) main.WindowState = restoreState;
        main.Show(); main.Activate(); main.FocusSearchInput();
    }
    private async Task ConfigureIndexAsync(WindowSettings value, bool nameMode, bool fastStart = true)
    {
        await configuration.WaitAsync();
        try
        {
            if (exiting || main is null) return;
            names?.Dispose();
            if (index is not null) await index.DisposeAsync();
            var options = IndexPreferences.BuildOptions(value);
            var cache = new IndexSnapshotStore(Path.Combine(SettingsStore.DefaultDirectory, "index.bin"), IndexPreferences.CacheKey(options));
            index = new LiveFileIndex(options, cache, fastStart: fastStart);
            names = new NameSearchViewModel(index, new IndexFileActions(), new WpfUiDispatcher(Dispatcher));
            main.ConfigureNameMode(names, nameMode); names.Query = value.NameQuery;
            _ = ObserveIndexAsync(index);
        }
        finally { configuration.Release(); }
    }
    private async Task ObserveIndexAsync(LiveFileIndex owner)
    {
        try { await owner.StartAsync(); await owner.Completion; }
        catch (OperationCanceledException) { }
        catch (Exception ex) { if (!exiting && ReferenceEquals(owner, index)) main?.SetDesktopWarning("Dizin: " + ex.Message); }
    }
    private async Task ApplyPreferencesAsync(WindowSettings changed)
    {
        if (exiting || main is null) return;
        try
        {
            bool nameMode = main.IsNameMode;
            if (desktop is not null && HotkeyGesture.TryParse(changed.Hotkey, out var gesture) && !desktop.TrySetHotkey(gesture))
            {
                main.SetDesktopWarning(desktop.HotkeyWarning); changed = changed with { Hotkey = settings.Hotkey };
            }
            var executable = Environment.ProcessPath ?? Path.Combine(AppContext.BaseDirectory, "DosyaAra.App.exe");
            if (Path.GetFileNameWithoutExtension(executable).Equals("dotnet", StringComparison.OrdinalIgnoreCase)) executable = Path.Combine(AppContext.BaseDirectory, "DosyaAra.App.exe");
            new StartupRegistration(executable, startInTray: true).SetEnabled(changed.StartWithWindows);
            // Changing only the hotkey or startup choice must not throw the index away and scan every drive again.
            bool sameIndex = index is not null && IndexPreferences.CacheKey(IndexPreferences.BuildOptions(settings)) == IndexPreferences.CacheKey(IndexPreferences.BuildOptions(changed));
            settings = changed; main.SetPreferences(changed);
            if (!sameIndex) await ConfigureIndexAsync(changed, nameMode);
        }
        catch (Exception ex) { main.SetDesktopWarning("Ayar uygulanamadı: " + ex.Message); }
    }
    private async Task ExitAsync()
    {
        if (exiting) return; exiting = true; lifetime?.BeginExit();
        try
        {
            if (main is not null) { main.StopForegroundWork(); await main.Model.ActiveSearch; }
            names?.Dispose();
            await configuration.WaitAsync();
            try { if (index is not null) await index.DisposeAsync(); }
            finally { configuration.Release(); }
        }
        catch (Exception) { }
        finally { desktop?.Dispose(); desktop = null; main?.Close(); Shutdown(); }
    }
    protected override void OnSessionEnding(SessionEndingCancelEventArgs e)
    {
        exiting = true; lifetime?.BeginExit(); main?.StopForegroundWork(); base.OnSessionEnding(e);
    }
    protected override void OnExit(ExitEventArgs e)
    {
        desktop?.Dispose(); names?.Dispose(); instance?.Dispose(); base.OnExit(e);
    }
}
