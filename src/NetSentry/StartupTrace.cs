using System;
using System.IO;
using System.Runtime.CompilerServices;

namespace NetSentry;

internal static class StartupTrace
{
    private static readonly string TraceFile =
        Path.Combine(Path.GetTempPath(), "NetSentry-startup-trace.log");

    [ModuleInitializer]
    internal static void Initialize()
    {
        Write("module initializer");
    }

    internal static void Write(string message)
    {
        try
        {
            if (!string.Equals(Environment.GetEnvironmentVariable("NETSENTRY_TRACE"), "1",
                    StringComparison.Ordinal))
            {
                return;
            }

            File.AppendAllText(TraceFile,
                $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} pid={Environment.ProcessId} {message}{Environment.NewLine}");
        }
        catch
        {
            // Diagnostics must not interfere with startup.
        }
    }
}
