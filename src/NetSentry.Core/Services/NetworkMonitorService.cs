using System.Net;
using System.Net.NetworkInformation;
using NetSentry.Core.Models;

namespace NetSentry.Core.Services;

/// <summary>
/// Collects a complete, read-only snapshot of local network state. The service
/// never changes adapters, routes, proxy settings, processes or DNS.
/// </summary>
public sealed class NetworkMonitorService
{
    private readonly object _sync = new();
    private readonly DateTime _startedAt = DateTime.Now;
    private long _lastReceived;
    private long _lastSent;
    private DateTime _lastTrafficSample;
    private double _lastDownloadRate;
    private double _lastUploadRate;
    private long _sessionDownloaded;
    private long _sessionUploaded;
    private PublicEgressInfo? _publicEgress;

    public void SetPublicEgress(PublicEgressInfo? egress)
    {
        lock (_sync)
        {
            _publicEgress = egress;
        }
    }

    public MonitoringSnapshot Collect()
    {
        lock (_sync)
        {
            var snapshot = new MonitoringSnapshot
            {
                Timestamp = DateTime.Now,
                PublicEgress = _publicEgress,
                ProxySettings = ProxyRegistryReader.Read()
            };

            var adapters = NetworkAdapterReader.Read();
            snapshot.Adapters = adapters;

            var routes = RouteTableReader.Read(adapters);
            snapshot.Routes = routes;

            var processes = ProcessScanner.Scan();
            snapshot.ProxyClients = processes.Clients;

            var connections = TcpTableReader.Read(processes);
            MarkConnections(connections, processes.Clients);
            snapshot.Connections = connections
                .OrderByDescending(c => c.IsProxyRelated)
                .ThenByDescending(c => c.State == "ESTABLISHED")
                .ThenByDescending(c => c.State == "LISTEN")
                .ThenBy(c => c.ProcessName, StringComparer.CurrentCultureIgnoreCase)
                .ThenByDescending(c => c.LocalPort)
                .Take(1600)
                .ToList();

            BuildNetworkSummary(snapshot, adapters, routes);
            BuildDnsSummary(snapshot, adapters);
            BuildCounts(snapshot);
            CaptureTraffic(snapshot);

            if (snapshot.ActiveAdapterCount == 0)
            {
                snapshot.Warnings.Add("当前没有处于连接状态的网络适配器。");
            }

            if (snapshot.Routes.Count == 0)
            {
                snapshot.Warnings.Add("未读取到 IPv4 路由表，部分检测结果可能不完整。");
            }

            DetectionEngine.Evaluate(snapshot);
            return snapshot;
        }
    }

    private static void MarkConnections(List<TcpConnectionInfo> connections, IReadOnlyList<ProxyClientInfo> clients)
    {
        var clientByPid = clients
            .GroupBy(c => c.ProcessId)
            .ToDictionary(g => g.Key, g => g.First());

        foreach (var connection in connections)
        {
            var tags = new List<string>();
            if (clientByPid.TryGetValue(connection.ProcessId, out var client))
            {
                connection.IsProxyRelated = true;
                tags.Add(client.IsVpn ? "VPN 程序" : "代理程序");
            }

            var localPortIsProxy = DetectionRules.IsStrongProxyPort(connection.LocalPort);
            var remotePortIsProxy = DetectionRules.IsStrongProxyPort(connection.RemotePort);
            var localLoopback = IsLoopback(connection.LocalAddress);
            var remoteLoopback = IsLoopback(connection.RemoteAddress);
            var listening = connection.IsListening;

            if (localPortIsProxy && (listening || localLoopback))
            {
                connection.IsSuspiciousPort = true;
                connection.IsProxyRelated = true;
                tags.Add("代理端口");
            }

            if (remotePortIsProxy && remoteLoopback && !listening)
            {
                connection.IsSuspiciousPort = true;
                connection.IsProxyRelated = true;
                tags.Add("本地代理链路");
            }

            if (tags.Count > 0)
            {
                connection.Tag = string.Join(" · ", tags.Distinct());
            }
        }
    }

