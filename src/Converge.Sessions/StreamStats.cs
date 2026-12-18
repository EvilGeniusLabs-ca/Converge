using System.Collections.Concurrent;
using System.Text;
using Microsoft.Extensions.Logging;

namespace Converge.Sessions
{
    // Where a remote picture's time goes, for the streaming measurements
    // (Documentation/Internal/streaming-tests.md)
    public enum StreamStage
    {
        // Waiting on the network in the middle of a screen update (VNC; an RDP
        // message arrives whole, so it has none)
        Waiting,
        // Turning what the server sent into pixels
        Decoding,
        // Copying the changed area out for the view
        Copying,
        // The view copying it into what goes to the graphics card
        Drawing,
        // Inside the H.264 decoder (RDP, graphics pipeline): part of Decoding, apart
        // from the pipeline's colour conversion and compositing around it
        H264Decoder
    }

    // How well a remote picture streams, the same for every protocol so RDP and
    // VNC - and RDP before and after the graphics pipeline - compare like for like
    // (2026-10-02, extended 2026-10-08): data received, frames drawn, Converge's
    // processor use, time per stage, screen updates and their rectangles, and the
    // formats the server sent. Worked out once a second (logged at Debug) and summed
    // up for the session when it ends (one line at Detailed - a line a second was too
    // much, 2026-10-02). Thread safe: data arrives on the session's thread, frames on
    // the UI thread. Processor use is the whole of Converge, so measure with one
    // session open.
    public sealed class StreamStats
    {
        private static readonly int StageCount = Enum.GetValues<StreamStage>().Length;

        private readonly string _name;
        private readonly ILogger _log;
        private readonly TimeProvider _time;
        private readonly Func<TimeSpan> _processorTime;
        private long _bytes, _frames, _updates, _rectangles, _start;
        private readonly long[] _stageTicks = new long[StageCount];
        private readonly ConcurrentDictionary<string, long> _formats = new();
        private TimeSpan _processorAtStart;

        // Over the busy seconds (seconds with anything received or drawn): the whole
        // session, for the log's summary line, and since the connection information
        // window last started over (Decisions.md: Connection information window)
        private readonly Totals _session = new(), _readout = new();

        // processorTime: Converge's processor time so far, for tests; the process's
        // own by default
        public StreamStats(string name, ILogger log, TimeProvider? time = null, Func<TimeSpan>? processorTime = null)
        {
            _name = name;
            _log = log;
            _time = time ?? TimeProvider.System;
            _processorTime = processorTime ?? (() => Environment.CpuUsage.TotalTime);
            _start = _time.GetTimestamp();
            _processorAtStart = _processorTime();
        }

        // The last second's figures; zero until the first second has passed
        public double KilobytesPerSecond { get; private set; }
        public double FramesPerSecond { get; private set; }

        // Converge's processor use over the last second, as a share of the whole
        // machine (100 = every core busy), as Task Manager shows it
        public double ProcessorPercent { get; private set; }

        public void Received(int bytes)
        {
            Interlocked.Add(ref _bytes, bytes);
            Tick();
        }

        public void Drawn()
        {
            Interlocked.Increment(ref _frames);
            Tick();
        }

        public void Time(StreamStage stage, TimeSpan spent) => Interlocked.Add(ref _stageTicks[(int)stage], spent.Ticks);

        // One screen update from the server, made of this many rectangles
        public void Update(int rectangles)
        {
            Interlocked.Increment(ref _updates);
            Interlocked.Add(ref _rectangles, rectangles);
        }

        // The server sent this format: an encoding (VNC) or a kind of command (RDP)
        public void Format(string name, long count = 1)
        {
            if (count > 0)
                _formats.AddOrUpdate(name, count, (_, total) => total + count);
        }

