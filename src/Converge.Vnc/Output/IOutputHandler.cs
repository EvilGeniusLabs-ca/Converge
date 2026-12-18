namespace MarcusW.VncClient.Output
{
    /// <summary>
    /// Provides methods for handling output events from the server.
    /// </summary>
    public interface IOutputHandler
    {
        /// <summary>
        /// Handles when the server rings the bell.
        /// </summary>
        void RingBell();

        /// <summary>
        /// Handles when the clipboard content of the server changed.
        /// </summary>
        /// <param name="text">The text in the clipboard buffer.</param>
        void HandleServerClipboardUpdate(string text);

        /// <summary>
        /// Converge: the server's pointer changed. <paramref name="hotspot"/> is the point of the image that is the
        /// pointer's position; <paramref name="rgba"/> is the image, RGBA in memory order, transparent where the pointer
        /// does not show. A zero size means the server hides the pointer.
        /// </summary>
        void HandleServerCursor(Position hotspot, Size size, byte[] rgba);
    }
}
