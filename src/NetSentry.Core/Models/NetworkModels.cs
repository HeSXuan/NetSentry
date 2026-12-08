using System.Net.NetworkInformation;

namespace NetSentry.Core.Models;

public enum FindingSeverity
{
    Info = 0,
    Low = 1,
    Medium = 2,
    High = 3,
    Critical = 4
}

public sealed class DetectionFinding
{
    public string Code { get; set; } = string.Empty;
    public string Category { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public string Evidence { get; set; } = string.Empty;
    public FindingSeverity Severity { get; set; }
    public int Score { get; set; }

    public string SeverityText => Severity switch
    {
        FindingSeverity.Critical => "严重",
        FindingSeverity.High => "高",
        FindingSeverity.Medium => "中",
        FindingSeverity.Low => "低",
        _ => "提示"
    };

    public string SeverityKey => Severity.ToString().ToLowerInvariant();
}

public sealed class NetworkAdapterInfo
{
    public string Id { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public string TypeText { get; set; } = string.Empty;
    public string StatusText { get; set; } = string.Empty;
    public string MacAddress { get; set; } = string.Empty;
    public string Ipv4 { get; set; } = string.Empty;
    public string Ipv6 { get; set; } = string.Empty;
    public string Gateway { get; set; } = string.Empty;
    public string Dns { get; set; } = string.Empty;
    public string SpeedText { get; set; } = string.Empty;
    public int InterfaceIndex { get; set; }
    public bool IsUp { get; set; }
    public bool IsVpn { get; set; }
    public bool IsVirtual { get; set; }
    public bool IsSystemTunnel { get; set; }
    public bool IsLoopback { get; set; }
    public string Category { get; set; } = string.Empty;
    public string StateKey { get; set; } = "idle";
}

public sealed class RouteInfo
{
    public string Destination { get; set; } = string.Empty;
    public string Mask { get; set; } = string.Empty;
    public string Gateway { get; set; } = string.Empty;
    public string InterfaceName { get; set; } = string.Empty;
    public int InterfaceIndex { get; set; }
    public int Metric { get; set; }
    public int PrefixLength { get; set; }
    public bool IsDefault { get; set; }
    public bool IsVpnInterface { get; set; }
    public string DestinationCidr => IsDefault ? "0.0.0.0/0" : $"{Destination}/{PrefixLength}";
    public string Display => $"{DestinationCidr}  →  {Gateway}";
}

public sealed class TcpConnectionInfo
{
    public string Protocol { get; set; } = "TCP";
    public string LocalAddress { get; set; } = string.Empty;
    public int LocalPort { get; set; }
    public string RemoteAddress { get; set; } = string.Empty;
    public int RemotePort { get; set; }
    public string State { get; set; } = string.Empty;
    public string StateText { get; set; } = string.Empty;
    public int ProcessId { get; set; }
    public string ProcessName { get; set; } = string.Empty;
    public string ProcessPath { get; set; } = string.Empty;
    public bool IsProxyRelated { get; set; }
    public bool IsSuspiciousPort { get; set; }
    public string Tag { get; set; } = string.Empty;
    public bool IsListening => State.Equals("LISTEN", StringComparison.OrdinalIgnoreCase);
    public string LocalEndpoint => LocalPort == 0 ? LocalAddress : $"{LocalAddress}:{LocalPort}";
    public string RemoteEndpoint => RemotePort == 0 ? "*" : $"{RemoteAddress}:{RemotePort}";
    public string PidText => ProcessId.ToString();
    public string ProcessInitial => string.IsNullOrWhiteSpace(ProcessName) ? "?" : ProcessName[..1].ToUpperInvariant();
    public bool HasTag => !string.IsNullOrWhiteSpace(Tag);
}

public sealed class ProxyClientInfo
{
    public string Name { get; set; } = string.Empty;
    public string ProcessName { get; set; } = string.Empty;
    public string Category { get; set; } = string.Empty;
    public int ProcessId { get; set; }
    public string ProcessPath { get; set; } = string.Empty;
    public string Role { get; set; } = string.Empty;
    public string DisplayProcess => $"{ProcessName}.exe · PID {ProcessId}";
    public string CategoryKey { get; set; } = "proxy";
    public bool IsVpn => CategoryKey is "vpn" or "mesh" or "corporate";
}

public sealed class ProxyEnvironmentVariable
{
    public string Name { get; set; } = string.Empty;
    public string Value { get; set; } = string.Empty;
}

public sealed class ProxySettingsInfo
{
    public bool WinInetEnabled { get; set; }
    public bool AutoDetect { get; set; }
    public bool PacConfigured { get; set; }
    public string WinInetServer { get; set; } = string.Empty;
    public string Bypass { get; set; } = string.Empty;
    public string PacUrl { get; set; } = string.Empty;
    public bool WinHttpConfigured { get; set; }
    public string WinHttpServer { get; set; } = string.Empty;
    public string WinHttpBypass { get; set; } = string.Empty;
    public List<ProxyEnvironmentVariable> EnvironmentVariables { get; set; } = new();

