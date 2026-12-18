using System.Security.Cryptography;

namespace Converge.Sessions
{
    // What travels between the local clipboard and a remote desktop's (Decisions.md:
    // Remote clipboard): text, an image as PNG, and local files and folders (their
    // paths; RDP only). Any part can be missing; a copy from a word processor often
    // has text and an image.
    public sealed class ClipboardContent
    {
        public ClipboardContent(string? text, byte[]? png = null, IReadOnlyList<string>? files = null,
            RemoteFileList? remoteFiles = null)
        {
            Files = files is { Count: > 0 } ? files : null;
            RemoteFiles = remoteFiles is { Files.Count: > 0 } ? remoteFiles : null;
            Text = string.IsNullOrEmpty(text) ? null : text;
            Png = png is { Length: > 0 } ? png : null;
            Key = (Text ?? "") + "\n" + (Png is null ? "" : Convert.ToHexString(SHA256.HashData(Png)))
                  + "\n" + (Files is null ? "" : string.Join("|", Files))
                  + "\n" + (RemoteFiles is null ? "" : "remote " + RemoteFiles.Generation);
        }

        public string? Text { get; }

        public byte[]? Png { get; }

        // Paths of local files and folders copied, for the remote to paste
        public IReadOnlyList<string>? Files { get; }

        // Files copied on the remote desktop, read only when pasted or saved
        public RemoteFileList? RemoteFiles { get; }

        public bool IsEmpty => Text is null && Png is null && Files is null && RemoteFiles is null;

        // Equal for the same text and image, so a side that already has them is skipped
        public string Key { get; }
    }

    // A session whose remote desktop has a clipboard: RDP and VNC. A copy on the
    // remote reaches the local clipboard at once (RemoteClipboardChanged, raised on
    // any thread); the local clipboard goes to the remote when the session gets
    // focus (OfferLocalClipboard). Nothing moves when the connection's clipboard
    // switch is off.
    public interface ISyncsClipboard
    {
        event Action<ClipboardContent>? RemoteClipboardChanged;

        void OfferLocalClipboard(ClipboardContent content);
    }
}
