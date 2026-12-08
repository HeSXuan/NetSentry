using NetSentry.Core.Models;

namespace NetSentry.Core.Services;

/// <summary>
/// Converts raw observations into explainable, read-only findings. Scores are a
/// visibility indicator, not a verdict about the user's intent.
/// </summary>
public static class DetectionEngine
{
    public static void Evaluate(MonitoringSnapshot snapshot)
    {
        var findings = new List<DetectionFinding>();
        var activeVpn = snapshot.Adapters
            .Where(a => a.IsVpn && a.IsUp && !a.IsSystemTunnel)
            .ToList();
        var vpnClients = snapshot.ProxyClients.Where(c => c.IsVpn).ToList();
        var proxyClients = snapshot.ProxyClients.Where(c => !c.IsVpn).ToList();
        var egress = snapshot.PublicEgress;
        var warpEnabled = egress?.Warp is not null &&
                          (egress.Warp.Equals("on", StringComparison.OrdinalIgnoreCase) ||
                           egress.Warp.Equals("plus", StringComparison.OrdinalIgnoreCase));
        var systemTunnels = snapshot.Adapters.Where(a => a.IsSystemTunnel && a.IsUp).ToList();

        var vpnDetected = activeVpn.Count > 0 || snapshot.VpnDefaultRoute || egress?.IsVpn == true;
        var proxyDetected = false;
        var egressProxy = egress is { Success: true } && (egress.IsProxy || egress.IsTor || warpEnabled);

        if (activeVpn.Count > 0)
        {
            findings.Add(new DetectionFinding
            {
                Code = "vpn.adapter.active",
                Category = "VPN 隧道",
                Title = "检测到活动的 VPN 隧道",
                Description = "系统存在已连接的 VPN/隧道网卡。VPN 会改变部分或全部流量的出口路径。",
                Evidence = string.Join("、", activeVpn.Select(a => $"{a.Name} ({a.Ipv4})")),
                Severity = FindingSeverity.High,
                Score = 30
            });
        }

        if (snapshot.VpnDefaultRoute)
        {
            findings.Add(new DetectionFinding
            {
                Code = "vpn.route.default",
                Category = "路由",
                Title = "默认流量正在经过 VPN",
                Description = "IPv4 默认路由指向 VPN 隧道网卡，说明互联网流量可能被整体转发。",
                Evidence = $"{snapshot.DefaultAdapterName} · 网关 {snapshot.DefaultGateway}",
                Severity = FindingSeverity.High,
                Score = 24
            });
        }
        else if (activeVpn.Count > 0)
        {
            findings.Add(new DetectionFinding
            {
                Code = "vpn.route.split",
                Category = "路由",
                Title = "VPN 已连接，但默认路由未经过 VPN",
                Description = "检测到活动隧道，但主默认路由仍指向其他网卡，可能处于分流模式或按规则路由。",
                Evidence = $"默认网卡：{snapshot.DefaultAdapterName}",
                Severity = FindingSeverity.Info,
                Score = 0
            });
        }

        if (proxyClients.Count > 0)
        {
            proxyDetected = true;
            findings.Add(new DetectionFinding
            {
                Code = "proxy.process",
                Category = "代理程序",
                Title = "代理客户端正在运行",
                Description = "检测到常见的代理、调试代理或转发工具。它们通常会在本机开启代理端口。",
                Evidence = string.Join("、", proxyClients.Select(c => $"{c.Name} (PID {c.ProcessId})")),
                Severity = FindingSeverity.High,
                Score = 26
            });
        }

        if (vpnClients.Count > 0 && activeVpn.Count == 0)
        {
            findings.Add(new DetectionFinding
            {
                Code = "vpn.process.idle",
                Category = "VPN 程序",
                Title = "VPN 客户端正在运行",
                Description = "发现 VPN/组网客户端进程，但当前没有检测到活动隧道，可能尚未连接或已断开。",
                Evidence = string.Join("、", vpnClients.Select(c => $"{c.Name} (PID {c.ProcessId})")),
                Severity = FindingSeverity.Low,
                Score = 6
            });
        }

        if (snapshot.ProxySettings.WinInetEnabled)
        {
            proxyDetected = true;
            findings.Add(new DetectionFinding
            {
                Code = "proxy.system.wininet",
                Category = "系统代理",
                Title = "Windows 系统代理已启用",
                Description = "浏览器和遵循系统代理设置的应用可能正在通过指定代理服务器访问网络。",
                Evidence = $"代理服务器：{snapshot.ProxySettings.WinInetServer}",
                Severity = FindingSeverity.High,
                Score = 24
            });
        }

        if (snapshot.ProxySettings.PacConfigured)
        {
            proxyDetected = true;
            findings.Add(new DetectionFinding
            {
                Code = "proxy.system.pac",
                Category = "系统代理",
                Title = "已配置 PAC 自动代理",
                Description = "系统会自动下载并执行代理规则脚本，按目标地址决定是否走代理。",
                Evidence = snapshot.ProxySettings.PacUrl,
                Severity = FindingSeverity.Medium,
                Score = 14
            });
        }

        if (snapshot.ProxySettings.AutoDetect && !snapshot.ProxySettings.PacConfigured)
        {
            findings.Add(new DetectionFinding
            {
                Code = "proxy.system.autodetect",
                Category = "系统代理",
                Title = "已启用自动检测代理设置",
                Description = "Windows 会自动发现网络中的代理配置。当前无法确认是否实际命中代理。",
                Evidence = "WinINET 自动检测已开启",
                Severity = FindingSeverity.Low,
                Score = 4
            });
        }

        if (snapshot.ProxySettings.WinHttpConfigured)
        {
            proxyDetected = true;
            findings.Add(new DetectionFinding
            {
                Code = "proxy.system.winhttp",
                Category = "系统代理",
                Title = "WinHTTP 代理已配置",
                Description = "Windows 服务、更新程序及部分后台组件会通过 WinHTTP 代理访问网络。",
                Evidence = $"WinHTTP：{snapshot.ProxySettings.WinHttpServer}",
                Severity = FindingSeverity.Medium,
                Score = 10
            });
        }

        if (snapshot.ProxySettings.EnvironmentVariables.Count > 0)
        {
            proxyDetected = true;
            findings.Add(new DetectionFinding
            {
                Code = "proxy.environment",
                Category = "环境变量",
                Title = "检测到代理环境变量",
                Description = "命令行程序、开发工具和部分应用会读取 HTTP_PROXY 等变量，并自动使用代理。",
                Evidence = string.Join("、", snapshot.ProxySettings.EnvironmentVariables.Select(x => $"{x.Name}={x.Value}")),
                Severity = FindingSeverity.Low,
                Score = 5
            });
        }

        var proxyListeners = snapshot.Connections
            .Where(c => c.IsSuspiciousPort && c.IsListening)
            .GroupBy(c => new { c.LocalPort, c.ProcessId })
            .Select(g => g.First())
            .ToList();
        if (proxyListeners.Count > 0)
        {
            proxyDetected = true;
            findings.Add(new DetectionFinding
            {
                Code = "proxy.port.listen",
                Category = "本地端口",
                Title = "本机常见代理端口正在监听",
                Description = "检测到典型代理端口处于监听状态，其他程序可能将流量转发给该端口。",
                Evidence = string.Join("、", proxyListeners.Take(5).Select(c => $"{(string.IsNullOrWhiteSpace(c.ProcessName) ? "未知程序" : c.ProcessName)} · 端口 {c.LocalPort}")),
                Severity = FindingSeverity.Medium,
                Score = 15
            });
        }

        if (snapshot.DnsServers.Any(d => d.IsVpnInterface))
        {
            findings.Add(new DetectionFinding
            {
                Code = "dns.vpn",
                Category = "DNS",
                Title = "DNS 解析经由 VPN 网卡",
                Description = "活动 VPN 网卡配置了 DNS 服务器，域名解析请求可能通过隧道发出。",
                Evidence = string.Join("、", snapshot.DnsServers.Where(d => d.IsVpnInterface).Select(d => $"{d.Address} @ {d.InterfaceName}")),
                Severity = FindingSeverity.Low,
                Score = 3
            });
        }

        if (egress is { Success: true })
        {
            if (warpEnabled || egress.IsTor)
            {
                proxyDetected = true;
                findings.Add(new DetectionFinding
                {
                    Code = "egress.warp",
                    Category = "公网出口",
                    Title = egress.IsTor ? "公网出口为 Tor 网络" : "公网出口为 Cloudflare WARP",
                    Description = "对外访问时使用的公网出口具有匿名网络或 WARP 隧道特征。",
                    Evidence = $"{egress.Ip} · {egress.LocationText} · WARP={egress.Warp}",
                    Severity = FindingSeverity.High,
                    Score = 24
                });
            }

            if (egress.IsProxy)
            {
                proxyDetected = true;
                findings.Add(new DetectionFinding
                {
                    Code = "egress.proxy",
                    Category = "公网出口",
                    Title = "公网出口被识别为代理/VPN",
                    Description = "出口 IP 被公开数据库标记为代理、VPN 或托管网络出口。",
                    Evidence = $"{egress.Ip} · {egress.NetworkText}",
                    Severity = FindingSeverity.High,
                    Score = 22
                });
            }

            if (egress.IsDatacenter && !egress.IsProxy)
            {
                findings.Add(new DetectionFinding
                {
                    Code = "egress.datacenter",
                    Category = "公网出口",
                    Title = "公网出口属于数据中心网络",
                    Description = "出口 IP 的归属为 IDC/云机房。企业出口或代理节点都可能出现该特征。",
                    Evidence = $"{egress.Ip} · {egress.NetworkText}",
                    Severity = FindingSeverity.Low,
                    Score = 4
                });
            }
        }

        if (systemTunnels.Count > 0)
        {
            findings.Add(new DetectionFinding
            {
                Code = "tunnel.system",
                Category = "系统隧道",
                Title = "系统隧道网卡处于活动状态",
                Description = "Teredo / ISATAP 等 Windows 内置隧道适配器正在工作，通常不是代理软件。",
                Evidence = string.Join("、", systemTunnels.Select(a => a.Name)),
                Severity = FindingSeverity.Info,
                Score = 0
            });
        }

        snapshot.Findings = findings
            .OrderByDescending(f => f.Severity)
            .ThenByDescending(f => f.Score)
            .ThenBy(f => f.Title, StringComparer.CurrentCulture)
            .ToList();
        snapshot.ExposureScore = Math.Min(100, findings.Sum(f => f.Score));
        snapshot.VpnDetected = vpnDetected;
        snapshot.ProxyDetected = proxyDetected;
        snapshot.EgressProxyDetected = egressProxy;
        snapshot.VpnSplitTunnel = activeVpn.Count > 0 && !snapshot.VpnDefaultRoute;
        snapshot.RiskKey = GetRiskKey(snapshot.ExposureScore);
        (snapshot.RiskTitle, snapshot.RiskDescription) = BuildRiskCopy(
            vpnDetected, proxyDetected, snapshot.ExposureScore, activeVpn.Count, proxyClients.Count, proxyListeners.Count);
    }

