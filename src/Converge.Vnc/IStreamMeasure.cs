using System;

namespace MarcusW.VncClient
{
    // Converge: told what the server sends, for the session's streaming
    // measurements (StreamStats, 2026-10-08). Called on the receive thread.
    public interface IStreamMeasure
    {
        // Every read from the server, and how long it waited for the data
        void Read(int bytes, TimeSpan waited);

        // A screen update is being read and drawn into the screen
        void UpdateStarted();

        // One rectangle of the update, in the encoding the server chose
        void Rectangle(string encoding);

        // The update is done, after this many rectangles
        void UpdateEnded(int rectangles);
    }
}
