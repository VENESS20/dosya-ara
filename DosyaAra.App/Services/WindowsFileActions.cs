using System.Diagnostics;
using System.IO;
using System.Windows;
using DosyaAra.Core.FileSystem;
namespace DosyaAra.App.Services;
public sealed class WindowsFileActions : IFileActions
{
    public static string ShellPath(string path)
    {
        path = path.StartsWith(@"\\?\UNC\", StringComparison.OrdinalIgnoreCase) ? @"\\" + path[8..] : path.StartsWith(@"\\?\", StringComparison.Ordinal) ? path[4..] : path;
        foreach (var part in path.Split(['\\', '/'], StringSplitOptions.RemoveEmptyEntries))
        {
            var stem = part.Split('.')[0].ToUpperInvariant();
            if (part.EndsWith(' ') || part.EndsWith('.') || stem is "CON" or "PRN" or "AUX" or "NUL" or "CLOCK$" or "CONIN$" or "CONOUT$"
                || stem.Length == 4 && (stem.StartsWith("COM", StringComparison.Ordinal) || stem.StartsWith("LPT", StringComparison.Ordinal)) && "123456789¹²³".Contains(stem[3]))
                throw new IOException("Windows kabuğunun farklı yorumlayabileceği bu özel ad desteklenmiyor.");
        }
        return path;
    }
    public static string ValidatePath(string path, bool forOpen)
    {
        path = ShellPath(path);
        var entry = new WindowsSearchFileSystem().GetEntry(path, default);
        if (entry.IsLink || entry.IsDirectory) throw new IOException("Gerçek bir dosya seçin; bağlantılar açılmaz.");
        if (forOpen && new[] { ".exe", ".com", ".dll", ".bat", ".cmd", ".ps1", ".vbs", ".js", ".jse", ".wsf", ".msi", ".msp", ".scr", ".cpl", ".reg", ".lnk", ".url", ".hta" }.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase))
            throw new IOException("Çalıştırılabilir dosya ve betikler bu menüden başlatılmaz.");
        return path;
    }
    public void ShowInExplorer(string path) => Process.Start(new ProcessStartInfo("explorer.exe", "/select,\"" + ValidatePath(path, false) + "\"") { UseShellExecute = true });
    public void CopyPath(string path) => Clipboard.SetText(path);
    public void OpenDefault(string path) => Process.Start(new ProcessStartInfo(ValidatePath(path, true)) { UseShellExecute = true, Verb = "open" });
}
