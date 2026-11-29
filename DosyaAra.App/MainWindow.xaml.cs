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
    public MainWindow() : this(null) { }
    public MainWindow(MainViewModel? model)
    {
        InitializeComponent();
        Model = model ?? new(new WindowsSearchFileSystem(), new WindowsFileActions(), new WpfUiDispatcher(Dispatcher));
        DataContext = Model; RecentList.ItemsSource = Recent;
        Model.FileAdded += (_, _) =>
        {
            if (waitingForFrame || Model.FirstDisplayedMilliseconds is not null) return;
            waitingForFrame = true; CompositionTarget.Rendering += FrameRendered;
        };
        Model.SearchCompleted += (_, options) =>
        {
            var key = JsonSerializer.Serialize(options);
            var existing = Recent.FirstOrDefault(item => JsonSerializer.Serialize(item.Options) == key);
            if (existing is not null) Recent.Remove(existing);
            Recent.Insert(0, new(options, DateTimeOffset.Now)); while (Recent.Count > 12) Recent.RemoveAt(Recent.Count - 1);
            SaveSettings();
        };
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
        foreach (var recent in settings.Recent) Recent.Add(recent);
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
            var saved = new WindowSettings { Query = query, Recent = Recent.ToArray(), Width = bounds.Width, Height = bounds.Height, Left = bounds.Left, Top = bounds.Top, Maximized = WindowState == WindowState.Maximized };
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
        new Window { Owner = this, Title = $"Atlanan girdiler ({Model.Issues.Count:N0})", Content = grid, Width = 950, Height = 500, WindowStartupLocation = WindowStartupLocation.CenterOwner }.ShowDialog();
    }
    private void WindowClosing(object? sender, CancelEventArgs e)
    {
        if (Model.IsSearching) { Model.Cancel(); e.Cancel = true; SettingsWarning.Text = "Arama durduruluyor; tamamlandıktan sonra pencereyi kapatabilirsiniz."; return; }
        CompositionTarget.Rendering -= FrameRendered; SaveSettings();
    }
    private void Run(Action action) { try { action(); } catch (Exception ex) { MessageBox.Show(this, ex.Message, "DosyaAra — işlem tamamlanamadı", MessageBoxButton.OK, MessageBoxImage.Information); } }
}
