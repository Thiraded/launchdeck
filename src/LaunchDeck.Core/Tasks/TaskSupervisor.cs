using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text;
using LaunchDeck.Core.Interop;
using LaunchDeck.Core.Logging;

namespace LaunchDeck.Core.Tasks;

public enum TaskRunState
{
    Stopped,
    Managed,
    External
}

public sealed record TaskActionResult(bool Success, string Message);

/// <summary>
/// Manages v2 task lifecycle via direct CreateProcess launch, Win32 Job Objects + IOCP,
/// burst rate limiting (5/60s), and LogRingBuffer capture.
/// </summary>
public sealed class TaskSupervisor : IDisposable
{
    public const int MaxBurstLaunches = 5;
    public static readonly TimeSpan BurstWindow = TimeSpan.FromSeconds(60);

    private readonly string _repoRoot;
    private readonly string _jobPrefix;
    private readonly ConcurrentDictionary<string, Win32JobObject> _jobs = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, LogRingBuffer> _logs = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, Queue<DateTimeOffset>> _launchHistory = new(StringComparer.Ordinal);
    private readonly Func<WorkItem, bool>? _externalDetector;
    private bool _disposed;

    public event EventHandler<string>? WorkStateChanged;
    public event EventHandler<(string WorkId, string Line)>? LogLineAppended;

    public TaskSupervisor(
        string? repoRoot = null,
        string jobPrefix = Win32JobObject.DefaultJobPrefix,
        Func<WorkItem, bool>? externalDetector = null)
    {
        _repoRoot = repoRoot ?? Directory.GetCurrentDirectory();
        _jobPrefix = jobPrefix;
        _externalDetector = externalDetector;
    }

    public LogRingBuffer GetLogBuffer(string workId) =>
        _logs.GetOrAdd(workId, _ => new LogRingBuffer());

    public string GetWorkLogPath(WorkItem work)
    {
        if (!string.IsNullOrWhiteSpace(work.Log))
        {
            return Environment.ExpandEnvironmentVariables(work.Log);
        }
        string dir = Path.Combine(_repoRoot, "launchdeck_logs");
        Directory.CreateDirectory(dir);
        string safe = new(work.Id.Select(c => char.IsLetterOrDigit(c) || c is '-' or '_' ? c : '-').ToArray());
        return Path.Combine(dir, $"{safe}.log");
    }

    public TaskRunState GetState(WorkItem work)
    {
        if (_jobs.TryGetValue(work.Id, out var ownedJob) && ownedJob.GetMemberPids().Count > 0)
        {
            return TaskRunState.Managed;
        }

        using var existing = Win32JobObject.TryOpenExisting(work.Id, _jobPrefix);
        if (existing is not null && existing.GetMemberPids().Count > 0)
        {
            return TaskRunState.Managed;
        }

        if (_externalDetector is not null && _externalDetector(work))
        {
            return TaskRunState.External;
        }

        return TaskRunState.Stopped;
    }

    public bool TryReserveBurstSlot(string workId, DateTimeOffset? now = null)
    {
        DateTimeOffset ts = now ?? DateTimeOffset.UtcNow;
        var queue = _launchHistory.GetOrAdd(workId, _ => new Queue<DateTimeOffset>());
        lock (queue)
        {
            while (queue.Count > 0 && ts - queue.Peek() > BurstWindow)
            {
                queue.Dequeue();
            }
            if (queue.Count >= MaxBurstLaunches)
            {
                return false;
            }
            queue.Enqueue(ts);
            return true;
        }
    }

    public Task<TaskActionResult> StartWorkAsync(WorkItem work)
    {
        ArgumentNullException.ThrowIfNull(work);
        TaskRunState current = GetState(work);
        if (current == TaskRunState.Managed)
        {
            return Task.FromResult(new TaskActionResult(true, $"{work.Label} is already running (Managed)"));
        }
        if (current == TaskRunState.External)
        {
            return Task.FromResult(new TaskActionResult(false, $"{work.Label} appears to be running outside LaunchDeck (External)"));
        }
        if (!TryReserveBurstSlot(work.Id))
        {
            return Task.FromResult(new TaskActionResult(false, $"Launch rate limit reached for {work.Label} ({MaxBurstLaunches}/60s)"));
        }

        return Task.Run(() => StartInternal(work));
    }

