using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using NetSentry.Core.Models;

namespace NetSentry.Core.Services;

public sealed class HistoryStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    private readonly object _sync = new();

    public IReadOnlyList<HistoryEvent> LoadRecent(int limit = 300)
    {
        try
        {
            if (!File.Exists(AppPaths.HistoryFile))
            {
                return Array.Empty<HistoryEvent>();
            }

            var lines = File.ReadAllLines(AppPaths.HistoryFile, Encoding.UTF8);
            var events = new List<HistoryEvent>();
            foreach (var line in lines.TakeLast(Math.Max(limit * 2, limit)))
            {
                if (string.IsNullOrWhiteSpace(line))
                {
                    continue;
                }

                try
                {
                    var item = JsonSerializer.Deserialize<HistoryEvent>(line, JsonOptions);
                    if (item is not null)
                    {
                        events.Add(item);
                    }
                }
                catch
                {
                    // Skip a damaged line instead of losing the whole history.
                }
            }

            return events
                .OrderByDescending(x => x.Timestamp)
                .Take(limit)
                .ToList();
        }
        catch (Exception ex)
        {
            AppPaths.LogError("History.Load", ex);
            return Array.Empty<HistoryEvent>();
        }
    }

    public void Append(HistoryEvent historyEvent)
    {
        try
        {
            lock (_sync)
            {
                if (File.Exists(AppPaths.HistoryFile) &&
                    new FileInfo(AppPaths.HistoryFile).Length > 2_000_000)
                {
                    var recent = File.ReadAllLines(AppPaths.HistoryFile, Encoding.UTF8).TakeLast(400).ToList();
                    File.WriteAllLines(AppPaths.HistoryFile, recent, Encoding.UTF8);
                }

                var line = JsonSerializer.Serialize(historyEvent, JsonOptions);
                File.AppendAllText(AppPaths.HistoryFile, line + Environment.NewLine, Encoding.UTF8);
            }
        }
        catch (Exception ex)
        {
            AppPaths.LogError("History.Append", ex);
        }
    }

    public void Clear()
    {
        try
        {
            lock (_sync)
            {
                if (File.Exists(AppPaths.HistoryFile))
                {
                    File.Delete(AppPaths.HistoryFile);
                }
            }
        }
        catch (Exception ex)
        {
            AppPaths.LogError("History.Clear", ex);
        }
    }
}
