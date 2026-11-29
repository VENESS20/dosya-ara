using System.Windows.Threading;
namespace DosyaAra.App.Services;
public sealed class WpfUiDispatcher(Dispatcher dispatcher) : IUiDispatcher
{
    public void Post(Action action) => dispatcher.BeginInvoke(DispatcherPriority.Background, action);
}
