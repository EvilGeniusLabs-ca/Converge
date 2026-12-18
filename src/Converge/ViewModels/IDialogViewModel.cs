using System;

namespace Converge.ViewModels
{
    // A view model behind a dialog window. It decides when the dialog is finished and
    // with what result; DialogService closes the window when CloseRequested fires.
    // Closing with the window's X gives default(TResult).
    public interface IDialogViewModel<TResult>
    {
        event Action<TResult>? CloseRequested;
    }
}
