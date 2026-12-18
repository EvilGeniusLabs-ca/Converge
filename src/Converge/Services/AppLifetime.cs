using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using Avalonia.Controls;

namespace Converge.Services
{
    // Restarting Converge, for a setting that only takes effect at start (appearance.md:
    // ask, never restart unasked). The view model asks the user first; tests use a
    // fake.
    public interface IAppLifetime
    {
        void Restart();
    }

    public sealed class AppLifetime(Func<TopLevel> owner) : IAppLifetime
    {
        // The main window closes the usual way - asking first if sessions are
        // connected - and the new copy starts only once it has closed. Started the way
        // this one was: Converge.exe, or "dotnet Converge.dll" under the debugger, with
        // the same environment (CONVERGE_DB included).
        public void Restart()
        {
            if (owner() is not Window window)
                return;
            window.Closed += (_, _) =>
            {
                try
                {
                    var host = Environment.ProcessPath ?? "";
                    var args = Environment.GetCommandLineArgs().Skip(1).ToList();
                    if (Path.GetFileNameWithoutExtension(host).Equals("dotnet", StringComparison.OrdinalIgnoreCase))
                        args.Insert(0, Environment.GetCommandLineArgs()[0]);
                    var start = new ProcessStartInfo(host) { UseShellExecute = false };
                    foreach (var arg in args)
                        start.ArgumentList.Add(arg);
                    Process.Start(start);
                }
                catch (Exception ex)
                {
                    Serilog.Log.Warning(ex, "Could not restart Converge");
                }
            };
            window.Close();
        }
    }
}