    private static string GetRiskKey(int score) => score switch
    {
        <= 0 => "safe",
        <= 24 => "low",
        <= 49 => "medium",
        <= 74 => "high",
        _ => "critical"
    };

    private static (string Title, string Description) BuildRiskCopy(
        bool vpn, bool proxy, int score, int vpnCount, int proxyCount, int listenerCount)
    {
        if (!vpn && !proxy && score == 0)
        {
            return ("环境清澈", "系统代理已关闭，未发现活动的 VPN 隧道、代理客户端或典型代理监听端口。");
        }

        if (!vpn && !proxy)
        {
            return ("发现网络工具线索", "发现少量网络工具或系统隧道特征，但尚未形成明确的代理转发链路。");
        }

        if (vpn && proxy)
        {
            var detail = $"发现 {vpnCount} 个活动 VPN 隧道，以及系统代理或代理程序特征";
            if (listenerCount > 0)
            {
                detail += $"，并有 {listenerCount} 个代理端口监听";
            }

            return ("VPN + 代理环境", detail + "。流量可能被多重转发；本工具只记录，不会更改连接。");
        }

        if (vpn)
        {
            return ("检测到 VPN 通道", $"发现 {vpnCount} 个活动 VPN 隧道，部分或全部流量可能正在经隧道转发。请确认连接由你本人或可信软件建立。");
        }

        return ("检测到代理活动", "检测到系统代理、代理程序或代理端口等特征。部分应用的网络流量可能正在经代理转发，请查看检测发现。");
    }
}
