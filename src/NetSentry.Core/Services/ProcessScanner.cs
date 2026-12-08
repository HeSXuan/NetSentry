using System.Diagnostics;
using System.Runtime.InteropServices;
using NetSentry.Core.Models;

namespace NetSentry.Core.Services;

public sealed class ProcessScanResult
{
    public Dictionary<int, string> Names { get; } = new();
    public Dictionary<int, string> Paths { get; } = new();
    public List<ProxyClientInfo> Clients { get; } = new();
}

/// <summary>
/// Read-only process inventory. It recognises common proxy, VPN and tunnelling
/// clients by executable name; no process is started, stopped or modified.
/// </summary>
public static class ProcessScanner
{
    private sealed record Rule(string DisplayName, string Category, string CategoryKey, string Role, string[] ProcessNames);

    private static readonly Dictionary<string, Rule> Rules = BuildRules();

    public static ProcessScanResult Scan()
    {
        var result = new ProcessScanResult();
        Process[] processes;
        try
        {
            processes = Process.GetProcesses();
        }
        catch (Exception ex)
        {
            AppPaths.LogError("Process.Scan", ex);
            return result;
        }

        foreach (var process in processes)
        {
            try
            {
                var processName = process.ProcessName.Trim();
                if (string.IsNullOrWhiteSpace(processName))
                {
                    continue;
                }

                result.Names[process.Id] = processName;
                var key = processName.ToLowerInvariant();
                if (!Rules.TryGetValue(key, out var rule))
                {
                    continue;
                }

                var path = string.Empty;
                try
                {
                    path = process.MainModule?.FileName ?? string.Empty;
                }
                catch
                {
                    // Elevated or protected processes do not expose their path.
                }

                if (!string.IsNullOrWhiteSpace(path))
                {
                    result.Paths[process.Id] = path;
                }

                result.Clients.Add(new ProxyClientInfo
                {
                    Name = rule.DisplayName,
                    ProcessName = processName,
                    Category = rule.Category,
                    CategoryKey = rule.CategoryKey,
                    Role = rule.Role,
                    ProcessId = process.Id,
                    ProcessPath = path
                });
            }
            catch
            {
                // A process can exit between enumeration and inspection.
            }
            finally
            {
                process.Dispose();
            }
        }

        // Process.GetProcesses can be restricted in sandboxed / limited tokens.
        // The Toolhelp snapshot is a read-only fallback for process names.
        var knownPids = result.Clients.Select(c => c.ProcessId).ToHashSet();
        foreach (var entry in EnumerateToolhelp())
        {
            if (string.IsNullOrWhiteSpace(entry.Name) || entry.ProcessId <= 0)
            {
                continue;
            }

            result.Names.TryAdd(entry.ProcessId, entry.Name);
            var key = entry.Name.ToLowerInvariant();
            if (!Rules.TryGetValue(key, out var rule) || !knownPids.Add(entry.ProcessId))
            {
                continue;
            }

            result.Clients.Add(new ProxyClientInfo
            {
                Name = rule.DisplayName,
                ProcessName = entry.Name,
                Category = rule.Category,
                CategoryKey = rule.CategoryKey,
                Role = rule.Role,
                ProcessId = entry.ProcessId
            });
        }

        foreach (var item in result.Clients)
        {
            if (string.IsNullOrWhiteSpace(item.ProcessPath) && result.Paths.TryGetValue(item.ProcessId, out var path))
            {
                item.ProcessPath = path;
            }
        }

        result.Clients.Sort((a, b) =>
        {
            var category = string.Compare(a.Category, b.Category, StringComparison.CurrentCulture);
            return category != 0 ? category : string.Compare(a.Name, b.Name, StringComparison.CurrentCulture);
        });

        return result;
    }

