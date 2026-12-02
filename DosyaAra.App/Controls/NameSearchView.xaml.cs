using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using DosyaAra.App.ViewModels;
using DosyaAra.Core.Index;

namespace DosyaAra.App.Controls;

public partial class NameSearchView : UserControl
{
    private Point dragOrigin;
    private bool dragging;
    public NameSearchViewModel? Model { get => DataContext as NameSearchViewModel; set => DataContext = value; }
    public NameSearchView()
    {
        InitializeComponent();
        foreach (var (label, value) in new[] { ("Alaka", IndexSort.Relevance), ("Ad", IndexSort.Name), ("Yol", IndexSort.Path), ("Boyut", IndexSort.Size), ("Tarih", IndexSort.Modified) })
            SortBox.Items.Add(new ComboBoxItem { Content = label, Tag = value });
    }
    public NameSearchView(NameSearchViewModel model) : this() => Model = model;
    private NameSearchRow[] Selected() => ResultList.SelectedItems.Cast<NameSearchRow>().ToArray();
    private void OpenClick(object sender, RoutedEventArgs e) { if (ResultList.SelectedItem is NameSearchRow row) Model?.Open(row); }
    private void ExplorerClick(object sender, RoutedEventArgs e) { if (ResultList.SelectedItem is NameSearchRow row) Model?.ShowInExplorer(row); }
    private void CopyClick(object sender, RoutedEventArgs e) => Model?.CopyPaths(Selected());
    private async void SelectedScopeClick(object sender, RoutedEventArgs e) { if (Model is { } model) await model.RequestFileScopeAsync(Selected()); }
    private async void AllScopeClick(object sender, RoutedEventArgs e) { if (Model is { } model) await model.RequestFileScopeAsync(); }
    private void ResultDoubleClick(object sender, MouseButtonEventArgs e)
    { if (ItemsControl.ContainerFromElement(ResultList, e.OriginalSource as DependencyObject) is ListViewItem) OpenClick(sender, e); }
    private void ResultKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        { if ((Keyboard.Modifiers & ModifierKeys.Control) != 0) ExplorerClick(sender, e); else OpenClick(sender, e); e.Handled = true; }
        else if (e.Key == Key.C && (Keyboard.Modifiers & ModifierKeys.Control) != 0) { CopyClick(sender, e); e.Handled = true; }
    }
    private void DragStart(object sender, MouseButtonEventArgs e)
    { dragOrigin = e.GetPosition(ResultList); dragging = ItemsControl.ContainerFromElement(ResultList, e.OriginalSource as DependencyObject) is ListViewItem; }
    private void DragMove(object sender, MouseEventArgs e)
    {
        if (!dragging || e.LeftButton != MouseButtonState.Pressed) return;
        var point = e.GetPosition(ResultList);
        if (Math.Abs(point.X - dragOrigin.X) < SystemParameters.MinimumHorizontalDragDistance && Math.Abs(point.Y - dragOrigin.Y) < SystemParameters.MinimumVerticalDragDistance) return;
        dragging = false; Model?.RequestDrag(Selected());
    }
}
