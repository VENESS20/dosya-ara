using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Media3D;
using DosyaAra.App.Services;
using DosyaAra.App.ViewModels;
using DosyaAra.Core.FileSystem;
using Microsoft.Win32;
namespace DosyaAra.App;
public partial class MainWindow : Window
{
    public MainViewModel Model { get; }
    public SettingsStore? Settings { get; set; }
    public ObservableCollection<RecentSearch> Recent { get; } = [];
    private WindowSettings initial = new();
    private bool waitingForFrame;
    private bool foregroundSuspended;
    public NameSearchViewModel? NameModel { get; private set; }
    public bool TrayModeEnabled { get; set; }
    public bool IsNameMode => NameModel is not null && NameModeButton.IsChecked == true;
    public event EventHandler? ReindexRequested;
    public event EventHandler<WindowSettings>? IndexSettingsApplied;
    private Action<IReadOnlyList<string>>? copyNamePaths, dragNamePaths;
    public MainWindow() : this(null) { }
    public MainWindow(MainViewModel? model)
    {
        InitializeComponent(); OrtakTema.Tema.EkranaSigdir(this);
        Model = model ?? new(new WindowsSearchFileSystem(), new WindowsFileActions(), new WpfUiDispatcher(Dispatcher));
        DataContext = Model; RecentList.ItemsSource = Recent;
        Model.FileAdded += (_, _) =>
        {
            if (TrayModeEnabled && !IsVisible) return;
            if (waitingForFrame || Model.FirstDisplayedMilliseconds is not null) return;
            waitingForFrame = true; CompositionTarget.Rendering += FrameRendered;
        };
        Model.SearchCompleted += (_, options) =>
        {
            if (options.ExplicitFiles is not null) { SaveSettings(); return; }
            var key = JsonSerializer.Serialize(options);
            var existing = Recent.FirstOrDefault(item => JsonSerializer.Serialize(item.Options) == key);
            if (existing is not null) Recent.Remove(existing);
            Recent.Insert(0, new(options, DateTimeOffset.Now)); while (Recent.Count > 12) Recent.RemoveAt(Recent.Count - 1);
            SaveSettings();
        };
        IsVisibleChanged += (_, _) => { if (IsVisible) foregroundSuspended = false; UpdateForegroundActivity(); };
        StateChanged += (_, _) => UpdateForegroundActivity();
        Model.PropertyChanged += (_, e) => { if (e.PropertyName is nameof(MainViewModel.IsSearching) or "") UpdateForegroundActivity(); if (e.PropertyName is nameof(MainViewModel.ResultSummary) or "") UpdateRadar(); };
    }
    public void ConfigureNameMode(NameSearchViewModel names, bool defaultNameMode = true,
        Action<IReadOnlyList<string>>? copyPaths = null, Action<IReadOnlyList<string>>? dragPaths = null)
    {
        NameModel = names; NameModeView.Model = names; ModeBar.Visibility = Visibility.Visible;
        copyNamePaths = copyPaths ?? (paths => Clipboard.SetText(string.Join(Environment.NewLine, ValidateNamePaths(paths))));
        dragNamePaths = dragPaths ?? (paths => DragDrop.DoDragDrop(NameModeView, new DataObject(DataFormats.FileDrop, ValidateNamePaths(paths)), DragDropEffects.Copy));
        names.FileScopeRequested += (_, paths) => Run(() => { Model.SetExplicitFiles(paths); SelectNameMode(false); ContentInput.Focus(); });
        names.ClipboardRequested += (_, paths) => Run(() => copyNamePaths(paths));
        names.DragRequested += (_, paths) => Run(() => dragNamePaths(paths));
        names.PropertyChanged += (_, e) => { if (ReferenceEquals(names, NameModel) && e.PropertyName is nameof(NameSearchViewModel.IsIndexing) or nameof(NameSearchViewModel.Results) or "" or null) UpdateRadar(); };
        SelectNameMode(defaultNameMode);
    }
    private static string[] ValidateNamePaths(IReadOnlyList<string> paths)
        => paths.Select(path => WindowsFileActions.ValidateIndexPath(path, false)).ToArray();
    public void SelectNameMode(bool names)
    {
        if (NameModel is null) return;
        NameModeButton.IsChecked = names; ContentModeButton.IsChecked = !names; ApplyMode(names);
    }
    private void ModeChanged(object sender, RoutedEventArgs e) { if (NameModel is not null) ApplyMode(NameModeButton.IsChecked == true); }
    private void ApplyMode(bool names)
    {
        NameModeView.Visibility = names ? Visibility.Visible : Visibility.Collapsed;
        ContentModePanel.Visibility = names ? Visibility.Collapsed : Visibility.Visible;
        LegacyStatusBar.Visibility = names ? Visibility.Collapsed : Visibility.Visible;
        UpdateForegroundActivity();
    }
    public void StopForegroundWork()
    {
        foregroundSuspended = true;
        Model.Cancel(); if (NameModel is not null) NameModel.IsVisible = false;
        CompositionTarget.Rendering -= FrameRendered; waitingForFrame = false;
        ContentProgress.IsIndeterminate = false; SearchRadar.Calisiyor = false;
    }
    private void UpdateForegroundActivity()
    {
        if (NameModel is null) return; // preserve legacy constructor/test behavior
        bool foreground = !foregroundSuspended && IsVisible && WindowState != WindowState.Minimized;
        NameModel.IsVisible = foreground && NameModeButton.IsChecked == true;
        ContentProgress.IsIndeterminate = foreground && ContentModeButton.IsChecked == true && Model.IsSearching;
        UpdateRadar();
        if (!foreground) { CompositionTarget.Rendering -= FrameRendered; waitingForFrame = false; }
    }
    private void UpdateRadar()
    {
        if (NameModel is null) return;
        bool foreground = !foregroundSuspended && IsVisible && WindowState != WindowState.Minimized;
        SearchRadar.Calisiyor = foreground && (NameModeButton.IsChecked == true ? NameModel.IsIndexing : Model.IsSearching);
        SearchRadar.Bulunan = NameModeButton.IsChecked == true ? NameModel.Query.Length == 0 ? 0 : NameModel.Results?.Count ?? 0 : Model.Results.Count;
    }
    public void SetDesktopWarning(string? warning) => DesktopWarning.Text = warning ?? "";
    public void SetPreferences(WindowSettings preferences) { initial = preferences; SaveSettings(); }
    public void FocusSearchInput()
    {
        if (IsNameMode) (NameModeView.FindName("QueryBox") as Control)?.Focus(); else ContentInput.Focus();
    }
    private void ReindexClick(object sender, RoutedEventArgs e) => ReindexRequested?.Invoke(this, EventArgs.Empty);
    private void ClearFileScope(object sender, RoutedEventArgs e) => Run(() => Model.SetExplicitFiles(null));
    private void IndexSettingsClick(object sender, RoutedEventArgs e)
    {
        var dialog = new Controls.IndexSettingsWindow(initial) { Owner = this };
        if (dialog.ShowDialog() != true || dialog.Result is not { } changed) return;
        initial = changed; SaveSettings(); IndexSettingsApplied?.Invoke(this, initial);
    }
    private void FrameRendered(object? sender, EventArgs e) => RecordResultFrame();
    internal bool RecordResultFrame()
    {
        if (Model.Results.Count == 0 || ResultTree.ItemContainerGenerator.ContainerFromIndex(0) is null) return false;
        Model.RecordDisplayedFrame(); waitingForFrame = false; CompositionTarget.Rendering -= FrameRendered; return true;
    }
    public void ApplySettings(WindowSettings settings)
    {
        initial = settings; Model.Restore(settings.Query);
        if (NameModel is not null) { NameModel.Query = settings.NameQuery; SelectNameMode(settings.DefaultNameMode); }
        Recent.Clear(); foreach (var recent in settings.Recent) Recent.Add(recent);
        var area = SystemParameters.WorkArea;
        Width = Math.Max(MinWidth, Math.Min(settings.Width, area.Width)); Height = Math.Max(MinHeight, Math.Min(settings.Height, area.Height));
        if (settings.Left is { } left && settings.Top is { } top && new Rect(left, top, Width, Height).IntersectsWith(new Rect(SystemParameters.VirtualScreenLeft, SystemParameters.VirtualScreenTop, SystemParameters.VirtualScreenWidth, SystemParameters.VirtualScreenHeight))) { Left = left; Top = top; }
        else WindowStartupLocation = WindowStartupLocation.CenterScreen;
        if (settings.Maximized) WindowState = WindowState.Maximized;
    }
    private void SaveSettings()
    {
        if (Settings is null) return;
        try
        {
            Core.Search.SearchOptions query;
            try { query = Model.BuildOptions(); } catch (ArgumentException) { query = initial.Query; }
            var bounds = WindowState == WindowState.Normal ? new Rect(Left, Top, Width, Height) : RestoreBounds;
            var saved = initial with { Query = query, Recent = Recent.ToArray(), Width = bounds.Width, Height = bounds.Height, Left = bounds.Left, Top = bounds.Top, Maximized = WindowState == WindowState.Maximized, NameQuery = NameModel?.Query ?? initial.NameQuery };
            Settings.Save(saved); initial = saved;
            SettingsWarning.Text = "";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException) { SettingsWarning.Text = "Ayarlar kaydedilemedi: " + ex.Message; }
    }
    private void AddRoot(object sender, RoutedEventArgs e) => Run(() => { Model.AddRoot(RootInput.Text); RootInput.Clear(); });
    private void PickRoot(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog { Title = "Aranacak klasörü ekleyin" };
        if (dialog.ShowDialog(this) == true) Run(() => Model.AddRoot(dialog.FolderName));
    }
    private void RemoveRoot(object sender, RoutedEventArgs e) { if (RootsList.SelectedItem is string path && !Model.IsSearching) Model.Roots.Remove(path); }
    private async void SearchClick(object sender, RoutedEventArgs e) => await Model.SearchAsync();
    private void CancelClick(object sender, RoutedEventArgs e) => Model.Cancel();
    private void ResultSelected(object sender, RoutedPropertyChangedEventArgs<object> e) => Model.Select(e.NewValue as IResultNode);
    private void ResultRightClick(object sender, MouseButtonEventArgs e)
    {
        var element = e.OriginalSource as DependencyObject;
        while (element is not null && element is not TreeViewItem) element = element is Visual or Visual3D ? VisualTreeHelper.GetParent(element) : LogicalTreeHelper.GetParent(element);
        if (element is TreeViewItem item) { item.IsSelected = true; Model.Select(item.DataContext as IResultNode); }
        else e.Handled = true;
    }
    private void RecentSelected(object sender, SelectionChangedEventArgs e)
    {
        if (Model is null || Model.IsSearching || RecentList.SelectedItem is not RecentSearch recent) return;
        Model.Restore(recent.Options); RecentList.SelectedIndex = -1;
    }
    private void ShowExplorer(object sender, RoutedEventArgs e) => Run(Model.ShowSelected);
    private void CopyPath(object sender, RoutedEventArgs e) => Run(Model.CopySelected);
    private void OpenDefault(object sender, RoutedEventArgs e) => Run(Model.OpenSelected);
    private void ShowIssues(object sender, RoutedEventArgs e)
    {
        var grid = new DataGrid { ItemsSource = Model.Issues, IsReadOnly = true, AutoGenerateColumns = false, CanUserAddRows = false };
        grid.Columns.Add(new DataGridTextColumn { Header = "Yol", Binding = new System.Windows.Data.Binding("Path"), Width = new DataGridLength(1, DataGridLengthUnitType.Star) });
        grid.Columns.Add(new DataGridTextColumn { Header = "Tür", Binding = new System.Windows.Data.Binding("Kind"), Width = 110 });
        grid.Columns.Add(new DataGridTextColumn { Header = "Açıklama", Binding = new System.Windows.Data.Binding("Message"), Width = new DataGridLength(1, DataGridLengthUnitType.Star) });
        var window = new Window { Owner = this, Title = $"Atlanan girdiler ({Model.Issues.Count:N0})", Content = grid, Width = 950, Height = 500, WindowStartupLocation = WindowStartupLocation.CenterOwner };
        window.SetResourceReference(StyleProperty, "T.Pencere"); window.ShowDialog();
    }
    private void WindowClosing(object? sender, CancelEventArgs e)
    {
        if (TrayModeEnabled) { CompositionTarget.Rendering -= FrameRendered; waitingForFrame = false; SaveSettings(); return; }
        if (Model.IsSearching) { Model.Cancel(); e.Cancel = true; SettingsWarning.Text = "Arama durduruluyor; tamamlandıktan sonra pencereyi kapatabilirsiniz."; return; }
        CompositionTarget.Rendering -= FrameRendered; SaveSettings();
    }
    private void Run(Action action) { try { action(); } catch (Exception ex) { MessageBox.Show(this, ex.Message, "DosyaAra — işlem tamamlanamadı", MessageBoxButton.OK, MessageBoxImage.Information); } }
}
