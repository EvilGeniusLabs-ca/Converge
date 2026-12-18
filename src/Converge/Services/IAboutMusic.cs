namespace Converge.Services
{
    // The EGL track that plays while About is open (Decisions.md: The EGL track
    // plays in About). Neither call waits on the sound device or throws: playback
    // that cannot start is silent and logged. Tests replace it with a fake.
    public interface IAboutMusic
    {
        // Starts the track from the beginning, looping, until Stop.
        void Start();

        // Stops the track and lets go of the sound device.
        void Stop();
    }
}
