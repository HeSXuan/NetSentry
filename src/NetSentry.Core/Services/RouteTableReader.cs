using System.Net;
using System.Runtime.InteropServices;
using NetSentry.Core.Models;

namespace NetSentry.Core.Services;

public static class RouteTableReader
{
    private const int ErrorInsufficientBuffer = 122;
    private const int ErrorNoData = 232;

    public static List<RouteInfo> Read(IReadOnlyList<NetworkAdapterInfo> adapters)
    {
        var routes = new List<RouteInfo>();
        var indexMap = adapters
            .Where(a => a.InterfaceIndex > 0)
            .GroupBy(a => a.InterfaceIndex)
            .ToDictionary(g => g.Key, g => g.First());

        var buffer = IntPtr.Zero;
        try
        {
            var size = 0;
            var result = GetIpForwardTable(IntPtr.Zero, ref size, false);
            if (result != ErrorInsufficientBuffer && result != 0)
            {
                if (result != ErrorNoData)
                {
                    AppPaths.Log("Route.Read", $"GetIpForwardTable size query returned {result}");
                }
                return routes;
            }

            buffer = Marshal.AllocHGlobal(size);
            result = GetIpForwardTable(buffer, ref size, true);
            if (result != 0)
            {
                AppPaths.Log("Route.Read", $"GetIpForwardTable returned {result}");
                return routes;
            }

            var count = Marshal.ReadInt32(buffer);
            var rowSize = Marshal.SizeOf<MibIpForwardRow>();
            var rowPtr = IntPtr.Add(buffer, 4);
            var maxRows = Math.Min(count, 2048);

            for (var i = 0; i < maxRows; i++)
            {
                var row = Marshal.PtrToStructure<MibIpForwardRow>(rowPtr);
                rowPtr = IntPtr.Add(rowPtr, rowSize);

                var destination = UintToAddress(row.dwForwardDest);
                var mask = UintToAddress(row.dwForwardMask);
                var gateway = UintToAddress(row.dwForwardNextHop);
                var prefix = MaskToPrefix(mask);
                var isDefault = prefix == 0;
                var ifIndex = unchecked((int)row.dwForwardIfIndex);
                indexMap.TryGetValue(ifIndex, out var adapter);

                routes.Add(new RouteInfo
                {
                    Destination = destination.ToString(),
                    Mask = mask.ToString(),
                    Gateway = gateway.Equals(IPAddress.Any) ? "On-link" : gateway.ToString(),
                    InterfaceName = adapter?.Name ?? $"接口 {ifIndex}",
                    InterfaceIndex = ifIndex,
                    Metric = unchecked((int)row.dwForwardMetric1),
                    PrefixLength = prefix,
                    IsDefault = isDefault,
                    IsVpnInterface = adapter?.IsVpn == true
                });
            }
        }
        catch (Exception ex)
        {
            AppPaths.LogError("Route.Read", ex);
        }
        finally
        {
            if (buffer != IntPtr.Zero)
            {
                Marshal.FreeHGlobal(buffer);
            }
        }

        return routes
            .OrderBy(x => x.Metric)
            .ThenBy(x => x.PrefixLength)
            .ToList();
    }

    private static IPAddress UintToAddress(uint value)
    {
        var bytes = BitConverter.GetBytes(value);
        return new IPAddress(bytes);
    }

    private static int MaskToPrefix(IPAddress mask)
    {
        var count = 0;
        foreach (var b in mask.GetAddressBytes())
        {
            for (var bit = 7; bit >= 0; bit--)
            {
                if ((b & (1 << bit)) != 0)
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

    [DllImport("iphlpapi.dll", SetLastError = true)]
    private static extern int GetIpForwardTable(IntPtr pIpForwardTable, ref int pdwSize, bool bOrder);

    [StructLayout(LayoutKind.Sequential)]
    private struct MibIpForwardRow
    {
        public uint dwForwardDest;
        public uint dwForwardMask;
        public uint dwForwardPolicy;
        public uint dwForwardNextHop;
        public uint dwForwardIfIndex;
        public uint dwForwardType;
        public uint dwForwardProto;
        public uint dwForwardAge;
        public uint dwForwardNextHopAS;
        public uint dwForwardMetric1;
        public uint dwForwardMetric2;
        public uint dwForwardMetric3;
        public uint dwForwardMetric4;
        public uint dwForwardMetric5;
    }
}