    private static bool IsLoopback(string address)
    {
        return IPAddress.TryParse(address, out var ip) && IPAddress.IsLoopback(ip);
    }

    private static void BuildNetworkSummary(
        MonitoringSnapshot snapshot,
        IReadOnlyList<NetworkAdapterInfo> adapters,
        IReadOnlyList<RouteInfo> routes)
    {
        var defaults = routes.Where(r => r.IsDefault).OrderBy(r => r.Metric).ToList();
        var primary = defaults.FirstOrDefault();
        var vpnDefaults = defaults.Where(r => r.IsVpnInterface).ToList();
        var adapterMap = adapters
            .Where(a => a.InterfaceIndex > 0)
            .GroupBy(a => a.InterfaceIndex)
            .ToDictionary(g => g.Key, g => g.First());

        NetworkAdapterInfo? primaryAdapter = null;
        if (primary is not null)
        {
            adapterMap.TryGetValue(primary.InterfaceIndex, out primaryAdapter);
        }

        if (primaryAdapter is null)
        {
            primaryAdapter = adapters.FirstOrDefault(a => a.IsUp && a.Ipv4 != "—" && !a.IsLoopback);
        }

        var vpnHalfDefault = routes.Any(r => r.PrefixLength == 1 && r.Destination == "0.0.0.0" && r.IsVpnInterface) &&
                             routes.Any(r => r.PrefixLength == 1 && r.Destination == "128.0.0.0" && r.IsVpnInterface);

        snapshot.DefaultRouteVpnCount = vpnDefaults.Count;
        snapshot.VpnDefaultRoute = vpnDefaults.Count > 0 &&
                                   (primary?.IsVpnInterface == true || vpnHalfDefault);
        snapshot.DefaultAdapterName = primaryAdapter?.Name ?? primary?.InterfaceName ?? "—";
        snapshot.DefaultGateway = primaryAdapter?.Gateway != "—"
            ? primaryAdapter?.Gateway ?? "—"
            : primary?.Gateway ?? "—";
        snapshot.DefaultInterfaceIp = primaryAdapter?.Ipv4 ?? "—";
        snapshot.ActiveAdapterCount = adapters.Count(a => a.IsUp);
        snapshot.VpnAdapterCount = adapters.Count(a => a.IsVpn && a.IsUp && !a.IsSystemTunnel);
        snapshot.AdapterNames = string.Join("、", adapters
            .Where(a => a.IsVpn && a.IsUp && !a.IsSystemTunnel)
            .Select(a => a.Name));

        if (snapshot.VpnAdapterCount == 0 && snapshot.ProxyClients.Any(c => c.IsVpn))
        {
            snapshot.AdapterNames = string.Join("、", snapshot.ProxyClients
                .Where(c => c.IsVpn)
                .Select(c => c.Name)
                .Distinct());
        }

        snapshot.NetworkSummary = primaryAdapter is null
            ? "未连接网络"
            : $"{primaryAdapter.Name} · {primaryAdapter.Ipv4} · 网关 {primaryAdapter.Gateway}";

        snapshot.DefaultRouteVpnCount = vpnDefaults.Count;
    }

