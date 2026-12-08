using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using NetSentry.Core.Models;

namespace NetSentry.Core.Services;

/// <summary>
/// Bounded, user-triggered discovery of hosts in a private IPv4 subnet. The
/// scanner sends ICMP echo requests and reads the local ARP cache; it does not
/// change firewall, routes or remote hosts.
/// </summary>
public sealed class LanScanService
{
    private const int MaxHosts = 254;
    private const int PingTimeoutMs = 500;
    private const int ScanConcurrency = 64;
    private static readonly string[] VirtualKeywords =
    {
        "hyper-v", "vethernet", "vmware", "virtualbox", "virtual", "docker", "wsl", "loopback", "bluetooth"
    };

    public IReadOnlyList<LanSubnetInfo> GetSubnets()
    {
        var result = new List<LanSubnetInfo>();
        try
        {
            foreach (var adapter in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (adapter.OperationalStatus != OperationalStatus.Up ||
                    adapter.NetworkInterfaceType == NetworkInterfaceType.Loopback)
                {
                    continue;
                }

                IPInterfaceProperties properties;
                try
                {
                    properties = adapter.GetIPProperties();
                }
                catch
                {
                    continue;
                }

                var gateway = properties.GatewayAddresses
                    .FirstOrDefault(g => g.Address.AddressFamily == AddressFamily.InterNetwork &&
                                         !g.Address.Equals(IPAddress.Any))
                    ?.Address.ToString() ?? "—";
                var descriptor = $"{adapter.Name} {adapter.Description}".ToLowerInvariant();
                var isVirtual = VirtualKeywords.Any(descriptor.Contains);

                foreach (var unicast in properties.UnicastAddresses)
                {
                    if (unicast.Address.AddressFamily != AddressFamily.InterNetwork ||
                        unicast.IPv4Mask is null ||
                        !IsPrivate(unicast.Address))
                    {
                        continue;
                    }

                    var prefix = MaskToPrefix(unicast.IPv4Mask);
                    if (prefix >= 31)
                    {
                        continue;
                    }

                    var effectivePrefix = Math.Max(prefix, 24);
                    var mask = PrefixToMask(effectivePrefix);
                    var local = ToUInt(unicast.Address);
                    var network = FromUInt(local & mask);
                    var hostCount = Math.Min(MaxHosts, (int)Math.Pow(2, 32 - effectivePrefix) - 2);
                    if (hostCount < 1)
                    {
                        continue;
                    }

                    var item = new LanSubnetInfo
                    {
                        InterfaceName = adapter.Name,
                        LocalAddress = unicast.Address.ToString(),
                        NetworkAddress = network.ToString(),
                        PrefixLength = effectivePrefix,
                        HostCount = hostCount,
                        Gateway = gateway,
                        IsVirtual = isVirtual
                    };

                    if (!result.Any(x => x.Cidr == item.Cidr && x.LocalAddress == item.LocalAddress))
                    {
                        result.Add(item);
                    }
                }
            }
        }
        catch (Exception ex)
        {
            AppPaths.LogError("LanScan.Subnets", ex);
        }

        return result
            .OrderBy(x => x.IsVirtual)
            .ThenByDescending(x => x.Gateway != "—")
            .ThenBy(x => x.InterfaceName)
            .ToList();
    }