    public bool AnyConfigured =>
        WinInetEnabled || PacConfigured || WinHttpConfigured || EnvironmentVariables.Count > 0;

    public string Summary
    {
        get
        {
            if (WinInetEnabled) return $"系统代理 {WinInetServer}";
            if (PacConfigured) return "PAC 自动代理";
            if (WinHttpConfigured) return $"WinHTTP {WinHttpServer}";
            if (EnvironmentVariables.Count > 0) return "代理环境变量";
            return "未发现系统代理配置";
        }
    }
}

public sealed class DnsServerInfo
{
    public string Address { get; set; } = string.Empty;
    public string InterfaceName { get; set; } = string.Empty;
    public bool IsVpnInterface { get; set; }
}

public sealed class PublicEgressInfo
{
    public bool Checked { get; set; }
    public bool Success { get; set; }
    public string Ip { get; set; } = string.Empty;
    public string CountryCode { get; set; } = string.Empty;
    public string CountryName { get; set; } = string.Empty;
    public string City { get; set; } = string.Empty;
    public string Region { get; set; } = string.Empty;
    public string Isp { get; set; } = string.Empty;
    public string Org { get; set; } = string.Empty;
    public string Asn { get; set; } = string.Empty;
    public string Colo { get; set; } = string.Empty;
    public string Warp { get; set; } = string.Empty;
    public bool IsProxy { get; set; }
    public bool IsVpn { get; set; }
    public bool IsTor { get; set; }
    public bool IsDatacenter { get; set; }
    public string Error { get; set; } = string.Empty;
    public DateTime CheckedAt { get; set; }
    public long LatencyMs { get; set; }
    public string LocationText => string.Join(" · ", new[] { CountryName, Region, City }.Where(x => !string.IsNullOrWhiteSpace(x)));
    public string NetworkText => string.IsNullOrWhiteSpace(Org) ? Isp : Org;
}

public sealed class MonitoringSnapshot
{
    public DateTime Timestamp { get; set; } = DateTime.Now;
    public int ExposureScore { get; set; }
    public string RiskKey { get; set; } = "safe";
    public string RiskTitle { get; set; } = "环境清澈";
    public string RiskDescription { get; set; } = "未发现本地 VPN 或代理活动。";
    public bool VpnDetected { get; set; }
    public bool ProxyDetected { get; set; }
    public bool EgressProxyDetected { get; set; }
    public List<DetectionFinding> Findings { get; set; } = new();
    public List<NetworkAdapterInfo> Adapters { get; set; } = new();
    public List<RouteInfo> Routes { get; set; } = new();
    public List<TcpConnectionInfo> Connections { get; set; } = new();
    public List<ProxyClientInfo> ProxyClients { get; set; } = new();
    public List<DnsServerInfo> DnsServers { get; set; } = new();
    public List<string> Warnings { get; set; } = new();
    public ProxySettingsInfo ProxySettings { get; set; } = new();
    public PublicEgressInfo? PublicEgress { get; set; }

    public int VpnAdapterCount { get; set; }
    public int ProxyClientCount { get; set; }
    public int EstablishedCount { get; set; }
    public int ListeningCount { get; set; }
    public int SuspiciousConnectionCount { get; set; }
    public int ActiveAdapterCount { get; set; }
    public int DefaultRouteVpnCount { get; set; }
    public bool VpnDefaultRoute { get; set; }
    public bool VpnSplitTunnel { get; set; }
    public string DefaultAdapterName { get; set; } = "—";
    public string DefaultGateway { get; set; } = "—";
    public string DefaultInterfaceIp { get; set; } = "—";
    public string DnsSummary { get; set; } = "—";
    public string PrimaryDns { get; set; } = "—";
    public string NetworkSummary { get; set; } = "—";
    public double DownloadRate { get; set; }
    public double UploadRate { get; set; }
    public double SessionDownloaded { get; set; }
    public double SessionUploaded { get; set; }
    public string MonitorUptime { get; set; } = "0 分钟";
    public string AdapterNames { get; set; } = string.Empty;

    public int HighSeverityCount => Findings.Count(x => x.Severity >= FindingSeverity.High);
    public bool HasFindings => Findings.Count > 0;
    public bool HasVpnAdapters => VpnAdapterCount > 0;
    public string EstablishedText => EstablishedCount.ToString("N0");
    public string ListeningText => ListeningCount.ToString("N0");
    public string RiskScoreText => ExposureScore.ToString();
}