    private TaskActionResult StartInternal(WorkItem work)
    {
        ResolvedWorkCommand plan = TaskManifest.ResolveWorkCommand(work, _repoRoot);
        if (!Directory.Exists(plan.WorkingDirectory))
        {
            return new TaskActionResult(false, $"Working directory not found: {plan.WorkingDirectory}");
        }

        if (!plan.IsTerminalWork && plan.AppCommands.Count > 0)
        {
            foreach (string appCmd in plan.AppCommands)
            {
                Process.Start(new ProcessStartInfo("cmd.exe", $"/c start \"\" {appCmd}")
                {
                    WorkingDirectory = plan.WorkingDirectory,
                    CreateNoWindow = true,
                    UseShellExecute = false
                });
            }
            WorkStateChanged?.Invoke(this, work.Id);
            return new TaskActionResult(true, $"Launched app {work.Label}");
        }

        if (string.IsNullOrWhiteSpace(plan.TerminalCommand))
        {
            return new TaskActionResult(false, $"Work {work.Label} has no executable steps");
        }

        var job = Win32JobObject.CreateNamed(work.Id, _jobPrefix, enableIocp: true);
        job.JobZeroProcesses += (_, _) =>
        {
            _jobs.TryRemove(work.Id, out var removed);
            removed?.Dispose();
            WorkStateChanged?.Invoke(this, work.Id);
        };

        if (_jobs.TryRemove(work.Id, out var oldJob))
        {
            oldJob.Dispose();
        }
        _jobs[work.Id] = job;

        var buffer = GetLogBuffer(work.Id);
        buffer.Clear();
        string logPath = GetWorkLogPath(work);
        Directory.CreateDirectory(Path.GetDirectoryName(logPath)!);

        var psi = new ProcessStartInfo
        {
            FileName = "cmd.exe",
            Arguments = $"/d /s /c \"{plan.TerminalCommand}\"",
            WorkingDirectory = plan.WorkingDirectory,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8
        };
        foreach (var kv in plan.EnvironmentVariables)
        {
            psi.Environment[kv.Key] = kv.Value;
        }

        var proc = new Process { StartInfo = psi, EnableRaisingEvents = true };
        var writer = new StreamWriter(
            new FileStream(logPath, FileMode.Create, FileAccess.Write, FileShare.ReadWrite),
            new UTF8Encoding(encoderShouldEmitUTF8Identifier: false))
        {
            AutoFlush = true
        };

        void HandleLine(string? line)
        {
            if (line is null)
            {
                return;
            }
            buffer.Append(line);
            lock (writer)
            {
                try { writer.WriteLine(line); } catch { }
            }
            LogLineAppended?.Invoke(this, (work.Id, line));
        }

        proc.OutputDataReceived += (_, e) => HandleLine(e.Data);
        proc.ErrorDataReceived += (_, e) => HandleLine(e.Data);
        proc.Exited += (_, _) =>
        {
            lock (writer)
            {
                try { writer.Dispose(); } catch { }
            }
            proc.Dispose();
        };

        if (!proc.Start())
        {
            writer.Dispose();
            return new TaskActionResult(false, $"Failed to start {work.Label}");
        }

        job.AssignProcess(proc);
        proc.BeginOutputReadLine();
        proc.BeginErrorReadLine();
        WorkStateChanged?.Invoke(this, work.Id);
        return new TaskActionResult(true, $"Started {work.Label} (Managed Job PID {proc.Id})");
    }

    public Task<TaskActionResult> StopWorkAsync(WorkItem work)
    {
        ArgumentNullException.ThrowIfNull(work);
        return Task.Run(() =>
        {
            if (_jobs.TryGetValue(work.Id, out var ownedJob))
            {
                int count = ownedJob.StopSafe();
                WorkStateChanged?.Invoke(this, work.Id);
                return new TaskActionResult(true, $"Stopped {work.Label} ({count} job process(es))");
            }

            using var existing = Win32JobObject.TryOpenExisting(work.Id, _jobPrefix);
            if (existing is not null && existing.GetMemberPids().Count > 0)
            {
                int count = existing.StopSafe();
                WorkStateChanged?.Invoke(this, work.Id);
                return new TaskActionResult(true, $"Stopped {work.Label} ({count} reopened job process(es))");
            }

            if (GetState(work) == TaskRunState.External)
            {
                return new TaskActionResult(false, $"{work.Label} is External (not owned by a LaunchDeck Job). Inspect via Localhost Manager before terminating.");
            }

            return new TaskActionResult(true, $"{work.Label} is already stopped");
        });
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }
        _disposed = true;
        foreach (var job in _jobs.Values)
        {
            job.Dispose();
        }
        _jobs.Clear();
    }
}