    private static IEnumerable<(int ProcessId, string Name)> EnumerateToolhelp()
    {
        var snapshot = CreateToolhelp32Snapshot(Th32csSnapProcess, 0);
        if (snapshot == IntPtr.Zero || snapshot == new IntPtr(-1))
        {
            yield break;
        }

        try
        {
            var entry = new ProcessEntry32W { dwSize = (uint)Marshal.SizeOf<ProcessEntry32W>() };
            if (!Process32FirstW(snapshot, ref entry))
            {
                yield break;
            }

            var count = 0;
            do
            {
                var name = (entry.szExeFile ?? string.Empty).Trim();
                if (name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                {
                    name = name[..^4];
                }

                yield return (unchecked((int)entry.th32ProcessID), name);
                entry.dwSize = (uint)Marshal.SizeOf<ProcessEntry32W>();
                count++;
            }
            while (count < 4096 && Process32NextW(snapshot, ref entry));
        }
        finally
        {
            CloseHandle(snapshot);
        }
    }

    private const uint Th32csSnapProcess = 0x00000002;

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr CreateToolhelp32Snapshot(uint flags, uint processId);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool Process32FirstW(IntPtr snapshot, ref ProcessEntry32W entry);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool Process32NextW(IntPtr snapshot, ref ProcessEntry32W entry);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CloseHandle(IntPtr handle);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct ProcessEntry32W
    {
        public uint dwSize;
        public uint cntUsage;
        public uint th32ProcessID;
        public IntPtr th32DefaultHeapID;
        public uint th32ModuleID;
        public uint cntThreads;
        public uint th32ParentProcessID;
        public int pcPriClassBase;
        public uint dwFlags;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)]
        public string szExeFile;
    }

    private static Dictionary<string, Rule> BuildRules()
    {
        var rules = new List<Rule>();
        void Add(string display, string category, string key, string role, params string[] names) =>
            rules.Add(new Rule(display, category, key, role, names));

        // Local proxy cores and clients.
        Add("Clash", "代理客户端", "proxy", "本地代理核心", "clash");
        Add("Clash Verge", "代理客户端", "proxy", "代理图形客户端", "clash-verge", "clash-verge-service", "clash-verge-rev");
        Add("Clash Meta / Mihomo", "代理客户端", "proxy", "本地代理核心", "clash-meta", "mihomo", "mihomo-alpha", "verge-mihomo");
        Add("Clash for Windows", "代理客户端", "proxy", "代理图形客户端", "clash for windows", "clashwinui");
        Add("FlClash", "代理客户端", "proxy", "代理图形客户端", "flclash");
        Add("v2rayN", "代理客户端", "proxy", "代理图形客户端", "v2rayn", "v2ray");
        Add("Xray", "代理客户端", "proxy", "本地代理核心", "xray", "xray-core");
        Add("sing-box", "代理客户端", "proxy", "本地代理核心", "sing-box", "singbox");
        Add("Shadowsocks", "代理客户端", "proxy", "本地代理核心", "shadowsocks", "ss-local", "shadowsocksr", "ssr", "ssservice");
        Add("Trojan", "代理客户端", "proxy", "本地代理核心", "trojan", "trojan-go", "trojanqt5");
        Add("NekoRay / NekoBox", "代理客户端", "proxy", "代理图形客户端", "nekoray", "nekobox");
        Add("Hysteria", "代理客户端", "proxy", "本地代理核心", "hysteria", "hysteria2");
        Add("Hiddify", "代理客户端", "proxy", "代理图形客户端", "hiddify", "hiddifyclash");
        Add("Karing", "代理客户端", "proxy", "代理图形客户端", "karing");
        Add("Matsuri", "代理客户端", "proxy", "代理图形客户端", "matsuri");
        Add("SSTap", "代理客户端", "proxy", "游戏代理客户端", "sstap");
        Add("TUIC", "代理客户端", "proxy", "本地代理核心", "tuic", "tuic-client");
        Add("NaiveProxy", "代理客户端", "proxy", "本地代理核心", "naive", "naiveproxy");
        Add("Netch", "代理客户端", "proxy", "代理图形客户端", "netch");
        Add("Proxifier", "代理工具", "proxy", "强制代理转发", "proxifier", "proxifier64");
        Add("Privoxy", "代理工具", "proxy", "本地 HTTP 代理", "privoxy");
        Add("Gost", "代理工具", "proxy", "隧道代理", "gost");
        Add("Brook", "代理工具", "proxy", "隧道代理", "brook");
        Add("3proxy", "代理工具", "proxy", "本地代理服务", "3proxy");
        Add("Squid", "代理工具", "proxy", "本地代理服务", "squid");

        // Debugging proxies can also carry normal traffic.
        Add("Fiddler", "调试代理", "debug", "HTTP 调试代理", "fiddler", "fiddler everywhere");
        Add("Charles", "调试代理", "debug", "HTTP 调试代理", "charles");
        Add("Burp Suite", "调试代理", "debug", "HTTP 调试代理", "burp", "burpsuite");
        Add("mitmproxy", "调试代理", "debug", "HTTP 调试代理", "mitmproxy", "mitmdump", "mitmweb");
        Add("Whistle", "调试代理", "debug", "HTTP 调试代理", "whistle");

        // VPN and overlay networks.
        Add("OpenVPN", "VPN 客户端", "vpn", "VPN 隧道客户端", "openvpn", "openvpn-gui", "openvpnconnect", "openvpn-connect", "ovpnconnector");
        Add("WireGuard", "VPN 客户端", "vpn", "WireGuard 隧道", "wireguard", "wireguard-go", "wg", "wg-quick");
        Add("SoftEther VPN", "VPN 客户端", "vpn", "VPN 隧道客户端", "softether", "vpnclient", "vpncmgr", "vpncmd");
        Add("NordVPN", "VPN 客户端", "vpn", "商业 VPN 客户端", "nordvpn", "nordlynx");
        Add("ExpressVPN", "VPN 客户端", "vpn", "商业 VPN 客户端", "expressvpn", "expressvpnservice");
        Add("Surfshark", "VPN 客户端", "vpn", "商业 VPN 客户端", "surfshark", "surfsharkservice");
        Add("Proton VPN", "VPN 客户端", "vpn", "商业 VPN 客户端", "protonvpn", "protonvpn-service", "protonvpnclient");
        Add("Mullvad VPN", "VPN 客户端", "vpn", "商业 VPN 客户端", "mullvad", "mullvad-daemon", "mullvad-gui");
        Add("Windscribe", "VPN 客户端", "vpn", "商业 VPN 客户端", "windscribe", "windscribeservice");
        Add("CyberGhost", "VPN 客户端", "vpn", "商业 VPN 客户端", "cyberghost", "cyberghostservice");
        Add("IPVanish", "VPN 客户端", "vpn", "商业 VPN 客户端", "ipvanish");
        Add("Private Internet Access", "VPN 客户端", "vpn", "商业 VPN 客户端", "pia", "privateinternetaccess", "piamanager");
        Add("Hotspot Shield", "VPN 客户端", "vpn", "商业 VPN 客户端", "hotspotshield", "hss");
        Add("Betternet", "VPN 客户端", "vpn", "商业 VPN 客户端", "betternet");
        Add("TunnelBear", "VPN 客户端", "vpn", "商业 VPN 客户端", "tunnelbear");
        Add("Cloudflare WARP", "VPN 客户端", "vpn", "WARP 安全出口", "warp-svc", "cloudflare warp", "warp");
        Add("Tailscale", "组网 VPN", "mesh", "点对点组网隧道", "tailscale", "tailscaled");
        Add("ZeroTier", "组网 VPN", "mesh", "点对点组网隧道", "zerotier-one", "zerotier");
        Add("Hamachi", "组网 VPN", "mesh", "点对点组网隧道", "hamachi", "logmein");
        Add("Radmin VPN", "组网 VPN", "mesh", "点对点组网隧道", "radminvpn");
        Add("NetBird", "组网 VPN", "mesh", "点对点组网隧道", "netbird", "netbird-ui");
        Add("Twingate", "组网 VPN", "mesh", "点对点组网隧道", "twingate", "twingated");
        Add("OpenConnect", "VPN 客户端", "vpn", "SSL VPN 客户端", "openconnect", "openconnect-gui");
        Add("深信服 EasyConnect", "企业 VPN", "corporate", "企业远程接入", "easyconnect", "sangfor", "atrust");
        Add("Cisco AnyConnect", "企业 VPN", "corporate", "企业远程接入", "anyconnect", "vpnui", "vpnagent", "csc_ui", "csc_win");
        Add("Palo Alto GlobalProtect", "企业 VPN", "corporate", "企业远程接入", "globalprotect", "pangps");
        Add("Fortinet FortiClient", "企业 VPN", "corporate", "企业远程接入", "forticlient", "fortissl");
        Add("Pulse Secure", "企业 VPN", "corporate", "企业远程接入", "pulsesecure", "pulse");
        Add("Zscaler", "企业代理", "corporate", "企业安全代理", "zscaler", "zsatunnel");
        Add("Netskope", "企业代理", "corporate", "企业安全代理", "netskope", "stagent");

        // Anonymity networks.
        Add("Tor", "匿名网络", "anonym", "Tor 匿名代理", "tor");
        Add("Psiphon", "匿名网络", "anonym", "匿名代理客户端", "psiphon", "psiphon3");
        Add("Lantern", "匿名网络", "anonym", "匿名代理客户端", "lantern");

        // Game / network accelerators use local proxy tunnels as well.
        Add("网易 UU 加速器", "网络加速器", "booster", "游戏流量代理", "uu", "uugamebooster", "uubooster");
        Add("雷神加速器", "网络加速器", "booster", "游戏流量代理", "leigod", "leigodbooster");
        Add("迅游加速器", "网络加速器", "booster", "游戏流量代理", "xunyou");

        var dictionary = new Dictionary<string, Rule>(StringComparer.OrdinalIgnoreCase);
        foreach (var rule in rules)
        {
            foreach (var name in rule.ProcessNames)
            {
                dictionary[name.ToLowerInvariant()] = rule;
            }
        }

        return dictionary;
    }
}