        // Works out and logs the rates once a second has passed since the last time.
        // Only one caller wins the second; nothing is logged while nothing arrives.
        public void Tick()
        {
            var start = Interlocked.Read(ref _start);
            var now = _time.GetTimestamp();
            var elapsed = _time.GetElapsedTime(start, now);
            if (elapsed < TimeSpan.FromSeconds(1) || Interlocked.CompareExchange(ref _start, now, start) != start)
                return;
            var bytes = Interlocked.Exchange(ref _bytes, 0);
            var frames = Interlocked.Exchange(ref _frames, 0);
            var updates = Interlocked.Exchange(ref _updates, 0);
            var rectangles = Interlocked.Exchange(ref _rectangles, 0);
            var stageMilliseconds = new double[StageCount];
            for (var i = 0; i < StageCount; i++)
                stageMilliseconds[i] = TimeSpan.FromTicks(Interlocked.Exchange(ref _stageTicks[i], 0)).TotalMilliseconds;
            var formats = new Dictionary<string, long>();
            foreach (var key in _formats.Keys)
                if (_formats.TryRemove(key, out var count))
                    formats[key] = count;
            var processor = _processorTime();
            var processorUsed = processor - _processorAtStart;
            _processorAtStart = processor;

            // Tick runs when something arrives, so after a quiet spell the interval
            // spans the quiet time too; what arrived came in the last moments, so a
            // long interval counts as one second rather than diluting the rate
            var seconds = elapsed.TotalSeconds > 2 ? 1 : elapsed.TotalSeconds;
            KilobytesPerSecond = bytes / 1024.0 / seconds;
            FramesPerSecond = frames / seconds;
            // Processor time is measured over the real interval: it is not bunched
            // at the end the way arrivals are
            ProcessorPercent = processorUsed.TotalSeconds / elapsed.TotalSeconds / Environment.ProcessorCount * 100;
            if (bytes + frames == 0)
                return;
            lock (this)
            {
                foreach (var totals in new[] { _session, _readout })
                    totals.Add(seconds, bytes / 1024.0, frames, updates, rectangles, ProcessorPercent,
                        KilobytesPerSecond, FramesPerSecond, stageMilliseconds, formats);
            }
            if (_log.IsEnabled(LogLevel.Trace))
                _log.LogTrace("{Name}: {KBps:F0} KB/s ({Mbps:F1} Mbit/s), {Fps:F0} frames a second, processor {Cpu:F1}%; {Stages}; {Updates} updates, {Rectangles} rectangles; {Formats}",
                    _name, KilobytesPerSecond, bytes * 8 / 1_000_000.0 / seconds, FramesPerSecond, ProcessorPercent,
                    Stages(stageMilliseconds, 1), updates, rectangles, Formats(formats));
        }

        // Averages over the session's busy seconds; zero if there were none
        public double AverageKilobytesPerSecond { get { lock (this) return _session.AverageKilobytesPerSecond; } }
        public double AverageFramesPerSecond { get { lock (this) return _session.AverageFramesPerSecond; } }

        // The whole session so far in words, as the summary line gives it; empty
        // before the first busy second
        public string Describe()
        {
            lock (this)
                return _session.Describe();
        }

        // The connection information window: the last second, and everything since it
        // last started over. Its averages and peaks are separate from the session's,
        // so starting over leaves the log's summary line whole.
        public StreamReadout Readout()
        {
            lock (this)
                return new StreamReadout(
                    KilobytesPerSecond * 1024 * 8 / 1_000_000, FramesPerSecond, ProcessorPercent,
                    _readout.AverageKilobytesPerSecond * 1024 * 8 / 1_000_000, _readout.PeakKilobytesPerSecond * 1024 * 8 / 1_000_000,
                    _readout.AverageFramesPerSecond, _readout.PeakFramesPerSecond,
                    _readout.AverageProcessor, _readout.PeakProcessor,
                    _readout.BusySeconds, _readout.Kilobytes / 1024, Formats(_readout.Formats), _readout.Describe());
        }

        // The window's Start over: its averages and peaks begin again from now
        public void StartOver()
        {
            lock (this)
                _readout.Clear();
        }

        private static string Stages(double[] milliseconds, double seconds)
        {
            var text = new StringBuilder();
            for (var i = 0; i < StageCount; i++)
            {
                if (i > 0)
                    text.Append(", ");
                text.Append($"{milliseconds[i] / seconds:F0} ms {StageName((StreamStage)i)}");
            }
            return text.ToString();
        }

        private static string StageName(StreamStage stage) => stage switch
        {
            StreamStage.H264Decoder => "in the H.264 decoder (part of decoding)",
            _ => stage.ToString().ToLowerInvariant(),
        };

