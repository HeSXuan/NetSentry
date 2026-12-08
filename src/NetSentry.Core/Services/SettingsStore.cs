using System.Text.Json;
using NetSentry.Core.Models;

namespace NetSentry.Core.Services;

public sealed class SettingsStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true
    };

    public AppSettings Load()
    {
        try
        {
            if (!File.Exists(AppPaths.SettingsFile))
            {
                return new AppSettings();
            }

            var json = File.ReadAllText(AppPaths.SettingsFile);
            var settings = JsonSerializer.Deserialize<AppSettings>(json, JsonOptions);
            return Normalize(settings ?? new AppSettings());
        }
        catch (Exception ex)
        {
            AppPaths.LogError("Settings.Load", ex);
            return new AppSettings();
        }
    }

    public void Save(AppSettings settings)
    {
        try
        {
            var normalized = Normalize(settings);
            var json = JsonSerializer.Serialize(normalized, JsonOptions);
            var temp = AppPaths.SettingsFile + ".tmp";
            File.WriteAllText(temp, json);
            File.Move(temp, AppPaths.SettingsFile, true);
        }
        catch (Exception ex)
        {
            AppPaths.LogError("Settings.Save", ex);
        }
    }

    private static AppSettings Normalize(AppSettings settings)
    {
        var allowedIntervals = new[] { 2, 3, 5, 10, 30 };
        if (!allowedIntervals.Contains(settings.RefreshSeconds))
        {
            settings.RefreshSeconds = 3;
        }

        if (settings.EgressCheckMinutes is < 1 or > 120)
        {
            settings.EgressCheckMinutes = 10;
        }

        return settings;
    }
}
