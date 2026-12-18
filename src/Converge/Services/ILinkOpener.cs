using System.Threading.Tasks;

namespace Converge.Services
{
    // Opens a web address in the user's default browser. The app uses the window's
    // launcher (WindowLinkOpener); tests record what was opened.
    public interface ILinkOpener
    {
        Task OpenAsync(string url);
    }
}
