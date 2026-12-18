using CommunityToolkit.Mvvm.Input;
using Converge.Sessions;

namespace Converge.ViewModels
{
    // What a session view needs from whichever window holds it - the main window
    // or a popped-out one - so SessionHostView binds the same way in both.
    public interface ISessionCommands
    {
        IAsyncRelayCommand<Session> ReconnectCommand { get; }
    }
}