        // Each format's share of everything counted, largest first
        private static string Formats(IReadOnlyDictionary<string, long> formats)
        {
            var total = formats.Values.Sum();
            if (total == 0)
                return "none counted";
            return string.Join(", ", formats.OrderByDescending(f => f.Value).Select(f => $"{f.Key} {f.Value * 100.0 / total:F0}%"));
        }

        // The session ended: one line with the whole session's figures, then start
        // again for a reconnect
        public void Summarize()
        {
            Tick();
            var description = Describe();
            if (description.Length > 0)
                _log.LogDebug("{Name}: streamed {Description}", _name, description);
            lock (this)
            {
                _session.Clear();
                _readout.Clear();
            }
        }

        // Busy seconds added up: how many, totals, and the best second
        private sealed class Totals
        {
            public long BusySeconds;
            public double Kilobytes, PeakKilobytesPerSecond, PeakFramesPerSecond, PeakProcessor;
            public readonly Dictionary<string, long> Formats = new();
            private double _time, _frames, _processor, _updates, _rectangles;
            private readonly double[] _stageMilliseconds = new double[StageCount];

            public double AverageKilobytesPerSecond => _time == 0 ? 0 : Kilobytes / _time;
            public double AverageFramesPerSecond => _time == 0 ? 0 : _frames / _time;
            public double AverageProcessor => BusySeconds == 0 ? 0 : _processor / BusySeconds;

            public void Add(double seconds, double kilobytes, long frames, long updates, long rectangles, double processor,
                double kilobytesPerSecond, double framesPerSecond, double[] stageMilliseconds, Dictionary<string, long> formats)
            {
                BusySeconds++;
                _time += seconds;
                Kilobytes += kilobytes;
                _frames += frames;
                _updates += updates;
                _rectangles += rectangles;
                _processor += processor;
                PeakKilobytesPerSecond = Math.Max(PeakKilobytesPerSecond, kilobytesPerSecond);
                PeakFramesPerSecond = Math.Max(PeakFramesPerSecond, framesPerSecond);
                PeakProcessor = Math.Max(PeakProcessor, processor);
                for (var i = 0; i < StageCount; i++)
                    _stageMilliseconds[i] += stageMilliseconds[i];
                foreach (var (name, count) in formats)
                    Formats[name] = Formats.GetValueOrDefault(name) + count;
            }

            public string Describe()
            {
                if (BusySeconds == 0)
                    return "";
                var kilobytes = Kilobytes / _time;
                return $"{BusySeconds} busy seconds; received average {kilobytes:F0} KB/s ({kilobytes * 1024 * 8 / 1_000_000:F1} Mbit/s), peak {PeakKilobytesPerSecond:F0} KB/s; "
                       + $"drawn average {_frames / _time:F0}, peak {PeakFramesPerSecond:F0} frames a second; "
                       + $"Converge's processor average {_processor / BusySeconds:F1}%, peak {PeakProcessor:F1}% of {Environment.ProcessorCount} cores; "
                       + $"per second {Stages(_stageMilliseconds, _time)}; "
                       + $"{_updates / _time:F0} screen updates a second, {(_updates == 0 ? 0 : _rectangles / _updates):F1} rectangles each; "
                       + $"formats {StreamStats.Formats(Formats)}; {Kilobytes / 1024:F1} MB in all";
            }

            public void Clear()
            {
                BusySeconds = 0;
                _time = Kilobytes = _frames = PeakKilobytesPerSecond = PeakFramesPerSecond = 0;
                _processor = PeakProcessor = _updates = _rectangles = 0;
                Array.Clear(_stageMilliseconds);
                Formats.Clear();
            }
        }
    }

    // What the connection information window shows: the last second ("now"), then
    // averages and peaks since it last started over. Data in Mbit/s; processor as a
    // share of the whole machine. Description is the same words as the log's
    // summary line, for copying into the test records.
    public sealed record StreamReadout(
        double MegabitsPerSecond, double FramesPerSecond, double ProcessorPercent,
        double AverageMegabitsPerSecond, double PeakMegabitsPerSecond,
        double AverageFramesPerSecond, double PeakFramesPerSecond,
        double AverageProcessorPercent, double PeakProcessorPercent,
        long BusySeconds, double Megabytes, string Formats, string Description);
}
