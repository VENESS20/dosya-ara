using System.IO;
using System.Windows;
using System.Windows.Controls;
using DosyaAra.App.Services;
using Microsoft.Win32;

namespace DosyaAra.App.Controls;

/// <summary>Explicit preferences editing; changing startup is applied by the owning application.</summary>
public sealed class IndexSettingsWindow : Window
{
    private readonly TextBox roots = new() { AcceptsReturn = true, Height = 140, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
    private readonly TextBox excludes = new(), hotkey = new();
    private readonly CheckBox nameMode = new() { Content = "Açılışta Ad (anlık) modu" }, startup = new() { Content = "Windows ile başlat" };
    private readonly TextBlock error = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 10, 0, 0) };
    private readonly WindowSettings initial;
    public WindowSettings? Result { get; private set; }
    public IndexSettingsWindow(WindowSettings settings)
    {
        SetResourceReference(StyleProperty, "T.Pencere"); error.SetResourceReference(TextBlock.ForegroundProperty, "T.Tehlike");
        nameMode.Margin = new Thickness(0, 16, 0, 0); startup.Margin = new Thickness(0, 8, 0, 0);
        initial = settings; Title = "DosyaAra — dizin ve tepsi ayarları"; Width = 650; Height = 650; ResizeMode = ResizeMode.NoResize; WindowStartupLocation = WindowStartupLocation.CenterOwner;
        roots.Text = string.Join(Environment.NewLine, settings.IndexRoots ?? IndexPreferences.DefaultRoots());
        excludes.Text = string.Join("; ", settings.IndexExclusions); hotkey.Text = settings.Hotkey;
        nameMode.IsChecked = settings.DefaultNameMode; startup.IsChecked = settings.StartWithWindows;
        var panel = new StackPanel { Margin = new Thickness(20) }; Content = panel;
        panel.Children.Add(new TextBlock { Text = "Dizinlenecek yerel sürücü/klasörler (her satıra bir yol)", Margin = new Thickness(0, 0, 0, 6) }); panel.Children.Add(roots);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal };
        var add = new Button { Content = "Klasör seç…", Margin = new Thickness(0, 8, 6, 10) };
        add.Click += (_, _) => { var dialog = new OpenFolderDialog(); if (dialog.ShowDialog(this) == true) roots.Text += (roots.Text.Length == 0 ? "" : Environment.NewLine) + dialog.FolderName; };
        var defaults = new Button { Content = "Sabit sürücüler", Margin = new Thickness(0, 8, 6, 10) };
        defaults.Click += (_, _) => roots.Text = string.Join(Environment.NewLine, IndexPreferences.DefaultRoots());
        buttons.Children.Add(add); buttons.Children.Add(defaults); panel.Children.Add(buttons);
        AddField(panel, "Dışlanan dizinler (noktalı virgül; .git/node_modules isteğe bağlı)", excludes);
        AddField(panel, "Genel kısayol (örnek: Ctrl+Alt+Space)", hotkey);
        panel.Children.Add(nameMode); panel.Children.Add(startup); panel.Children.Add(error);
        var save = new Button { Content = "Uygula", IsDefault = true, HorizontalAlignment = HorizontalAlignment.Right, Padding = new Thickness(24, 7, 24, 7), Margin = new Thickness(0, 15, 0, 0) };
        save.SetResourceReference(StyleProperty, "T.Birincil"); save.Click += (_, _) => Apply(); panel.Children.Add(save);
    }
    private static void AddField(Panel panel, string label, TextBox box)
    { panel.Children.Add(new TextBlock { Text = label, Margin = new Thickness(0, 6, 0, 4) }); panel.Children.Add(box); }
    private void Apply()
    {
        try
        {
            string[] selected = roots.Text.Split(['\r', '\n'], StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).Select(Path.GetFullPath).Distinct(StringComparer.Ordinal).ToArray();
            if (selected.Length > 128 || selected.Any(p => p.StartsWith(@"\\") || new DriveInfo(Path.GetPathRoot(p)!).DriveType == DriveType.Network)) throw new ArgumentException("En çok 128 yerel kök seçin; ağ yolları desteklenmez.");
            string[] excluded = excludes.Text.Split(';', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
            if (excluded.Any(e => string.IsNullOrWhiteSpace(e.Replace('/', Path.DirectorySeparatorChar).Trim(Path.DirectorySeparatorChar))))
                throw new ArgumentException("Geçersiz boş dışlama kalıbı.");
            if (!HotkeyGesture.TryParse(hotkey.Text, out var gesture)) throw new ArgumentException("Kısayolu Ctrl+Alt+Space biçiminde yazın.");
            Result = initial with { IndexRoots = selected, IndexExclusions = excluded, DefaultNameMode = nameMode.IsChecked == true, Hotkey = gesture.ToString(), StartWithWindows = startup.IsChecked == true };
            DialogResult = true;
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException) { error.Text = ex.Message; }
    }
}