    public async Task<LanScanResult> ScanAsync(
        LanSubnetInfo subnet,
        IProgress<LanScanProgress>? progress,
        CancellationToken cancellationToken)
    {
        var result = new LanScanResult { Subnet = subnet };
        var stopwatch = Stopwatch.StartNew();
        var hosts = new ConcurrentDictionary<string, LanHostInfo>(StringComparer.Ordinal);
        var arp = ReadArpTable();
        var self = subnet.LocalAddress;
        var gateway = subnet.Gateway;

        AddSeed(hosts, self, true, false, arp);
        if (gateway != "—")
        {
            AddSeed(hosts, gateway, false, true, arp);
        }

        var network = ToUInt(IPAddress.Parse(subnet.NetworkAddress));
        var total = subnet.HostCount;
        var online = 0;
        var arpOnly = 0;
        var scanned = 0;
        var semaphore = new SemaphoreSlim(ScanConcurrency, ScanConcurrency);
        var tasks = new List<Task>(total);

        for (var offset = 1; offset <= total; offset++)
        {
            var ip = FromUInt(network + (uint)offset);
            var ipText = ip.ToString();
            tasks.Add(Task.Run(async () =>
            {
                await semaphore.WaitAsync(cancellationToken).ConfigureAwait(false);
                try
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    using var ping = new Ping();
                    PingReply reply;
                    try
                    {
                        reply = await ping.SendPingAsync(ip, PingTimeoutMs).ConfigureAwait(false);
                    }
                    catch
                    {
                        reply = null!;
                    }

                    var current = Interlocked.Increment(ref scanned);
                    if (reply is { Status: IPStatus.Success })
                    {
                        var item = hosts.GetOrAdd(ipText, _ => new LanHostInfo { IpAddress = ipText });
                        item.IsOnline = true;
                        item.LatencyMs = reply.RoundtripTime;
                        item.MacAddress = arp.TryGetValue(ipText, out var mac) ? mac : item.MacAddress;
                        item.HostName = ipText == self ? Dns.GetHostName() : item.HostName;
                        Interlocked.Increment(ref online);
                    }
                    else if (arp.TryGetValue(ipText, out var macAddress))
                    {
                        var item = hosts.GetOrAdd(ipText, _ => new LanHostInfo { IpAddress = ipText });
                        item.MacAddress = macAddress;
                        item.IsOnline = false;
                        Interlocked.Increment(ref arpOnly);
                    }

                    progress?.Report(new LanScanProgress
                    {
                        Scanned = current,
                        Total = total,
                        Online = Volatile.Read(ref online),
                        ArpOnly = Volatile.Read(ref arpOnly),
                        CurrentIp = ipText
                    });
                }
                finally
                {
                    semaphore.Release();
                }
            }, cancellationToken));
        }

        try
        {
            await Task.WhenAll(tasks).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            result.Error = "扫描已停止。";
            stopwatch.Stop();
            result.DurationMs = stopwatch.ElapsedMilliseconds;
            return result;
        }
        catch (Exception ex)
        {
            AppPaths.LogError("LanScan.Scan", ex);
            result.Error = "扫描过程中出现错误：" + ex.Message;
        }
        finally
        {
            semaphore.Dispose();
        }

        var finalArp = ReadArpTable();
        foreach (var entry in finalArp)
        {
            if (!IsInSubnet(IPAddress.Parse(entry.Key), subnet) || hosts.ContainsKey(entry.Key))
            {
                continue;
            }

            hosts.TryAdd(entry.Key, new LanHostInfo
            {
                IpAddress = entry.Key,
                MacAddress = entry.Value,
                IsOnline = false
            });
            arpOnly++;
        }

        // Host-name resolution is intentionally limited to the local machine:
        // reverse DNS for silent LAN addresses can stall a scan for many seconds.
        foreach (var host in hosts.Values)
        {
            if (host.IpAddress == self)
            {
                host.HostName = Dns.GetHostName();
            }
        }

