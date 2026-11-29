using System.Diagnostics;
using System.Runtime.InteropServices;
using LaunchDeck.Core.Network;
using Microsoft.Win32.SafeHandles;

namespace LaunchDeck.Core.Interop;

public sealed class SafeJobHandle : SafeHandleZeroOrMinusOneIsInvalid
{
    public SafeJobHandle() : base(ownsHandle: true) { }
    internal SafeJobHandle(nint handle, bool ownsHandle = true) : base(ownsHandle) => SetHandle(handle);

    protected override bool ReleaseHandle() => Win32JobObject.CloseHandle(handle);
}

public sealed class SafeIocpHandle : SafeHandleZeroOrMinusOneIsInvalid
{
    public SafeIocpHandle() : base(ownsHandle: true) { }
    internal SafeIocpHandle(nint handle, bool ownsHandle = true) : base(ownsHandle) => SetHandle(handle);

    protected override bool ReleaseHandle() => Win32JobObject.CloseHandle(handle);
}

/// <summary>
/// Named Win32 Job Object with IOCP exit monitoring and NEVER-seed GUI kill safety.
/// </summary>
public sealed partial class Win32JobObject : IDisposable
{
    public const string DefaultJobPrefix = @"Local\launchdeck-job-";
    private const int JobObjectBasicProcessIdList = 3;
    private const int JobObjectAssociateCompletionPortInformation = 7;
    private const uint JobObjectMsgActiveProcessZero = 4;
    private const uint JobObjectAllAccess = 0x001F001F;
    private const uint Infinite = 0xFFFFFFFF;
    private static readonly nint InvalidHandleValue = new(-1);

    private readonly SafeJobHandle _jobHandle;
    private readonly SafeIocpHandle? _iocpHandle;
    private readonly CancellationTokenSource _cts = new();
    private bool _disposed;

    public string JobName { get; }
    public event EventHandler? JobZeroProcesses;

    [StructLayout(LayoutKind.Sequential)]
    private struct JobObjectAssociateCompletionPort
    {
        public nint CompletionKey;
        public nint CompletionPort;
    }

