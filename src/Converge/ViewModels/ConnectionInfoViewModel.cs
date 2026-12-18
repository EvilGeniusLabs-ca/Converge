using System.Collections.Generic;
using System.Linq;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Converge.Sessions;

namespace Converge.ViewModels
{
    // One figure in the connection information window: the last second, and the
    // average and peak since the window last started over
    public sealed record InfoFigure(string Label, string Now, string Average, string Peak);

    // One setting the reading was taken under
    public sealed record InfoFact(string Label, string Value);

    // The connection information window for one session (Decisions.md: Connection
    // information window): how the picture is streaming right now, so test runs read
    // the same numbers the log's summary line gives. The view calls Refresh once a
    // second; nothing here runs on its own.
    public sealed partial class ConnectionInfoViewModel : ObservableObject
    {
        private readonly IMeasuredStream _stream;

        public ConnectionInfoViewModel(Session session, IMeasuredStream stream)
        {
            Session = session;
            _stream = stream;
            Refresh();
        }

        public Session Session { get; }

        public string Title => $"{Session.Title} - Connection Information";

        [ObservableProperty]
        private IReadOnlyList<InfoFigure> figures = [];

        [ObservableProperty]
        private IReadOnlyList<InfoFact> facts = [];

        // What the server sent, as shares
        [ObservableProperty]
        private string formats = "";

        // How much the averages and peaks cover, or why there are none yet
        [ObservableProperty]
        private string coverage = "";

        // The session's state when it is not connected; empty while connected
        [ObservableProperty]
        private string notConnected = "";

        private StreamReadout _readout = null!;

        public void Refresh()
        {
            // Works out the last second even when nothing arrived, so an idle desktop
            // reads zero rather than its last busy second
            _stream.Stats.Tick();
            var r = _readout = _stream.Stats.Readout();
            var busy = r.BusySeconds > 0;
            Figures =
            [
                new("Received (Mbit/s)", $"{r.MegabitsPerSecond:F1}", Average(busy, r.AverageMegabitsPerSecond, "F1"), Average(busy, r.PeakMegabitsPerSecond, "F1")),
                new("Frames drawn a second", $"{r.FramesPerSecond:F0}", Average(busy, r.AverageFramesPerSecond, "F0"), Average(busy, r.PeakFramesPerSecond, "F0")),
                new("Converge's processor (%)", $"{r.ProcessorPercent:F1}", Average(busy, r.AverageProcessorPercent, "F1"), Average(busy, r.PeakProcessorPercent, "F1")),
            ];
            Formats = busy ? r.Formats : "";
            Coverage = busy
                ? $"Average and peak over {r.BusySeconds} busy {(r.BusySeconds == 1 ? "second" : "seconds")}, {r.Megabytes:F1} MB received."
                : "No average yet: nothing has changed on the remote screen since this window opened or last started over.";
            Facts = _stream.StreamFacts().Select(f => new InfoFact(f.Key, f.Value)).ToList();
            NotConnected = Session.IsConnected ? "" : Session.StatusText;
        }

        private static string Average(bool busy, double value, string format) => busy ? value.ToString(format) : "-";

        // Averages and peaks begin again from now; the log's summary line keeps the
        // whole session
        [RelayCommand]
        private void StartOver()
        {
            _stream.Stats.StartOver();
            Refresh();
        }

        // For the test records (streaming-tests.md): the settings, then the same
        // words as the log's summary line
        public string CopyText()
        {
            var settings = string.Join("; ", Facts.Select(f => $"{f.Label} {f.Value}"));
            return _readout.BusySeconds == 0
                ? $"{Session.Title}: {settings}; nothing measured yet"
                : $"{Session.Title}: {settings}; {_readout.Description}";
        }
    }
}
