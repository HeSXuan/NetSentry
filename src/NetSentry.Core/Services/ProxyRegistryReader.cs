using System.Diagnostics;
using System.Text.RegularExpressions;
using Microsoft.Win32;
using NetSentry.Core.Models;

namespace NetSentry.Core.Services;

/// <summary>
/// Reads Windows per-user proxy settings, WinHTTP settings and proxy environment
/// variables. This class never writes to the registry or changes configuration.
/// </summary>
public static class ProxyRegistryReader
{
    private static readonly Regex EndpointRegex = new(
        @"(?i)(?:https?://)?(?:\[[0-9a-f:]+\]|[a-z0-9._-]+):\d{2,5}",
        RegexOptions.Compiled);

    public static ProxySettingsInfo Read()
    {
        var info = new ProxySettingsInfo();
        ReadWinInet(info);
        ReadWinHttp(info);
        ReadEnvironment(info);
        return info;
    }

    private static void ReadWinInet(ProxySettingsInfo info)
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(
                @"Software\Microsoft\Windows\CurrentVersion\Internet Settings",
                false);
            if (key is null)
            {
                return;
            }

            var enabled = key.GetValue("ProxyEnable") is int flag && flag != 0;
            var server = key.GetValue("ProxyServer") as string ?? string.Empty;
            var bypass = key.GetValue("ProxyOverride") as string ?? string.Empty;
            var pac = key.GetValue("AutoConfigURL") as string ?? string.Empty;

            info.WinInetEnabled = enabled && !string.IsNullOrWhiteSpace(server);
            info.WinInetServer = server;
            info.Bypass = bypass;
            info.PacUrl = pac;
            info.PacConfigured = !string.IsNullOrWhiteSpace(pac);

            if (key.GetValue("DefaultConnectionSettings") is byte[] connectionSettings && connectionSettings.Length > 8)
            {
                info.AutoDetect = (connectionSettings[8] & 0x08) != 0;
            }
        }
        catch (Exception ex)
        {
            AppPaths.LogError("Proxy.WinInet", ex);
        }
    }

    private static void ReadWinHttp(ProxySettingsInfo info)
    {
        try
        {
            using var process = new Process
            {
                StartInfo = new ProcessStartInfo
                {
                    FileName = "netsh.exe",
                    Arguments = "winhttp show proxy",
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    CreateNoWindow = true,
                    WindowStyle = ProcessWindowStyle.Hidden
                }
            };

            process.Start();
            var outputTask = process.StandardOutput.ReadToEndAsync();
            var errorTask = process.StandardError.ReadToEndAsync();
            if (!process.WaitForExit(2500))
            {
                try
                {
                    process.Kill(true);
                }
                catch
                {
                    // Process may already have exited.
                }

                return;
            }

            var text = outputTask.GetAwaiter().GetResult() + " " + errorTask.GetAwaiter().GetResult();
            var lower = text.ToLowerInvariant();
            var match = EndpointRegex.Match(text);
            if (match.Success && !match.Value.Contains("0.0.0.0:0", StringComparison.Ordinal))
            {
                info.WinHttpConfigured = true;
                info.WinHttpServer = match.Value;
            }
            else if (lower.Contains("direct") || text.Contains("直接"))
            {
                info.WinHttpConfigured = false;
            }

            var lines = text.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
            foreach (var line in lines)
            {
                var normalized = line.ToLowerInvariant();
                if (normalized.Contains("bypass") || line.Contains("绕过") || line.Contains("例外"))
                {
                    var separator = line.IndexOf(':');
                    if (separator >= 0 && separator < line.Length - 1)
                    {
                        info.WinHttpBypass = line[(separator + 1)..].Trim();
                    }
                    break;
                }
            }
        }
        catch (Exception ex)
        {
            AppPaths.LogError("Proxy.WinHttp", ex);
        }
    }

    private static void ReadEnvironment(ProxySettingsInfo info)
    {
        try
        {
            var keys = new[] { "HTTP_PROXY", "HTTPS_PROXY", "ALL_PROXY", "FTP_PROXY", "SOCKS_PROXY", "WSS_PROXY" };
            var variables = Environment.GetEnvironmentVariables();
            foreach (var key in keys)
            {
                var value = variables[key] as string;
                if (!string.IsNullOrWhiteSpace(value))
                {
                    info.EnvironmentVariables.Add(new ProxyEnvironmentVariable
                    {
                        Name = key,
                        Value = value
                    });
                }
            }
        }
        catch (Exception ex)
        {
            AppPaths.LogError("Proxy.Environment", ex);
        }
    }
}
