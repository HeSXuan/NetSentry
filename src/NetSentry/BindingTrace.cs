using System.Diagnostics;
using System.IO;

namespace NetSentry;

internal static class BindingTrace
{
    private static TextWriterTraceListener? _listener;

    internal static void StartIfRequested()
    {
        if (!string.Equals(Environment.GetEnvironmentVariable("NETSENTRY_BINDTRACE"), "1",
                StringComparison.Ordinal))
        {
            return;
        }

        try
        {
            var stream = new FileStream(
                Path.Combine(Path.GetTempPath(), "NetSentry-binding-trace.log"),
                FileMode.Create, FileAccess.Write, FileShare.ReadWrite);
            _listener = new TextWriterTraceListener(stream);
            PresentationTraceSources.Refresh();
            PresentationTraceSources.DataBindingSource.Listeners.Add(_listener);
            PresentationTraceSources.DataBindingSource.Switch.Level = SourceLevels.Error;
            Trace.AutoFlush = true;
        }
        catch
        {
            // Binding diagnostics are optional.
        }
    }
}
