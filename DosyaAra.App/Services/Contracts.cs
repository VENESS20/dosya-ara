namespace DosyaAra.App.Services;
public interface IUiDispatcher { void Post(Action action); }
public interface IFileActions
{
    void ShowInExplorer(string path);
    void CopyPath(string path);
    void OpenDefault(string path);
}
