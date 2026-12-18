using System.Threading.Tasks;

namespace Converge.Services
{
    // Lets a view model ask for a file without knowing about windows.
    public interface IFilePicker
    {
        // The local path of the chosen file, or null if nothing was chosen.
        Task<string?> PickFileAsync(string title);
    }
}
