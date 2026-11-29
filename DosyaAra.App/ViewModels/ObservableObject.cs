using System.ComponentModel;
using System.Runtime.CompilerServices;
namespace DosyaAra.App.ViewModels;
public abstract class ObservableObject : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;
    protected void Notify([CallerMemberName] string? name = null) => PropertyChanged?.Invoke(this, new(name));
    protected void NotifyAll() => Notify("");
}
