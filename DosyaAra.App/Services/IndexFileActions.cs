using System.Diagnostics;
using System.Windows;

namespace DosyaAra.App.Services;

/// <summary>Name results include directories; legacy content actions keep their file-only contract.</summary>
public sealed class IndexFileActions : IFileActions
{
    public void ShowInExplorer(string path)
    {
        path = WindowsFileActions.ValidateIndexPath(path, false);
        Process.Start(new ProcessStartInfo("explorer.exe", "/select,\"" + path + "\"") { UseShellExecute = true });
    }
    public void CopyPath(string path) => Clipboard.SetText(WindowsFileActions.ValidateIndexPath(path, false));
    public void OpenDefault(string path) => Process.Start(new ProcessStartInfo(WindowsFileActions.ValidateIndexPath(path, true)) { UseShellExecute = true, Verb = "open" });
}
