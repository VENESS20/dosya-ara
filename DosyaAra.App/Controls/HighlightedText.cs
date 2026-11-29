using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using DosyaAra.Core.Search;
namespace DosyaAra.App.Controls;
public sealed class HighlightedText : TextBlock
{
    public static readonly DependencyProperty ContentTextProperty = DependencyProperty.Register(nameof(ContentText), typeof(string), typeof(HighlightedText), new PropertyMetadata("", Rebuild));
    public static readonly DependencyProperty SpansProperty = DependencyProperty.Register(nameof(Spans), typeof(IReadOnlyList<MatchSpan>), typeof(HighlightedText), new PropertyMetadata(null, Rebuild));
    public static readonly DependencyProperty MaximumCharactersProperty = DependencyProperty.Register(nameof(MaximumCharacters), typeof(int), typeof(HighlightedText), new PropertyMetadata(12000, Rebuild));
    public string? ContentText { get => (string?)GetValue(ContentTextProperty); set => SetValue(ContentTextProperty, value); }
    public IReadOnlyList<MatchSpan>? Spans { get => (IReadOnlyList<MatchSpan>?)GetValue(SpansProperty); set => SetValue(SpansProperty, value); }
    public int MaximumCharacters { get => (int)GetValue(MaximumCharactersProperty); set => SetValue(MaximumCharactersProperty, value); }
    private static readonly Brush Highlight = MakeBrush(Color.FromRgb(255, 221, 154));
    private static readonly Brush Ink = MakeBrush(Color.FromRgb(43, 48, 66));
    private static Brush MakeBrush(Color color) { var brush = new SolidColorBrush(color); brush.Freeze(); return brush; }
    private static void Rebuild(DependencyObject sender, DependencyPropertyChangedEventArgs e) => ((HighlightedText)sender).Render();
    private void Render()
    {
        var snippet = HighlightSnippet.Create(ContentText, Spans, MaximumCharacters); Inlines.Clear(); int position = 0;
        foreach (var span in snippet.Spans)
        {
            if (span.Start < position) continue;
            if (span.Start > position) Inlines.Add(new Run(snippet.Text[position..span.Start]));
            Inlines.Add(new Run(span.Length == 0 ? "▏" : snippet.Text.Substring(span.Start, span.Length)) { Background = Highlight, Foreground = Ink, FontWeight = FontWeights.SemiBold });
            position = span.Start + span.Length;
        }
        if (position < snippet.Text.Length) Inlines.Add(new Run(snippet.Text[position..]));
        ToolTip = snippet.IsTrimmed ? "Uzun satır, ilk eşleşmenin çevresinden gösteriliyor. Arama tam satırda yapıldı." : null;
    }
}
