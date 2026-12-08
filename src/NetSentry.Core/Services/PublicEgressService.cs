using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using NetSentry.Core.Models;

namespace NetSentry.Core.Services;

/// <summary>
/// Optional public egress lookup. It only requests public IP metadata and never
/// sends local connection details, process names or machine identifiers.
/// </summary>
public sealed class PublicEgressService
{
    private static readonly HttpClient Client = CreateClient();
    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNameCaseInsensitive = true };

    public async Task<PublicEgressInfo> CheckAsync(CancellationToken cancellationToken = default)
    {
        var result = new PublicEgressInfo
        {
            Checked = true,
            CheckedAt = DateTime.Now
        };

        var stopwatch = Stopwatch.StartNew();
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(TimeSpan.FromSeconds(16));

            var primary = await FetchIpApiAsync(timeout.Token).ConfigureAwait(false);
            if (primary is not null)
            {
                ApplyIpApi(result, primary);
            }
            else
            {
                var fallback = await FetchIpInfoAsync(timeout.Token).ConfigureAwait(false);
                if (fallback is not null)
                {
                    ApplyIpInfo(result, fallback);
                }
            }

            var trace = await FetchCloudflareTraceAsync(timeout.Token).ConfigureAwait(false);
            if (trace is not null)
            {
                ApplyCloudflareTrace(result, trace);
            }

            result.Success = !string.IsNullOrWhiteSpace(result.Ip);
            if (!result.Success)
            {
                result.Error = "未能获取公网出口地址，请检查网络连接。";
            }
        }
        catch (OperationCanceledException)
        {
            result.Error = "检测超时，公网接口暂时不可达。";
        }
        catch (Exception ex)
        {
            AppPaths.LogError("Egress.Check", ex);
            result.Error = "出口检测失败：" + SimplifyError(ex.Message);
        }
        finally
        {
            stopwatch.Stop();
            result.LatencyMs = stopwatch.ElapsedMilliseconds;
        }

        return result;
    }

    private static HttpClient CreateClient()
    {
        var handler = new HttpClientHandler
        {
            AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate,
            UseProxy = true
        };

        var client = new HttpClient(handler)
        {
            Timeout = TimeSpan.FromSeconds(6)
        };
        client.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", "NetSentry/1.0 (network monitor)");
        client.DefaultRequestHeaders.TryAddWithoutValidation("Accept", "application/json, text/plain, */*");
        return client;
    }

    private static async Task<string?> FetchTextAsync(string httpsUrl, string httpUrl, CancellationToken token)
    {
        foreach (var url in new[] { httpsUrl, httpUrl })
        {
            try
            {
                using var response = await Client.GetAsync(url, token).ConfigureAwait(false);
                if (!response.IsSuccessStatusCode)
                {
                    continue;
                }

                return await response.Content.ReadAsStringAsync(token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (!token.IsCancellationRequested)
            {
                // Per-request timeout; try the fallback endpoint.
            }
            catch
            {
                // Try the next transport.
            }
        }

        return null;
    }

    private static async Task<Dictionary<string, object?>?> FetchIpApiAsync(CancellationToken token)
    {
        const string query = "?fields=status,message,country,countryCode,regionName,city,isp,org,as,proxy,hosting,query&lang=zh-CN";
        var text = await FetchTextAsync(
            "https://ip-api.com/json/" + query,
            "http://ip-api.com/json/" + query,
            token).ConfigureAwait(false);

        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        try
        {
            using var document = JsonDocument.Parse(text);
            var root = document.RootElement;
            if (!root.TryGetProperty("status", out var status) ||
                !string.Equals(status.GetString(), "success", StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }

            var dictionary = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);
            foreach (var property in root.EnumerateObject())
            {
                dictionary[property.Name] = property.Value.ValueKind switch
                {
                    JsonValueKind.True => true,
                    JsonValueKind.False => false,
                    JsonValueKind.Number => property.Value.GetInt64(),
                    JsonValueKind.String => property.Value.GetString(),
                    _ => null
                };
            }

            return dictionary;
        }
        catch
        {
            return null;
        }
    }

    private static async Task<Dictionary<string, string>?> FetchIpInfoAsync(CancellationToken token)
    {
        var text = await FetchTextAsync(
            "https://ipinfo.io/json",
            "http://ipinfo.io/json",
            token).ConfigureAwait(false);

        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        try
        {
            using var document = JsonDocument.Parse(text);
            var root = document.RootElement;
            var dictionary = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var property in root.EnumerateObject())
            {
                if (property.Value.ValueKind == JsonValueKind.String)
                {
                    dictionary[property.Name] = property.Value.GetString() ?? string.Empty;
                }
            }

            return dictionary;
        }
        catch
        {
            return null;
        }
    }

    private static async Task<Dictionary<string, string>?> FetchCloudflareTraceAsync(CancellationToken token)
    {
        var text = await FetchTextAsync(
            "https://www.cloudflare.com/cdn-cgi/trace",
            "http://www.cloudflare.com/cdn-cgi/trace",
            token).ConfigureAwait(false);

        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        var dictionary = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var line in text.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            var index = line.IndexOf('=');
            if (index > 0)
            {
                dictionary[line[..index].Trim()] = line[(index + 1)..].Trim();
            }
        }

        return dictionary.Count > 0 ? dictionary : null;
    }

    private static void ApplyIpApi(PublicEgressInfo target, Dictionary<string, object?> data)
    {
        target.Ip = Text(data, "query");
        target.CountryCode = Text(data, "countryCode");
        target.CountryName = Text(data, "country");
        target.Region = Text(data, "regionName");
        target.City = Text(data, "city");
        target.Isp = Text(data, "isp");
        target.Org = Text(data, "org");
        target.Asn = ExtractAsn(Text(data, "as"));
        target.IsProxy = Bool(data, "proxy");
        target.IsDatacenter = Bool(data, "hosting");
        target.IsVpn = target.IsProxy;
    }

    private static void ApplyIpInfo(PublicEgressInfo target, Dictionary<string, string> data)
    {
        data.TryGetValue("ip", out var ip);
        data.TryGetValue("country", out var country);
        data.TryGetValue("region", out var region);
        data.TryGetValue("city", out var city);
        data.TryGetValue("org", out var org);

        target.Ip = ip ?? string.Empty;
        target.CountryCode = country ?? string.Empty;
        target.CountryName = CountryName(target.CountryCode);
        target.Region = region ?? string.Empty;
        target.City = city ?? string.Empty;
        target.Org = org ?? string.Empty;
        target.Isp = target.Org;
        target.Asn = ExtractAsn(target.Org);
    }

    private static void ApplyCloudflareTrace(PublicEgressInfo target, Dictionary<string, string> trace)
    {
        if (string.IsNullOrWhiteSpace(target.Ip) && trace.TryGetValue("ip", out var ip))
        {
            target.Ip = ip;
        }

        if (string.IsNullOrWhiteSpace(target.CountryCode) && trace.TryGetValue("loc", out var loc))
        {
            target.CountryCode = loc;
            target.CountryName = CountryName(loc);
        }

        if (string.IsNullOrWhiteSpace(target.Colo) && trace.TryGetValue("colo", out var colo))
        {
            target.Colo = colo;
        }

        if (trace.TryGetValue("warp", out var warp))
        {
            target.Warp = warp;
            if (warp.Equals("on", StringComparison.OrdinalIgnoreCase) ||
                warp.Equals("plus", StringComparison.OrdinalIgnoreCase))
            {
                target.IsVpn = true;
                target.IsProxy = true;
            }
        }

        target.IsDatacenter |= trace.TryGetValue("gateway", out var gateway) &&
                               gateway.Equals("on", StringComparison.OrdinalIgnoreCase);
    }

    private static string Text(Dictionary<string, object?> data, string key)
    {
        if (!data.TryGetValue(key, out var value) || value is null)
        {
            return string.Empty;
        }

        return value.ToString() ?? string.Empty;
    }

    private static bool Bool(Dictionary<string, object?> data, string key)
    {
        return data.TryGetValue(key, out var value) && value is true;
    }

    private static string CountryName(string code)
    {
        if (string.IsNullOrWhiteSpace(code))
        {
            return string.Empty;
        }

        try
        {
            return new RegionInfo(code.ToUpperInvariant()).DisplayName;
        }
        catch
        {
            return code;
        }
    }

    private static string ExtractAsn(string org)
    {
        if (string.IsNullOrWhiteSpace(org))
        {
            return string.Empty;
        }

        var first = org.Split(' ', 2)[0];
        return first.StartsWith("AS", StringComparison.OrdinalIgnoreCase) ? first : string.Empty;
    }

    private static string SimplifyError(string message)
    {
        if (message.Length <= 120)
        {
            return message;
        }

        return message[..120] + "…";
    }
}
