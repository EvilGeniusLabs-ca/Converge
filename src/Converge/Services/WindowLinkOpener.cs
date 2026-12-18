using System;
using System.Threading.Tasks;
using Avalonia.Controls;

namespace Converge.Services
{
    public sealed class WindowLinkOpener : ILinkOpener
    {
        private readonly Func<TopLevel> _owner;

        public WindowLinkOpener(TopLevel owner) : this(() => owner) { }

        // For a service created before its window exists: the window is looked up
        // when a link is opened.
        public WindowLinkOpener(Func<TopLevel> owner) => _owner = owner;

        // No browser, or the platform refuses: the click does nothing rather than
        // taking the application down.
        public async Task OpenAsync(string url)
        {
            try
            {
                await _owner().Launcher.LaunchUriAsync(new Uri(url));
            }
            catch (Exception)
            {
            }
        }
    }
}
