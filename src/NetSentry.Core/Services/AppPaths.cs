namespace NetSentry.Core.Services;

public static class AppPaths
{
    private static readonly object Sync = new();
    private static readonly object LogSync = new();
    private static string? _dataDirectory;

    public static string DataDirectory
    {
        get
        {
            lock (Sync)
            {
                return _dataDirectory ??= ResolveDataDirectory();
            }
        }
    }

    public static string HistoryFile => Path.Combine(DataDirectory, "history.jsonl");
    public static string SettingsFile => Path.Combine(DataDirectory, "settings.json");
    public static string LogFile => Path.Combine(DataDirectory, "netsentry.log");

    private static string ResolveDataDirectory()
    {
        var custom = Environment.GetEnvironmentVariable("NETSENTRY_DATA_DIR");
        var candidates = new List<string>();
        if (!string.IsNullOrWhiteSpace(custom))
        {
            candidates.Add(custom);
        }

        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (!string.IsNullOrWhiteSpace(local))
        {
            candidates.Add(Path.Combine(local, "NetSentry"));
        }

        candidates.Add(Path.Combine(Path.GetTempPath(), "NetSentry"));

        foreach (var candidate in candidates)
        {
            try
            {
                Directory.CreateDirectory(candidate);
                return candidate;
            }
            catch
            {
                // Try the next candidate.
            }
        }

        return AppContext.BaseDirectory;
    }

    public static void LogError(string area, Exception exception)
    {
        AppendLog($"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} [{area}] {exception}{Environment.NewLine}");
    }

    public static void Log(string area, string message)
    {
        AppendLog($"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} [{area}] {message}{Environment.NewLine}");
    }

    private static void AppendLog(string line)
    {
        try
        {
            lock (LogSync)
            {
                var file = new FileInfo(LogFile);
                if (file.Exists && file.Length > 2_000_000)
                {
                    File.Move(LogFile, LogFile + ".old", true);
                }

                File.AppendAllText(LogFile, line);
            }
        }
        catch
        {
            // Logging must never take down monitoring.
        }
    }
}
