using System.Diagnostics;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using NetSentry.Core.Models;

namespace NetSentry.Core.Services;

public sealed class PingService
{
    public async Task<PingSummary> PingAsync(
        string target,
        int count,
        int timeoutMs,
        int packetSize,
        int ttl,
        bool resolveHostName,
        bool continuous,
        IProgress<PingReplyInfo>? progress,
        CancellationToken cancellationToken)
    {
        var summary = new PingSummary
        {
            Target = target.Trim(),
            Continuous = continuous,
            PacketSize = Math.Clamp(packetSize, 1, 65500),
            Ttl = Math.Clamp(ttl, 1, 255),
            Sent = 0
        };
        var total = Stopwatch.StartNew();
        IPAddress? address;

        try
        {
            address = await ResolveAddressAsync(summary.Target, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            summary.Cancelled = true;
            summary.TotalMs = total.ElapsedMilliseconds;
            return summary;
        }
        catch (Exception ex)
        {
            summary.Error = "无法解析主机：" + ex.Message;
            summary.TotalMs = total.ElapsedMilliseconds;
            return summary;
        }

        if (address is null)
        {
            summary.Error = "没有找到可用的 IPv4 地址。";
            summary.TotalMs = total.ElapsedMilliseconds;
            return summary;
        }

        summary.Address = address.ToString();
        summary.HostName = resolveHostName
            ? await TryResolveHostNameAsync(address, summary.Target, cancellationToken).ConfigureAwait(false)
            : string.Empty;

        var successfulTimes = new List<long>();
        var buffer = new byte[summary.PacketSize];
        var options = new PingOptions(summary.Ttl, true);
        var maximumCount = continuous ? int.MaxValue : Math.Clamp(count, 1, 1000);
        var sequence = 0;

        try
        {
            using var ping = new Ping();
            while (!cancellationToken.IsCancellationRequested && sequence < maximumCount)
            {
                sequence++;
                summary.Sent++;
                var replyInfo = new PingReplyInfo
                {
                    Sequence = sequence,
                    Address = address.ToString(),
                    HostName = summary.HostName,
                    PacketSize = summary.PacketSize
                };

                try
                {
                    var reply = await ping.SendPingAsync(address, timeoutMs, buffer, options).ConfigureAwait(false);
                    replyInfo.Success = reply.Status == IPStatus.Success;
                    replyInfo.RoundtripMs = reply.RoundtripTime;
                    replyInfo.Ttl = reply.Options?.Ttl ?? 0;
                    replyInfo.StatusText = reply.Status switch
                    {
                        IPStatus.Success => "成功",
                        IPStatus.TimedOut => "超时",
                        IPStatus.DestinationHostUnreachable => "主机不可达",
                        IPStatus.DestinationNetworkUnreachable => "网络不可达",
                        IPStatus.TtlExpired => "TTL 过期",
                        _ => reply.Status.ToString()
                    };

                    if (replyInfo.Success)
                    {
                        summary.Received++;
                        successfulTimes.Add(reply.RoundtripTime);
                    }
                    else
                    {
                        replyInfo.RoundtripMs = 0;
                    }
                }
                catch (Exception ex)
                {
                    replyInfo.Success = false;
                    replyInfo.StatusText = ex is PingException ? "Ping 失败" : ex.Message;
                }

                progress?.Report(replyInfo);
                if (!continuous && sequence >= maximumCount)
                {
                    break;
                }

                await Task.Delay(250, cancellationToken).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            summary.Cancelled = true;
        }
        catch (Exception ex)
        {
            summary.Error = "Ping 执行失败：" + ex.Message;
        }

        total.Stop();
        summary.TotalMs = total.ElapsedMilliseconds;
        summary.Success = summary.Received > 0;
        if (successfulTimes.Count > 0)
        {
            summary.MinMs = successfulTimes.Min();
            summary.MaxMs = successfulTimes.Max();
            summary.AverageMs = (long)Math.Round(successfulTimes.Average());
        }
        else if (!summary.Cancelled && string.IsNullOrWhiteSpace(summary.Error))
        {
            summary.Error = "全部请求超时或不可达。";
        }

        return summary;
    }

    private static async Task<IPAddress?> ResolveAddressAsync(string host, CancellationToken cancellationToken)
    {
        if (IPAddress.TryParse(host, out var parsed))
        {
            return parsed.AddressFamily == AddressFamily.InterNetwork ? parsed : null;
        }

        using var dnsTimeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        dnsTimeout.CancelAfter(TimeSpan.FromSeconds(4));
        var addresses = await Dns.GetHostAddressesAsync(host, dnsTimeout.Token).ConfigureAwait(false);
        return addresses.FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetwork);
    }

    private static async Task<string> TryResolveHostNameAsync(
        IPAddress address,
        string originalTarget,
        CancellationToken cancellationToken)
    {
        if (!IPAddress.TryParse(originalTarget, out _))
        {
            return originalTarget;
        }

        try
        {
            using var dnsTimeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            dnsTimeout.CancelAfter(TimeSpan.FromSeconds(2));
            var entry = await Dns.GetHostEntryAsync(address.ToString(), dnsTimeout.Token).ConfigureAwait(false);
            return string.IsNullOrWhiteSpace(entry.HostName) ? string.Empty : entry.HostName;
        }
        catch
        {
            return string.Empty;
        }
    }
}
