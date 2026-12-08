using System.Net;
using System.Runtime.InteropServices;
using NetSentry.Core.Models;

namespace NetSentry.Core.Services;

public static class TcpTableReader
{
    private const int AfInet = 2;
    private const int AfInet6 = 23;
    private const int TcpTableOwnerPidAll = 5;
    private const int ErrorInsufficientBuffer = 122;

    public static List<TcpConnectionInfo> Read(ProcessScanResult processes)
    {
        var result = new List<TcpConnectionInfo>();
        try
        {
            ReadV4(processes, result);
        }
        catch (Exception ex)
        {
            AppPaths.LogError("Tcp.ReadV4", ex);
        }

        try
        {
            ReadV6(processes, result);
        }
        catch (Exception ex)
        {
            AppPaths.LogError("Tcp.ReadV6", ex);
        }

        foreach (var item in result)
        {
            if (string.IsNullOrWhiteSpace(item.ProcessName))
            {
                item.ProcessName = item.ProcessId switch
                {
                    0 => "Idle",
                    4 => "System",
                    _ => "未知进程"
                };
            }

            if (processes.Paths.TryGetValue(item.ProcessId, out var path))
            {
                item.ProcessPath = path;
            }
        }

        return result;
    }

    private static void ReadV4(ProcessScanResult processes, List<TcpConnectionInfo> output)
    {
        var buffer = IntPtr.Zero;
        try
        {
            var size = 0;
            var result = GetExtendedTcpTable(IntPtr.Zero, ref size, false, AfInet, TcpTableOwnerPidAll, 0);
            if (result != ErrorInsufficientBuffer)
            {
                return;
            }

            buffer = Marshal.AllocHGlobal(size);
            result = GetExtendedTcpTable(buffer, ref size, false, AfInet, TcpTableOwnerPidAll, 0);
            if (result != 0)
            {
                return;
            }

            var count = Marshal.ReadInt32(buffer);
            var rowSize = Marshal.SizeOf<MibTcpRowOwnerPid>();
            var rowPtr = IntPtr.Add(buffer, 4);
            var maxRows = Math.Min(count, 4096);

            for (var i = 0; i < maxRows; i++)
            {
                var row = Marshal.PtrToStructure<MibTcpRowOwnerPid>(rowPtr);
                rowPtr = IntPtr.Add(rowPtr, rowSize);
                var localPort = NetworkPort(row.dwLocalPort);
                var remotePort = NetworkPort(row.dwRemotePort);
                var pid = unchecked((int)row.dwOwningPid);
                var state = StateText(row.dwState);

                output.Add(new TcpConnectionInfo
                {
                    Protocol = "TCP4",
                    LocalAddress = AddressFromUint(row.dwLocalAddr).ToString(),
                    LocalPort = localPort,
                    RemoteAddress = AddressFromUint(row.dwRemoteAddr).ToString(),
                    RemotePort = remotePort,
                    State = state.Key,
                    StateText = state.Text,
                    ProcessId = pid,
                    ProcessName = processes.Names.TryGetValue(pid, out var name) ? name : string.Empty
                });
            }
        }
        finally
        {
            if (buffer != IntPtr.Zero)
            {
                Marshal.FreeHGlobal(buffer);
            }
        }
    }

    private static void ReadV6(ProcessScanResult processes, List<TcpConnectionInfo> output)
    {
        var buffer = IntPtr.Zero;
        try
        {
            var size = 0;
            var result = GetExtendedTcpTable(IntPtr.Zero, ref size, false, AfInet6, TcpTableOwnerPidAll, 0);
            if (result != ErrorInsufficientBuffer)
            {
                return;
            }

            buffer = Marshal.AllocHGlobal(size);
            result = GetExtendedTcpTable(buffer, ref size, false, AfInet6, TcpTableOwnerPidAll, 0);
            if (result != 0)
            {
                return;
            }

            var count = Marshal.ReadInt32(buffer);
            var rowSize = Marshal.SizeOf<MibTcp6RowOwnerPid>();
            var rowPtr = IntPtr.Add(buffer, 4);
            var maxRows = Math.Min(count, 4096);

            for (var i = 0; i < maxRows; i++)
            {
                var row = Marshal.PtrToStructure<MibTcp6RowOwnerPid>(rowPtr);
                rowPtr = IntPtr.Add(rowPtr, rowSize);
                var local = new IPAddress(row.LocalAddr);
                var remote = new IPAddress(row.RemoteAddr);
                var localPort = NetworkPort(row.dwLocalPort);
                var remotePort = NetworkPort(row.dwRemotePort);
                var pid = unchecked((int)row.dwOwningPid);
                var state = StateText(row.dwState);

                output.Add(new TcpConnectionInfo
                {
                    Protocol = "TCP6",
                    LocalAddress = local.ToString(),
                    LocalPort = localPort,
                    RemoteAddress = remote.ToString(),
                    RemotePort = remotePort,
                    State = state.Key,
                    StateText = state.Text,
                    ProcessId = pid,
                    ProcessName = processes.Names.TryGetValue(pid, out var name) ? name : string.Empty
                });
            }
        }
        finally
        {
            if (buffer != IntPtr.Zero)
            {
                Marshal.FreeHGlobal(buffer);
            }
        }
    }

    private static IPAddress AddressFromUint(uint address)
    {
        return new IPAddress(BitConverter.GetBytes(address));
    }

    private static int NetworkPort(uint port)
    {
        var value = (ushort)(port & 0xFFFF);
        return (ushort)IPAddress.NetworkToHostOrder((short)value);
    }

    private static (string Key, string Text) StateText(uint state) => state switch
    {
        1 => ("CLOSED", "已关闭"),
        2 => ("LISTEN", "监听中"),
        3 => ("SYN_SENT", "同步中"),
        4 => ("SYN_RECV", "同步接收"),
        5 => ("ESTABLISHED", "已建立"),
        6 => ("FIN_WAIT1", "等待关闭"),
        7 => ("FIN_WAIT2", "等待关闭"),
        8 => ("CLOSE_WAIT", "等待关闭"),
        9 => ("CLOSING", "关闭中"),
        10 => ("LAST_ACK", "最后确认"),
        11 => ("TIME_WAIT", "时间等待"),
        12 => ("DELETE_TCB", "删除中"),
        _ => ("UNKNOWN", "未知")
    };

    [DllImport("iphlpapi.dll", SetLastError = true)]
    private static extern uint GetExtendedTcpTable(IntPtr pTcpTable, ref int pdwSize, bool bOrder, int ulAf, int tableClass, uint reserved);

    [StructLayout(LayoutKind.Sequential)]
    private struct MibTcpRowOwnerPid
    {
        public uint dwState;
        public uint dwLocalAddr;
        public uint dwLocalPort;
        public uint dwRemoteAddr;
        public uint dwRemotePort;
        public uint dwOwningPid;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MibTcp6RowOwnerPid
    {
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 16)]
        public byte[] LocalAddr;

        public uint dwLocalScopeId;
        public uint dwLocalPort;

        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 16)]
        public byte[] RemoteAddr;

        public uint dwRemoteScopeId;
        public uint dwRemotePort;
        public uint dwState;
        public uint dwOwningPid;
    }
}
