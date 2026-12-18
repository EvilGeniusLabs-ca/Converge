using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using MiniAudioEx.Core.StandardAPI;
using Serilog;

namespace Converge.Services
{
    // Plays the EGL track (Richard's own, made with Suno; the Ogg Vorbis file
    // embedded in the executable) through miniaudio, which decodes it as it plays.
    // The track is 2:52 and loops while About is open, as in the games.
    //
    // Opening the sound device can take a moment, and closing it waits for the
    // audio thread, so the work runs on a background thread, one step at a time
    // in the order asked: a quick open-close-open still ends playing. The device
    // is opened on Start and closed on Stop, so nothing holds it while About is
    // closed. Any failure - no sound device, the native library missing - is
    // logged and the track stays silent.
    public sealed class AboutMusic : IAboutMusic
    {
        public const string ResourceName = "Music/evil_genius_labs.ogg";

        // The track's own format; miniaudio converts to the device's
        private const uint SampleRate = 44100;
        private const uint Channels = 2;

        private readonly Lock _gate = new();
        private Task _work = Task.CompletedTask;

        // Touched only by the queued steps, one at a time
        private bool _open;

        public void Start() => Queue(Play, "start");

        public void Stop() => Queue(Close, "stop");

        // The track as built into the executable
        public static byte[] LoadTrack()
        {
            using var stream = typeof(AboutMusic).Assembly.GetManifestResourceStream(ResourceName)
                ?? throw new InvalidOperationException($"{ResourceName} is missing from this copy of Converge.");
            var track = new byte[stream.Length];
            stream.ReadExactly(track);
            return track;
        }

        private void Queue(Action step, string what)
        {
            lock (_gate)
            {
                _work = _work.ContinueWith(_ =>
                {
                    try
                    {
                        step();
                    }
                    catch (Exception ex)
                    {
                        Log.Warning(ex, "Could not {What} the About music; it stays silent", what);
                        Release();
                    }
                }, CancellationToken.None, TaskContinuationOptions.None, TaskScheduler.Default);
            }
        }

        private void Play()
        {
            Close();
            var track = LoadTrack();

            AudioContext.Initialize(SampleRate, Channels);
            _open = true;

            var source = new AudioSource(1) { Loop = true };
            source.Play(new AudioClip(track, isUnique: true));
            Log.Debug("About music playing");
        }

        // Stops the track and closes the device. Deinitialize frees the source
        // and the clip's copy of the track as well.
        private void Close()
        {
            if (!_open)
                return;
            _open = false;
            AudioContext.Deinitialize();
            Log.Debug("About music stopped");
        }

        // After a failure: close whatever was opened, without letting a second
        // failure out
        private void Release()
        {
            try
            {
                _open = false;
                AudioContext.Deinitialize();
            }
            catch (Exception ex)
            {
                Log.Debug(ex, "Could not close the sound device after a failure");
            }
        }
    }
}
