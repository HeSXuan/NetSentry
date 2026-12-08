using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using NetSentry.Core.Models;

namespace NetSentry.Core.Services;

public static class NetworkAdapterReader
{
    private static readonly string[] VpnKeywords =
    {
        "vpn", "tap-windows", "tap adapter", "openvpn", "wireguard", "wintun",
        "tailscale", "zerotier", "hamachi", "softether", "nordlynx", "mullvad",
        "cloudflare warp", "warp", "proton", "sstp", "l2tp", "pptp", "ikev2",
        "ipsec", "anyconnect", "globalprotect", "fortinet", "fortissl",
        "pulse secure", "check point", "juniper", "sangfor", "easyconnect",
        "深信服", "atrust", "zscaler", "netskope", "data channel offload",
        "wan miniport", "ppp", " Dial-Up", "vpn client"
    };

    private static readonly string[] VirtualKeywords =
    {
        "hyper-v", "vethernet", "vmware", "virtualbox", "virtual", "docker",
        "wsl", "npcap", "loopback", "bluetooth", "pseudo-interface",
        "microsoft wi-fi direct", "host-only"
    };

    public static List<NetworkAdapterInfo> Read()
    {
        var result = new List<NetworkAdapterInfo>();
        NetworkInterface[] interfaces;
        try
        {
            interfaces = NetworkInterface.GetAllNetworkInterfaces();
        }
        catch (Exception ex)
        {
            AppPaths.LogError("Adapter.Read", ex);
            return result;
        }

        foreach (var ni in interfaces)
        {
            try
            {
                var descriptor = $"{ni.Name} {ni.Description}".ToLowerInvariant();
                var type = ni.NetworkInterfaceType;
                var isLoopback = type == NetworkInterfaceType.Loopback || ni.Name.Contains("Loopback", StringComparison.OrdinalIgnoreCase);
                var isSystemTunnel = descriptor.Contains("teredo") || descriptor.Contains("isatap") ||
                                     descriptor.Contains("6to4") || descriptor.Contains("iphttpsinterface");
                var isVpnKeyword = VpnKeywords.Any(k => descriptor.Contains(k.ToLowerInvariant()));
                var isVirtual = VirtualKeywords.Any(k => descriptor.Contains(k));
                var isVpn = !isLoopback && !isSystemTunnel &&
                            (type is NetworkInterfaceType.Ppp or NetworkInterfaceType.Tunnel || isVpnKeyword);
                var isUp = ni.OperationalStatus == OperationalStatus.Up && !isLoopback;

                var props = ni.GetIPProperties();
                var ipv4 = props.UnicastAddresses
                    .FirstOrDefault(a => a.Address.AddressFamily == AddressFamily.InterNetwork);
                var ipv6 = props.UnicastAddresses
                    .FirstOrDefault(a => a.Address.AddressFamily == AddressFamily.InterNetworkV6 &&
                                         !a.Address.IsIPv6LinkLocal);
                var gateway = props.GatewayAddresses
                    .FirstOrDefault(g => g.Address.AddressFamily == AddressFamily.InterNetwork &&
                                         !g.Address.Equals(IPAddress.Any));
                var dns = props.DnsAddresses
                    .Where(a => a.AddressFamily is AddressFamily.InterNetwork or AddressFamily.InterNetworkV6)
                    .Select(a => a.ToString())
                    .Distinct()
                    .ToList();

                var item = new NetworkAdapterInfo
                {
                    Id = ni.Id,
                    Name = ni.Name,
                    Description = ni.Description,
                    TypeText = GetTypeText(type),
                    StatusText = GetStatusText(ni.OperationalStatus),
                    MacAddress = FormatMac(ni.GetPhysicalAddress()),
                    Ipv4 = ipv4?.Address.ToString() ?? "—",
                    Ipv6 = ipv6?.Address.ToString() ?? "—",
                    Gateway = gateway?.Address.ToString() ?? "—",
                    Dns = dns.Count == 0 ? "—" : string.Join(", ", dns),
                    SpeedText = FormatSpeed(ni.Speed),
                    InterfaceIndex = SafeInterfaceIndex(props),
                    IsUp = isUp,
                    IsVpn = isVpn,
                    IsVirtual = isVirtual,
                    IsSystemTunnel = isSystemTunnel,
                    IsLoopback = isLoopback,
                    Category = isSystemTunnel ? "系统隧道" : isVpn ? "VPN 隧道" : isLoopback ? "回环" : isVirtual ? "虚拟网卡" : type == NetworkInterfaceType.Wireless80211 ? "无线网卡" : "物理网卡",
                    StateKey = isUp && isVpn ? "vpn" : isSystemTunnel ? "system" : isVirtual ? "virtual" : isUp ? "active" : "idle"
                };

                result.Add(item);
            }
            catch (Exception ex)
            {
                AppPaths.LogError("Adapter.ReadOne", ex);
            }
        }

        return result
            .OrderByDescending(x => x.IsVpn && x.IsUp)
            .ThenByDescending(x => x.IsUp)
            .ThenBy(x => x.IsVirtual)
            .ThenBy(x => x.Name)
            .ToList();
    }

    private static int SafeInterfaceIndex(IPInterfaceProperties props)
    {
        try
        {
            return props.GetIPv4Properties()?.Index ?? 0;
        }
        catch
        {
            return 0;
        }
    }

    private static string FormatMac(PhysicalAddress address)
    {
        var bytes = address.GetAddressBytes();
        return bytes.Length == 0 ? "—" : string.Join(":", bytes.Select(b => b.ToString("X2")));
    }

    private static string FormatSpeed(long bitsPerSecond)
    {
        if (bitsPerSecond <= 0)
        {
            return "—";
        }

        var mbps = bitsPerSecond / 1_000_000d;
        return mbps >= 1000 ? $"{mbps / 1000:0.#} Gbps" : $"{mbps:0} Mbps";
    }

    private static string GetStatusText(OperationalStatus status) => status switch
    {
        OperationalStatus.Up => "已连接",
        OperationalStatus.Down => "已断开",
        OperationalStatus.Dormant => "休眠",
        OperationalStatus.NotPresent => "不存在",
        OperationalStatus.LowerLayerDown => "底层断开",
        _ => status.ToString()
    };

    private static string GetTypeText(NetworkInterfaceType type) => type switch
    {
        NetworkInterfaceType.Ethernet => "以太网",
        NetworkInterfaceType.GigabitEthernet => "千兆以太网",
        NetworkInterfaceType.Wireless80211 => "Wi-Fi",
        NetworkInterfaceType.Ppp => "PPP / 拨号",
        NetworkInterfaceType.Tunnel => "隧道",
        NetworkInterfaceType.Loopback => "回环",
        NetworkInterfaceType.Wwanpp => "移动宽带",
        NetworkInterfaceType.Wwanpp2 => "移动宽带",
        _ => type.ToString()
    };
}