    private static void BuildDnsSummary(MonitoringSnapshot snapshot, IReadOnlyList<NetworkAdapterInfo> adapters)
    {
        var dns = new List<DnsServerInfo>();
        var relevantAdapters = adapters.Where(a =>
            a.IsUp && !a.IsLoopback &&
            (!a.IsVirtual || a.IsVpn || a.Name == snapshot.DefaultAdapterName)).ToList();

        foreach (var adapter in relevantAdapters)
        {
            var addresses = adapter.Dns
                .Split(new[] { ", " }, StringSplitOptions.RemoveEmptyEntries)
                .Where(x => x != "—")
                .Distinct();
            foreach (var address in addresses)
            {
                if (dns.Any(d => d.Address == address))
                {
                    continue;
                }

                if (IPAddress.TryParse(address, out var parsed) &&
                    (parsed.IsIPv6SiteLocal || parsed.IsIPv6LinkLocal))
                {
                    continue;
                }

                dns.Add(new DnsServerInfo
                {
                    Address = address,
                    InterfaceName = adapter.Name,
                    IsVpnInterface = adapter.IsVpn
                });
            }
        }

        dns = dns
            .OrderBy(d => d.Address.Contains(':') ? 1 : 0)
            .ThenByDescending(d => d.InterfaceName == snapshot.DefaultAdapterName)
            .ToList();

        snapshot.DnsServers = dns;
        var primaryAdapter = adapters.FirstOrDefault(a => a.Name == snapshot.DefaultAdapterName);
        snapshot.PrimaryDns = primaryAdapter is not null && primaryAdapter.Dns != "—"
            ? primaryAdapter.Dns.Split(',')[0].Trim()
            : dns.FirstOrDefault()?.Address ?? "—";
        snapshot.DnsSummary = primaryAdapter is not null && primaryAdapter.Dns != "—"
            ? primaryAdapter.Dns
            : dns.Count == 0 ? "未配置" : string.Join(" · ", dns.Take(3).Select(d => d.Address));
    }

    private static void BuildCounts(MonitoringSnapshot snapshot)
    {
        snapshot.EstablishedCount = snapshot.Connections.Count(c => c.State == "ESTABLISHED");
        snapshot.ListeningCount = snapshot.Connections.Count(c => c.State == "LISTEN");
        snapshot.ProxyClientCount = snapshot.ProxyClients.Count;
        snapshot.SuspiciousConnectionCount = snapshot.Connections.Count(c => c.IsProxyRelated);
    }

    private void CaptureTraffic(MonitoringSnapshot snapshot)
    {
        long received = 0;
        long sent = 0;
        try
        {
            foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (ni.OperationalStatus != OperationalStatus.Up ||
                    ni.NetworkInterfaceType == NetworkInterfaceType.Loopback)
                {
                    continue;
                }

                try
                {
                    var stats = ni.GetIPv4Statistics();
                    received += Math.Max(0, stats.BytesReceived);
                    sent += Math.Max(0, stats.BytesSent);
                }
                catch
                {
                    // Some virtual adapters do not expose IPv4 statistics.
                }
            }
        }
        catch (Exception ex)
        {
            AppPaths.LogError("Traffic.Read", ex);
        }

        var now = DateTime.Now;
        if (_lastTrafficSample != default)
        {
            var seconds = Math.Max(0.2, (now - _lastTrafficSample).TotalSeconds);
            var receivedDelta = Math.Max(0, received - _lastReceived);
            var sentDelta = Math.Max(0, sent - _lastSent);
            var rawDownload = receivedDelta / seconds;
            var rawUpload = sentDelta / seconds;
            _lastDownloadRate = _lastDownloadRate == 0 ? rawDownload : rawDownload * 0.7 + _lastDownloadRate * 0.3;
            _lastUploadRate = _lastUploadRate == 0 ? rawUpload : rawUpload * 0.7 + _lastUploadRate * 0.3;
            _sessionDownloaded += receivedDelta;
            _sessionUploaded += sentDelta;
        }

        _lastReceived = received;
        _lastSent = sent;
        _lastTrafficSample = now;
        snapshot.DownloadRate = Math.Max(0, _lastDownloadRate);
        snapshot.UploadRate = Math.Max(0, _lastUploadRate);
        snapshot.SessionDownloaded = _sessionDownloaded;
        snapshot.SessionUploaded = _sessionUploaded;

        var uptime = now - _startedAt;
        snapshot.MonitorUptime = uptime.TotalHours >= 1
            ? $"{(int)uptime.TotalHours} 小时 {uptime.Minutes} 分钟"
            : $"{Math.Max(1, (int)uptime.TotalMinutes)} 分钟";
    }
}
