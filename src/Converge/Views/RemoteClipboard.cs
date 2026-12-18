using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Converge.Sessions;
using Serilog;

namespace Converge.Views;

// The local clipboard's side of a remote desktop's clipboard (Decisions.md: Remote
// clipboard). Visual plumbing only, as TerminalModels is: a copy on the remote is
// put on the local clipboard at once, whichever tab or window is in front; the local
// clipboard goes to a session when its view gets focus. Text and images; images
// travel as PNG. The sessions decide what travels and skip what the remote already
// has.
internal static class RemoteClipboard
{
    private static readonly ConditionalWeakTable<Session, object> Watched = new();

    public static void Watch(Session session)
    {
        if (session is not ISyncsClipboard sync || Watched.TryGetValue(session, out _))
            return;
        Watched.Add(session, new object());
        sync.RemoteClipboardChanged += content => Dispatcher.UIThread.Post(() => SetLocal(session, content));
    }

    // The session's view got focus, or its window came to the front with the view
    // focused
    public static async void Offer(Session session, TopLevel? topLevel)
    {
        if (session is not ISyncsClipboard sync || !session.Connection.SyncClipboard || !session.IsConnected
            || topLevel?.Clipboard is not { } clipboard)
            return;
        try
        {
            var formats = await clipboard.GetDataFormatsAsync();
            var text = formats.Contains(DataFormat.Text) ? await clipboard.TryGetTextAsync() : null;
            byte[]? png = null;
            if (formats.Contains(DataFormat.Bitmap) && await clipboard.TryGetBitmapAsync() is { } bitmap)
            {
                using (bitmap)
                {
                    using var stream = new MemoryStream();
                    // Fastest compression: this runs each time a session gets focus
                    bitmap.Save(stream, new PngBitmapEncoderOptions { CompressionLevel = System.IO.Compression.CompressionLevel.Fastest });
                    png = stream.ToArray();
                }
            }
            // Copied files and folders, by path; the session reads them only when the
            // remote pastes
            List<string>? files = null;
            if (formats.Contains(DataFormat.File) && await clipboard.TryGetFilesAsync() is { } items)
                files = items.Select(item => item.TryGetLocalPath()).OfType<string>().ToList();
            sync.OfferLocalClipboard(new ClipboardContent(text, png, files));
        }
        catch (Exception ex)
        {
            // Another program can hold the clipboard open for a moment
            Log.Debug(ex, "Reading the local clipboard for {Name} failed", session.Title);
        }
    }

    private static async void SetLocal(Session session, ClipboardContent content)
    {
        if (content.IsEmpty || MainClipboard() is not { } clipboard)
            return;
        // Files copied on the remote: on Windows, virtual files Explorer pulls only
        // when they are pasted; elsewhere Save Copied Files on the session menu
        if (content.RemoteFiles is { } remoteFiles)
        {
            // The session leaves the local clipboard alone until it changes from what
            // it is now, so clicking back into the session does not send an old local
            // copy over the remote's files. On Windows that is the virtual files,
            // which read as nothing here.
            if (OperatingSystem.IsWindows())
            {
                WindowsVirtualFiles.Set(remoteFiles);
                ((ISyncsClipboard)session).OfferLocalClipboard(new ClipboardContent(null));
            }
            else
            {
                Offer(session, (Application.Current?.ApplicationLifetime as IClassicDesktopStyleApplicationLifetime)?.MainWindow);
            }
            return;
        }
        try
        {
            var item = new DataTransferItem();
            if (content.Text is not null)
                item.SetText(content.Text);
            if (content.Png is not null)
            {
                using var stream = new MemoryStream(content.Png);
                item.SetBitmap(new Bitmap(stream));
            }
            var transfer = new DataTransfer();
            transfer.Add(item);
            await clipboard.SetDataAsync(transfer);
        }
        catch (Exception ex)
        {
            Log.Debug(ex, "Setting the local clipboard failed");
        }
    }

    private static IClipboard? MainClipboard() =>
        (Application.Current?.ApplicationLifetime as IClassicDesktopStyleApplicationLifetime)?.MainWindow?.Clipboard;
}