        stopwatch.Stop();
        result.Hosts = hosts.Values
            .OrderBy(h => IpToUInt(h.IpAddress))
            .ToList();
        result.Scanned = scanned;
        result.Online = hosts.Values.Count(h => h.IsOnline);
        result.ArpOnly = hosts.Values.Count(h => !h.IsOnline);
        result.DurationMs = stopwatch.ElapsedMilliseconds;
        return result;
    }

    private static void AddSeed(
        ConcurrentDictionary<string, LanHostInfo> hosts,
        string ip,
        bool isSelf,
        bool isGateway,
        IReadOnlyDictionary<string, string> arp)
    {
        if (!IPAddress.TryParse(ip, out _))
        {
            return;
        }

        hosts.TryAdd(ip, new LanHostInfo
        {
            IpAddress = ip,
            IsSelf = isSelf,
            IsGateway = isGateway,
            MacAddress = arp.TryGetValue(ip, out var mac) ? mac : "—"
        });
    }

    private static bool IsInSubnet(IPAddress ip, LanSubnetInfo subnet)
    {
        if (!IPAddress.TryParse(subnet.NetworkAddress, out var network))
        {
            return false;
        }

        var mask = PrefixToMask(subnet.PrefixLength);
        return (ToUInt(ip) & mask) == (ToUInt(network) & mask);
    }

    private static bool IsPrivate(IPAddress address)
    {
        var bytes = address.GetAddressBytes();
        return bytes[0] == 10 ||
               (bytes[0] == 172 && bytes[1] is >= 16 and <= 31) ||
               (bytes[0] == 192 && bytes[1] == 168);
    }

    private static int MaskToPrefix(IPAddress mask)
    {
        var count = 0;
        foreach (var value in mask.GetAddressBytes())
        {
            for (var bit = 7; bit >= 0; bit--)
            {
                if ((value & (1 << bit)) != 0)
                {
                    count++;
                }
                else
                {
                    return count;
                }
            }
        }

        return count;
    }

    private static uint PrefixToMask(int prefix)
    {
        return prefix <= 0 ? 0 : prefix >= 32 ? uint.MaxValue : uint.MaxValue << (32 - prefix);
    }

    private static uint ToUInt(IPAddress address)
    {
        var bytes = address.GetAddressBytes();
        return ((uint)bytes[0] << 24) | ((uint)bytes[1] << 16) | ((uint)bytes[2] << 8) | bytes[3];
    }

    private static IPAddress FromUInt(uint value)
    {
        return new IPAddress(new[]
        {
            (byte)(value >> 24),
            (byte)(value >> 16),
            (byte)(value >> 8),
            (byte)value
        });
    }

    private static uint IpToUInt(string ip) => IPAddress.TryParse(ip, out var address) ? ToUInt(address) : 0;

    private static Dictionary<string, string> ReadArpTable()
    {
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        var buffer = IntPtr.Zero;
        try
        {
            var size = 0;
            var status = GetIpNetTable(IntPtr.Zero, ref size, false);
            if (status != 122 && status != 0)
            {
                return result;
            }

            buffer = Marshal.AllocHGlobal(size);
            status = GetIpNetTable(buffer, ref size, true);
            if (status != 0)
            {
                return result;
            }

            var count = Marshal.ReadInt32(buffer);
            var rowSize = Marshal.SizeOf<MibIpNetRow>();
            var rowPtr = IntPtr.Add(buffer, 4);
            for (var i = 0; i < Math.Min(count, 2048); i++)
            {
                var row = Marshal.PtrToStructure<MibIpNetRow>(rowPtr);
                rowPtr = IntPtr.Add(rowPtr, rowSize);
                var bytes = BitConverter.GetBytes(row.dwAddr);
                var ip = new IPAddress(bytes).ToString();
                var length = (int)Math.Min(row.dwPhysAddrLen, 8);
                if (length >= 6 && row.bPhysAddr is { Length: >= 6 })
                {
                    var macBytes = row.bPhysAddr.Take(6).ToArray();
                    var isIncomplete = macBytes.All(b => b == 0);
                    var isBroadcast = macBytes.All(b => b == 0xFF);
                    if (!isIncomplete && !isBroadcast)
                    {
                        result[ip] = string.Join(":", macBytes.Select(b => b.ToString("X2")));
                    }
                }
            }
        }
        catch (Exception ex)
        {
            AppPaths.LogError("LanScan.Arp", ex);
        }
        finally
        {
            if (buffer != IntPtr.Zero)
            {
                Marshal.FreeHGlobal(buffer);
            }
        }

        return result;
    }

    [DllImport("iphlpapi.dll", SetLastError = true)]
    private static extern int GetIpNetTable(IntPtr pIpNetTable, ref int pdwSize, bool bOrder);

    [StructLayout(LayoutKind.Sequential)]
    private struct MibIpNetRow
    {
        public uint dwIndex;
        public uint dwPhysAddrLen;

        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 8)]
        public byte[] bPhysAddr;

        public uint dwAddr;
        public uint dwType;
    }
}