    [LibraryImport("kernel32.dll", EntryPoint = "CreateJobObjectW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    private static partial SafeJobHandle CreateJobObjectW(nint lpJobAttributes, string? lpName);

    [LibraryImport("kernel32.dll", EntryPoint = "OpenJobObjectW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    private static partial SafeJobHandle OpenJobObjectW(uint dwDesiredAccess, [MarshalAs(UnmanagedType.Bool)] bool bInheritHandle, string lpName);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool AssignProcessToJobObject(SafeJobHandle hJob, nint hProcess);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool IsProcessInJob(nint processHandle, SafeJobHandle jobHandle, [MarshalAs(UnmanagedType.Bool)] out bool result);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool QueryInformationJobObject(SafeJobHandle hJob, int infoClass, nint info, uint length, out uint returnLength);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetInformationJobObject(SafeJobHandle hJob, int infoClass, nint info, uint length);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    private static partial SafeIocpHandle CreateIoCompletionPort(nint fileHandle, nint existingCompletionPort, nuint completionKey, uint numberOfConcurrentThreads);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetQueuedCompletionStatus(SafeIocpHandle completionPort, out uint lpNumberOfBytesTransferred, out nuint lpCompletionKey, out nint lpOverlapped, uint dwMilliseconds);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool PostQueuedCompletionStatus(SafeIocpHandle completionPort, uint dwNumberOfBytesTransferred, nuint dwCompletionKey, nint lpOverlapped);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool CloseHandle(nint hObject);

    private Win32JobObject(string jobName, SafeJobHandle jobHandle, SafeIocpHandle? iocpHandle)
    {
        JobName = jobName;
        _jobHandle = jobHandle;
        _iocpHandle = iocpHandle;

        if (_iocpHandle is not null && !_iocpHandle.IsInvalid)
        {
            _ = Task.Factory.StartNew(
                RunIocpLoop,
                _cts.Token,
                TaskCreationOptions.LongRunning,
                TaskScheduler.Default);
        }
    }

    public static string BuildJobName(string workId, string prefix = DefaultJobPrefix)
    {
        string safe = new(workId.Select(c => char.IsLetterOrDigit(c) || c is '-' or '_' ? c : '-').ToArray());
        return prefix + safe;
    }

    public static Win32JobObject CreateNamed(string workId, string prefix = DefaultJobPrefix, bool enableIocp = true)
    {
        string name = BuildJobName(workId, prefix);
        SafeJobHandle job = CreateJobObjectW(nint.Zero, name);
        if (job.IsInvalid)
        {
            throw new InvalidOperationException($"CreateJobObject failed for {name}: Win32 error {Marshal.GetLastPInvokeError()}");
        }

        SafeIocpHandle? iocp = null;
        if (enableIocp)
        {
            iocp = TryAttachIocp(job);
        }

        return new Win32JobObject(name, job, iocp);
    }

    public static Win32JobObject? TryOpenExisting(string workId, string prefix = DefaultJobPrefix)
    {
        string name = BuildJobName(workId, prefix);
        SafeJobHandle job = OpenJobObjectW(JobObjectAllAccess, false, name);
        if (job.IsInvalid)
        {
            job.Dispose();
            return null;
        }
        return new Win32JobObject(name, job, iocpHandle: null);
    }

    private static SafeIocpHandle? TryAttachIocp(SafeJobHandle job)
    {
        SafeIocpHandle iocp = CreateIoCompletionPort(InvalidHandleValue, nint.Zero, 0, 1);
        if (iocp.IsInvalid)
        {
            iocp.Dispose();
            return null;
        }

        var info = new JobObjectAssociateCompletionPort
        {
            CompletionKey = 1,
            CompletionPort = iocp.DangerousGetHandle()
        };

        nint ptr = Marshal.AllocHGlobal(Marshal.SizeOf<JobObjectAssociateCompletionPort>());
        try
        {
            Marshal.StructureToPtr(info, ptr, false);
            if (!SetInformationJobObject(job, JobObjectAssociateCompletionPortInformation, ptr, (uint)Marshal.SizeOf<JobObjectAssociateCompletionPort>()))
            {
                iocp.Dispose();
                return null;
            }
            return iocp;
        }
        finally
        {
            Marshal.FreeHGlobal(ptr);
        }
    }

    public bool AssignProcess(Process process)
    {
        ArgumentNullException.ThrowIfNull(process);
        return AssignProcessToJobObject(_jobHandle, process.Handle);
    }

    public bool IsProcessInJob(Process process)
    {
        ArgumentNullException.ThrowIfNull(process);
        if (_jobHandle.IsInvalid || process.HasExited)
        {
            return false;
        }
        return IsProcessInJob(process.Handle, _jobHandle, out bool result) && result;
    }

    public bool IsProcessInJob(int pid)
    {
        try
        {
            using var proc = Process.GetProcessById(pid);
            return IsProcessInJob(proc);
        }
        catch
        {
            return false;
        }
    }

    public IReadOnlyList<int> GetMemberPids()
    {
        if (_jobHandle.IsInvalid)
        {
            return [];
        }

        int capacity = 64;
        for (int attempt = 0; attempt < 6; attempt++)
        {
            int bufferSize = 8 + capacity * nint.Size;
            nint buffer = Marshal.AllocHGlobal(bufferSize);
            try
            {
                if (!QueryInformationJobObject(_jobHandle, JobObjectBasicProcessIdList, buffer, (uint)bufferSize, out _))
                {
                    return [];
                }

                uint assigned = (uint)Marshal.ReadInt32(buffer, 0);
                uint listed = (uint)Marshal.ReadInt32(buffer, 4);
                if (assigned > listed && attempt < 5)
                {
                    capacity = (int)assigned + 16;
                    continue;
                }

                var pids = new List<int>((int)listed);
                for (int i = 0; i < listed; i++)
                {
                    nint pidVal = Marshal.ReadIntPtr(buffer, 8 + i * nint.Size);
                    pids.Add(pidVal.ToInt32());
                }
                return pids;
            }
            finally
            {
                Marshal.FreeHGlobal(buffer);
            }
        }

        return [];
    }

    /// <summary>
    /// Safely stops non-GUI job members while strictly honoring NEVER-seed GUI and self/ancestor exclusions.
    /// </summary>
    public int StopSafe(IReadOnlySet<int>? protectedPids = null)
    {
        var selfAndAncestors = protectedPids ?? PortKiller.GetSelfAndAncestorPids();
        IReadOnlyList<int> members = GetMemberPids();
        int killed = 0;

        foreach (int pid in members)
        {
            if (pid <= 4 || selfAndAncestors.Contains(pid))
            {
                continue;
            }

            try
            {
                using var proc = Process.GetProcessById(pid);
                if (!IsProcessInJob(proc))
                {
                    continue;
                }
                if (PortKiller.IsNeverSeedGuiProcessName(proc.ProcessName) || PortKiller.IsProtectedSystemProcessName(proc.ProcessName))
                {
                    continue;
                }

                proc.Kill(entireProcessTree: false);
                killed++;
            }
            catch
            {
                // Process already exited or access denied.
            }
        }

        return killed;
    }

    private void RunIocpLoop()
    {
        if (_iocpHandle is null)
        {
            return;
        }

        while (!_cts.IsCancellationRequested)
        {
            if (!GetQueuedCompletionStatus(_iocpHandle, out uint msg, out _, out _, Infinite))
            {
                break;
            }

            if (_cts.IsCancellationRequested || msg == uint.MaxValue)
            {
                break;
            }

            if (msg == JobObjectMsgActiveProcessZero)
            {
                JobZeroProcesses?.Invoke(this, EventArgs.Empty);
                break;
            }
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }
        _disposed = true;
        _cts.Cancel();

        if (_iocpHandle is not null && !_iocpHandle.IsInvalid)
        {
            PostQueuedCompletionStatus(_iocpHandle, uint.MaxValue, 0, nint.Zero);
            _iocpHandle.Dispose();
        }
        _jobHandle.Dispose();
        _cts.Dispose();
    }
}
