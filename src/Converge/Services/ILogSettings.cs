using System.Threading.Tasks;
using Converge.Data;

namespace Converge.Services
{
    // The log as the Help menu sees it: how much goes in, and where to find it. The
    // app uses LogSettings; tests use a fake.
    public interface ILogSettings
    {
        LogDetail Level { get; }

        // Takes effect at once and is remembered in converge.config
        void SetLevel(LogDetail level);

        Task OpenFolderAsync();

        // How many days of logs are kept; 0 keeps them forever
        int DaysKept { get; }

        // Takes effect at once and is remembered in converge.config. True when
        // IronRDP's log keeps the old number until Converge restarts.
        bool SetDaysKept(int days);

        // IronRDP's own log, once started, is written until Converge closes, even
        // at Off
        bool IronRdpLogRunning { get; }

        // Deletes every log file; the number that could not be deleted
        int DeleteLogs();
    }
}
