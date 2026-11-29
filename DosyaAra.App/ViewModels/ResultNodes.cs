using System.IO;
using DosyaAra.Core.Search;
namespace DosyaAra.App.ViewModels;
public interface IResultNode { FileSearchResult File { get; } LineMatch? Line { get; } }
public sealed class FileNode(FileSearchResult file) : ObservableObject, IResultNode
{
    private bool expanded;
    public bool IsExpanded { get => expanded; set { expanded = value; Notify(); } }
    private IReadOnlyList<LineNode>? children;
    public FileSearchResult File { get; } = file;
    public LineMatch? Line => null;
    public string Name => Path.GetFileName(File.FullPath);
    public string FullPath => File.FullPath;
    public string Summary => File.Lines.Count == 0 ? "Ad eşleşmesi" : $"{File.Lines.Count:N0} eşleşen satır • {File.EncodingName}";
    public IReadOnlyList<LineNode> Children => children ??= File.Lines.Select(l => new LineNode(File, l)).ToArray();
}
public sealed class LineNode(FileSearchResult file, LineMatch line) : IResultNode
{
    public bool IsExpanded { get; set; }
    public FileSearchResult File { get; } = file;
    public LineMatch Line { get; } = line;
    public string Number => Line.LineNumber.ToString("N0");
    public string Text => Line.Text;
    public IReadOnlyList<MatchSpan> Spans => Line.Spans;
}
