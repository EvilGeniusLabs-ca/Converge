using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Platform.Storage;

namespace Converge.Services
{
    // The system file picker, opened over the given window.
    public sealed class WindowFilePicker : IFilePicker
    {
        private readonly TopLevel _owner;

        public WindowFilePicker(TopLevel owner) => _owner = owner;

        public async Task<string?> PickFileAsync(string title)
        {
            var files = await _owner.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = title,
                AllowMultiple = false
            });
            return files.Count > 0 ? files[0].TryGetLocalPath() : null;
        }
    }
}
