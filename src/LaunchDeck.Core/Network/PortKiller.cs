using System.Diagnostics;
using System.Runtime.InteropServices;

namespace LaunchDeck.Core.Network;

public sealed record PortSafetyVerdict(bool Allowed, string? Reason);
public sealed record PortKillResult(bool Success, string Message);

public interface IPortKiller
{
    PortKillResult KillByPid(int pid, string? expectedProcessName = null);
}

/// <summary>
/// Safe per-PID killer enforcing LaunchDeck kill-safety rules (PID <= 4, self/ancestors,
/// system processes, and NEVER-seed GUI browsers/apps are blocked).
/// </summary>
public sealed partial class PortKiller : IPortKiller
{
    private const uint Th32csSnapProcess = 0x00000002;
    private static readonly nint InvalidHandleValue = new(-1);

    private static readonly HashSet<string> ProtectedSystemNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "system", "idle", "registry", "smss", "csrss", "wininit", "services",
        "lsass", "svchost", "winlogon", "dwm", "fontdrvhost", "memory compression",
        "sihost", "taskhostw"
    };

    private static readonly HashSet<string> NeverSeedGuiNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "brave", "chrome", "msedge", "firefox", "opera", "vivaldi", "arc",
        "explorer", "discord", "slack", "teams", "ms-teams", "powershell", "pwsh"
    };

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private unsafe struct ProcessEntry32W
    {
        public uint dwSize;
        public uint cntUsage;
        public uint th32ProcessID;
        public nuint th32DefaultHeapID;
        public uint th32ModuleID;
        public uint cntThreads;
        public uint th32ParentProcessID;
        public int pcPriClassBase;
        public uint dwFlags;
        public fixed char szExeFile[260];
    }

    [LibraryImport("kernel32.dll", SetLastError = true)]
    private static partial nint CreateToolhelp32Snapshot(uint dwFlags, uint th32ProcessID);

    [LibraryImport("kernel32.dll", EntryPoint = "Process32FirstW", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool Process32FirstW(nint hSnapshot, ref ProcessEntry32W lppe);

    [LibraryImport("kernel32.dll", EntryPoint = "Process32NextW", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool Process32NextW(nint hSnapshot, ref ProcessEntry32W lppe);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CloseHandle(nint hObject);

    public static bool IsProtectedSystemProcessName(string? name) =>
        !string.IsNullOrWhiteSpace(name) && ProtectedSystemNames.Contains(NormalizeName(name));

    public static bool IsNeverSeedGuiProcessName(string? name) =>
        !string.IsNullOrWhiteSpace(name) && NeverSeedGuiNames.Contains(NormalizeName(name));

    private static string NormalizeName(string name)
    {
        string trimmed = name.Trim();
        return trimmed.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
            ? trimmed[..^4]
            : trimmed;
    }

    public static HashSet<int> GetSelfAndAncestorPids()
    {
        int self = Environment.ProcessId;
        var protectedPids = new HashSet<int> { self };
        var parents = new Dictionary<int, int>();

        nint snap = CreateToolhelp32Snapshot(Th32csSnapProcess, 0);
        if (snap == nint.Zero || snap == InvalidHandleValue)
        {
            return protectedPids;
        }

        try
        {
            unsafe
            {
                var entry = new ProcessEntry32W { dwSize = (uint)sizeof(ProcessEntry32W) };
                if (Process32FirstW(snap, ref entry))
                {
                    do
                    {
                        parents[(int)entry.th32ProcessID] = (int)entry.th32ParentProcessID;
                    }
                    while (Process32NextW(snap, ref entry));
                }
            }
        }
        finally
        {
            CloseHandle(snap);
        }

        int cursor = self;
        for (int depth = 0; depth < 64 && parents.TryGetValue(cursor, out int parent) && parent > 0; depth++)
        {
            if (!protectedPids.Add(parent))
            {
                break;
            }
            cursor = parent;
        }

        return protectedPids;
    }

    public static PortSafetyVerdict EvaluateSafety(int pid, string? processName, IReadOnlySet<int>? protectedPids = null)
    {
        if (pid <= 4)
        {
            return new PortSafetyVerdict(false, "System/Idle PID is protected");
        }

        var selfAndAncestors = protectedPids ?? GetSelfAndAncestorPids();
        if (selfAndAncestors.Contains(pid))
        {
            return new PortSafetyVerdict(false, "Cannot terminate LaunchDeck or an ancestor process");
        }

        if (IsProtectedSystemProcessName(processName))
        {
            return new PortSafetyVerdict(false, $"Protected Windows system process ({processName})");
        }

        if (IsNeverSeedGuiProcessName(processName))
        {
            return new PortSafetyVerdict(false, $"Protected user desktop/GUI process ({processName})");
        }

        return new PortSafetyVerdict(true, null);
    }

    public PortKillResult KillByPid(int pid, string? expectedProcessName = null)
    {
        try
        {
            using var proc = Process.GetProcessById(pid);
            string actualName = proc.ProcessName;

            if (!string.IsNullOrWhiteSpace(expectedProcessName)
                && !string.Equals(NormalizeName(actualName), NormalizeName(expectedProcessName), StringComparison.OrdinalIgnoreCase))
            {
                return new PortKillResult(false, $"PID {pid} changed to {actualName}; aborting for safety");
            }

            var verdict = EvaluateSafety(pid, actualName);
            if (!verdict.Allowed)
            {
                return new PortKillResult(false, verdict.Reason ?? "Blocked by kill safety");
            }

            proc.Kill(entireProcessTree: false);
            proc.WaitForExit(1500);
            return new PortKillResult(true, $"Terminated {actualName} (PID {pid})");
        }
        catch (ArgumentException)
        {
            return new PortKillResult(false, $"PID {pid} is no longer running");
        }
        catch (Exception ex)
        {
            return new PortKillResult(false, $"Failed to kill PID {pid}: {ex.Message}");
        }
    }
}
