using System;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.Input;
using Converge.Services;
using Converge.Utilities;

namespace Converge.ViewModels
{
    // Help --> About, also opened by the EG mark in the toolbar: name, version, a
    // thank-you, links out to EvilGeniusLabs (donate page and site), and the
    // third-party notices. The EGL track plays while it is open (Decisions.md: The
    // EGL track plays in About).
    public partial class AboutViewModel : IDialogViewModel<bool>
    {
        public const string DonateUrl = "https://evilgeniuslabs.ca/donate/?from=converge";
        public const string SiteUrl = "https://evilgeniuslabs.ca/?from=converge";

        private readonly ILinkOpener _links;
        private readonly Func<Task> _showNotices;
        private readonly IAboutMusic _music;

        public event Action<bool>? CloseRequested;

        // showNotices opens the third-party notices window over this one
        public AboutViewModel(ILinkOpener links, Func<Task> showNotices, IAboutMusic music)
        {
            _links = links;
            _showNotices = showNotices;
            _music = music;
        }

        // The window opened and closed - however it closed: Close, Esc, its X, or
        // Converge closing under it. The music is a nicety; a player that fails
        // is logged and About carries on without it.
        public void Opened() => Music(_music.Start, "start");

        public void Closed() => Music(_music.Stop, "stop");

        private static void Music(Action step, string what)
        {
            try
            {
                step();
            }
            catch (Exception ex)
            {
                Serilog.Log.Warning(ex, "Could not {What} the About music", what);
            }
        }

        public string VersionText => $"Version {AppInfo.Version}";

        [RelayCommand]
        private Task Donate() => _links.OpenAsync(DonateUrl);

        // The website link and the banner both lead to the EvilGeniusLabs site
        [RelayCommand]
        private Task VisitSite() => _links.OpenAsync(SiteUrl);

        [RelayCommand]
        private Task ShowNotices() => _showNotices();

        [RelayCommand]
        private void Close() => CloseRequested?.Invoke(true);
    }
}
