namespace NetSentry.Core.Models;

public sealed class PingReplyInfo
{
    public int Sequence { get; set; }
    public string Address { get; set; } = string.Empty;
    public string HostName { get; set; } = string.Empty;
    public long RoundtripMs { get; set; }
    public int Ttl { get; set; }
    public int PacketSize { get; set; }
    public bool Success { get; set; }
    public string StatusText { get; set; } = string.Empty;
    public string TimeText => Success ? $"{RoundtripMs} ms" : "—";
    public string DisplayAddress => string.IsNullOrWhiteSpace(HostName) ||
                                    string.Equals(HostName, Address, StringComparison.OrdinalIgnoreCase)
        ? Address
        : $"{Address}  ({HostName})";
}

public sealed class PingSummary
{
    public string Target { get; set; } = string.Empty;
    public string Address { get; set; } = string.Empty;
    public string HostName { get; set; } = string.Empty;
    public bool Success { get; set; }
    public bool Cancelled { get; set; }
    public bool Continuous { get; set; }
    public int Sent { get; set; }
    public int Received { get; set; }
    public int Lost => Math.Max(0, Sent - Received);
    public double LossPercent => Sent == 0 ? 0 : Lost * 100d / Sent;
    public long MinMs { get; set; }
    public long MaxMs { get; set; }
    public long AverageMs { get; set; }
    public long TotalMs { get; set; }
    public int PacketSize { get; set; }
    public int Ttl { get; set; }
    public string Error { get; set; } = string.Empty;
    public List<PingReplyInfo> Replies { get; set; } = new();

    public string SummaryText
    {
        get
        {
            if (!string.IsNullOrWhiteSpace(Error))
            {
                return Error;
            }

            var prefix = Cancelled ? "已停止 · " : string.Empty;
            return $"{prefix}{Received}/{Sent} 收到 · 丢包 {LossPercent:0}% · 平均 {AverageMs} ms";
        }
    }
}

public sealed class LanSubnetInfo
{
    public string InterfaceName { get; set; } = string.Empty;
    public string LocalAddress { get; set; } = string.Empty;
    public string NetworkAddress { get; set; } = string.Empty;
    public int PrefixLength { get; set; }
    public int HostCount { get; set; }
    public string Gateway { get; set; } = string.Empty;
    public bool IsVirtual { get; set; }
    public string Cidr => $"{NetworkAddress}/{PrefixLength}";
    public string DisplayName => $"{Cidr} · {InterfaceName} · {HostCount} 个地址";
    public string ScopeText => $"{NetworkAddress}/{PrefixLength}";

    public override string ToString() => DisplayName;
}

public sealed class LanHostInfo
{
    public string IpAddress { get; set; } = string.Empty;
    public string HostName { get; set; } = "—";
    public string MacAddress { get; set; } = "—";
    public long LatencyMs { get; set; }
    public bool IsOnline { get; set; }
    public bool IsGateway { get; set; }
    public bool IsSelf { get; set; }
    public string StatusText => IsSelf ? "本机" : IsOnline ? "在线" : IsGateway ? "网关" : MacAddress != "—" ? "ARP 可见" : "无响应";
    public string LatencyText => IsOnline ? $"{LatencyMs} ms" : "—";
}

public sealed class LanScanProgress
{
    public int Scanned { get; set; }
    public int Total { get; set; }
    public int Online { get; set; }
    public int ArpOnly { get; set; }
    public string CurrentIp { get; set; } = string.Empty;
    public int Percent => Total == 0 ? 0 : (int)Math.Round(Scanned * 100d / Total);
}

public sealed class LanScanResult
{
    public LanSubnetInfo? Subnet { get; set; }
    public List<LanHostInfo> Hosts { get; set; } = new();
    public int Scanned { get; set; }
    public int Online { get; set; }
    public int ArpOnly { get; set; }
    public long DurationMs { get; set; }
    public string Error { get; set; } = string.Empty;
    public string SummaryText => string.IsNullOrWhiteSpace(Error)
        ? $"扫描 {Scanned} 个地址 · 在线 {Online} 台 · ARP 可见 {ArpOnly} 台 · {DurationMs} ms"
        : Error;
}
