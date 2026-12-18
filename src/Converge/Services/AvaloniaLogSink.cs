using Avalonia.Logging;
using Serilog;

namespace Converge.Services
{
    // Avalonia's own warnings and errors (bindings that fail, layout problems) go to
    // the Converge log. Avalonia's messages are already Serilog-style templates.
    public sealed class AvaloniaLogSink : ILogSink
    {
        private static ILogger Logger => Serilog.Log.ForContext(Serilog.Core.Constants.SourceContextPropertyName, "Avalonia");

        public bool IsEnabled(LogEventLevel level, string area) => level >= LogEventLevel.Warning;

        public void Log(LogEventLevel level, string area, object? source, string messageTemplate) =>
            Log(level, area, source, messageTemplate, []);

        public void Log(LogEventLevel level, string area, object? source, string messageTemplate, params object?[] propertyValues)
        {
            if (!IsEnabled(level, area))
                return;
            Logger
                .Write((Serilog.Events.LogEventLevel)level, "[{Area}] " + messageTemplate, [area, .. propertyValues]);
        }
    }
}
