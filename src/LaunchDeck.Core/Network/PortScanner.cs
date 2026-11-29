using System.Diagnostics;
using System.Net;
using System.Runtime.InteropServices;

namespace LaunchDeck.Core.Network;

public interface IPortScanner
{
    IReadOnlyList<ListeningPortInfo> ScanListeningPorts(IReadOnlyDictionary<int, string>? knownPortLabels = null);
}

/// <summary>
/// Discovers all active TCP listening sockets (IPv4 + IPv6) via Win32 GetExtendedTcpTable
/// with zero child process spawning.
/// </summary>
public sealed partial class PortScanner : IPortScanner
{
    private const int AfInet = 2;
    private const int AfInet6 = 23;
    private const int TcpTableOwnerPidListener = 3;
    private const uint ErrorInsufficientBuffer = 122;

    [StructLayout(LayoutKind.Sequential)]
    private struct MibTcpRowOwnerPid
    {
        public uint State;
        public uint LocalAddr;
        public uint LocalPort;
        public uint RemoteAddr;
        public uint RemotePort;
        public uint OwningPid;
    }

    [StructLayout(LayoutKind.Sequential)]
    private unsafe struct MibTcp6RowOwnerPid
    {
        public fixed byte LocalAddr[16];
        public uint LocalScopeId;
        public uint LocalPort;
        public fixed byte RemoteAddr[16];
        public uint RemoteScopeId;
        public uint RemotePort;
        public uint State;
        public uint OwningPid;
    }

    [LibraryImport("iphlpapi.dll", SetLastError = true)]
    private static partial uint GetExtendedTcpTable(
        nint pTcpTable,
        ref int pdwSize,
        [MarshalAs(UnmanagedType.Bool)] bool bOrder,
        int ulAf,
        int tableClass,
        uint reserved);

    /// <summary>
    /// Converts a Win32 network-byte-order DWORD port into host ushort port.
    /// </summary>
    public static ushort ConvertNetworkPort(uint rawPort) =>
        (ushort)(((rawPort & 0xFF) << 8) | ((rawPort >> 8) & 0xFF));

    public IReadOnlyList<ListeningPortInfo> ScanListeningPorts(IReadOnlyDictionary<int, string>? knownPortLabels = null)
    {
        var rawEntries = new List<(int Port, string Address, string Family, int Pid)>();

        ReadTcp4Listeners(rawEntries);
        ReadTcp6Listeners(rawEntries);

        var ancestors = PortKiller.GetSelfAndAncestorPids();
        var procCache = new Dictionary<int, (string Name, string? ExePath)>();
        var grouped = new Dictionary<(int Port, int Pid), (string Address, HashSet<string> Families)>();

        foreach (var entry in rawEntries)
        {
            var key = (entry.Port, entry.Pid);
            if (!grouped.TryGetValue(key, out var item))
            {
                item = (entry.Address, new HashSet<string>(StringComparer.Ordinal));
                grouped[key] = item;
            }
            item.Families.Add(entry.Family);
        }

        var results = new List<ListeningPortInfo>(grouped.Count);
        foreach (var ((port, pid), info) in grouped)
        {
            if (!procCache.TryGetValue(pid, out var meta))
            {
                meta = ResolveProcessMetadata(pid);
                procCache[pid] = meta;
            }

            var safety = PortKiller.EvaluateSafety(pid, meta.Name, ancestors);
            bool isSys = pid <= 4 || PortKiller.IsProtectedSystemProcessName(meta.Name);
            string familyText = info.Families.Count == 2 ? "IPv4/IPv6" : info.Families.First();
            string? workLabel = knownPortLabels is not null && knownPortLabels.TryGetValue(port, out var lbl)
                ? lbl
                : null;

            results.Add(new ListeningPortInfo(
                Port: port,
                LocalAddress: info.Address,
                AddressFamilies: familyText,
                Pid: pid,
                ProcessName: meta.Name,
                ExecutablePath: meta.ExePath,
                MatchedWorkLabel: workLabel,
                IsSystemProcess: isSys,
                IsProtected: !safety.Allowed,
                ProtectedReason: safety.Reason));
        }

        results.Sort((a, b) =>
        {
            int cmp = a.Port.CompareTo(b.Port);
            return cmp != 0 ? cmp : a.Pid.CompareTo(b.Pid);
        });
        return results;
    }

    private static unsafe void ReadTcp4Listeners(List<(int Port, string Address, string Family, int Pid)> target)
    {
        int bufferSize = 0;
        uint status = GetExtendedTcpTable(nint.Zero, ref bufferSize, true, AfInet, TcpTableOwnerPidListener, 0);
        if (status != ErrorInsufficientBuffer || bufferSize <= 0)
        {
            return;
        }

        nint buffer = Marshal.AllocHGlobal(bufferSize);
        try
        {
            status = GetExtendedTcpTable(buffer, ref bufferSize, true, AfInet, TcpTableOwnerPidListener, 0);
            if (status != 0)
            {
                return;
            }

            int count = Marshal.ReadInt32(buffer);
            nint rowPtr = buffer + sizeof(int);
            int rowSize = sizeof(MibTcpRowOwnerPid);

            for (int i = 0; i < count; i++)
            {
                var row = *(MibTcpRowOwnerPid*)(rowPtr + i * rowSize);
                int port = ConvertNetworkPort(row.LocalPort);
                string addr = new IPAddress(row.LocalAddr).ToString();
                target.Add((port, addr, "IPv4", (int)row.OwningPid));
            }
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }

    private static unsafe void ReadTcp6Listeners(List<(int Port, string Address, string Family, int Pid)> target)
    {
        int bufferSize = 0;
        uint status = GetExtendedTcpTable(nint.Zero, ref bufferSize, true, AfInet6, TcpTableOwnerPidListener, 0);
        if (status != ErrorInsufficientBuffer || bufferSize <= 0)
        {
            return;
        }

        nint buffer = Marshal.AllocHGlobal(bufferSize);
        try
        {
            status = GetExtendedTcpTable(buffer, ref bufferSize, true, AfInet6, TcpTableOwnerPidListener, 0);
            if (status != 0)
            {
                return;
            }

            int count = Marshal.ReadInt32(buffer);
            nint rowPtr = buffer + sizeof(int);
            int rowSize = sizeof(MibTcp6RowOwnerPid);

            for (int i = 0; i < count; i++)
            {
                var row = *(MibTcp6RowOwnerPid*)(rowPtr + i * rowSize);
                int port = ConvertNetworkPort(row.LocalPort);
                var bytes = new ReadOnlySpan<byte>(row.LocalAddr, 16);
                string addr = new IPAddress(bytes).ToString();
                target.Add((port, addr, "IPv6", (int)row.OwningPid));
            }
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }

    private static (string Name, string? ExePath) ResolveProcessMetadata(int pid)
    {
        if (pid == 0)
        {
            return ("Idle", null);
        }
        if (pid == 4)
        {
            return ("System", null);
        }

        try
        {
            using var proc = Process.GetProcessById(pid);
            string name = proc.ProcessName;
            string? exe = null;
            try
            {
                exe = proc.MainModule?.FileName;
            }
            catch
            {
                // Access denied on elevated/system processes is expected.
            }
            return (name, exe);
        }
        catch
        {
            return ("exited", null);
        }
    }
}
