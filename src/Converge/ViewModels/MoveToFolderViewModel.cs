using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Converge.ViewModels;

// Where a drop on a folder row lands (MainWindowViewModel.PlaceFor)
public enum DropPlace
{
    Into,
    // Just above the folder, in the same folder as it
    Before
}

// A folder offered by Move to Folder: its path from the top ("Work / CMAS"), and
// its id - null for the top level
public sealed record FolderChoice(string Label, int? FolderId);

// The Move to Folder dialog. Typing narrows the list; Move (or a double-click)
// finishes with the chosen folder, Cancel with null.
public partial class MoveToFolderViewModel : ObservableObject, IDialogViewModel<FolderChoice?>
{
    private readonly IReadOnlyList<FolderChoice> _all;

    public event Action<FolderChoice?>? CloseRequested;

    public MoveToFolderViewModel(string prompt, IReadOnlyList<FolderChoice> folders)
    {
        Prompt = prompt;
        _all = folders;
        Shown = new ObservableCollection<FolderChoice>(folders);
    }

    public string Prompt { get; }

    public ObservableCollection<FolderChoice> Shown { get; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(MoveCommand))]
    private FolderChoice? _selected;

    [ObservableProperty]
    private string _filter = string.Empty;

    // Says why the list is empty, when it is
    public bool NothingMatches => Shown.Count == 0;

    partial void OnFilterChanged(string value)
    {
        var term = value.Trim();
        Shown.Clear();
        foreach (var choice in _all.Where(c => term.Length == 0 || c.Label.Contains(term, StringComparison.OrdinalIgnoreCase)))
            Shown.Add(choice);
        // One match left: it is the obvious choice, so Enter moves there
        Selected = Shown.Count == 1 ? Shown[0] : Shown.Contains(Selected!) ? Selected : null;
        OnPropertyChanged(nameof(NothingMatches));
    }

    private bool CanMove() => Selected is not null;

    [RelayCommand(CanExecute = nameof(CanMove))]
    private void Move() => CloseRequested?.Invoke(Selected);

    [RelayCommand]
    private void Cancel() => CloseRequested?.Invoke(null);
}
