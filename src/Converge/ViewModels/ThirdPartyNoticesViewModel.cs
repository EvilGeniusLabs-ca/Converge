using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Converge.Services;

namespace Converge.ViewModels
{
    // About --> Third-party notices: every component Converge ships and the further
    // notice files, one chosen at a time with its licence or notice text below.
    public partial class ThirdPartyNoticesViewModel : ViewModelBase, IDialogViewModel<bool>
    {
        private readonly ILinkOpener _links;

        public event Action<bool>? CloseRequested;

        public ThirdPartyNoticesViewModel(IReadOnlyList<NoticeEntry> entries, ILinkOpener links)
        {
            _links = links;
            Entries = entries;
            // Open on the first entry so the text area is never empty
            selected = entries.FirstOrDefault();
        }

        public IReadOnlyList<NoticeEntry> Entries { get; }

        [ObservableProperty]
        [NotifyCanExecuteChangedFor(nameof(OpenProjectCommand))]
        private NoticeEntry? selected;

        [RelayCommand(CanExecute = nameof(CanOpenProject))]
        private Task OpenProject() => _links.OpenAsync(Selected!.ProjectUrl!);

        private bool CanOpenProject() => Selected?.ProjectUrl is not null;

        [RelayCommand]
        private void Close() => CloseRequested?.Invoke(true);
    }
}
