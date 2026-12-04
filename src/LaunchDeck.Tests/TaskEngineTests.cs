using System.Diagnostics;
using System.IO;
using System.Text;
using LaunchDeck.Core.Interop;
using LaunchDeck.Core.Logging;
using LaunchDeck.Core.Tasks;

namespace LaunchDeck.Tests;

public sealed class TaskEngineTests
{
    [Fact]
    public void TaskManifest_SaveLoadRoundtrip_AndResolveWorkCommand_WithoutBatFiles()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"launchdeck-test-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        string manifestPath = Path.Combine(tempDir, "works.json");

        try
        {
            var manifest = new TaskManifest
            {
                Version = 1,
                Groups = [new WorkGroup { Id = "g-dev", Label = "Dev" }],
                Works =
                [
                    new WorkItem
                    {
                        Id = "hamster-client",
                        Label = "Hamster Client",
                        Group = "g-dev",
                        Vars = new Dictionary<string, string>
                        {
                            ["APPDIR"] = @"D:\HamsterWorld\client",
                            ["PORT_ARG"] = "--port 5175"
                        },
                        Steps =
                        [
                            new WorkStep { Type = "terminal", Cmd = "cd /d %APPDIR%" },
                            new WorkStep { Type = "terminal", Cmd = "npm run dev -- %PORT_ARG%" }
                        ]
                    }
                ]
            };

            TaskManifest.Save(manifestPath, manifest);
            TaskManifest reloaded = TaskManifest.Load(manifestPath);

            WorkItem? work = reloaded.FindWork("hamster-client");
            Assert.NotNull(work);

            ResolvedWorkCommand resolved = TaskManifest.ResolveWorkCommand(work!);
            Assert.True(resolved.IsTerminalWork);
            Assert.Equal(@"D:\HamsterWorld\client", resolved.WorkingDirectory);
            Assert.Equal("npm run dev -- --port 5175", resolved.TerminalCommand);
            Assert.Empty(Directory.GetFiles(tempDir, "*.bat"));
        }
        finally
        {
            try { Directory.Delete(tempDir, recursive: true); } catch { }
        }
    }

    [Fact]
    public void LogRingBuffer_EvictsOldLines_AndReadsTailFromLargeFile()
    {
        var ring = new LogRingBuffer(capacity: 3);
        ring.Append("line-1");
        ring.Append("line-2");
        ring.Append("line-3");
        ring.Append("line-4");
        Assert.Equal(["line-2", "line-3", "line-4"], ring.Snapshot());

        string tempLog = Path.Combine(Path.GetTempPath(), $"launchdeck-log-{Guid.NewGuid():N}.log");
        try
        {
            using (var sw = new StreamWriter(tempLog, false, Encoding.UTF8))
            {
                string pad = new('X', 200);
                for (int i = 1; i <= 15000; i++)
                {
                    sw.WriteLine($"[{i}] {pad}");
                }
            }

            Assert.True(new FileInfo(tempLog).Length > 2_000_000);
            IReadOnlyList<string> tail = LogRingBuffer.LoadTailFromFile(tempLog, maxLines: 5, maxBytes: 16384);
            Assert.Equal(5, tail.Count);
            Assert.StartsWith("[14996]", tail[0]);
            Assert.StartsWith("[15000]", tail[^1]);
        }
        finally
        {
            try { File.Delete(tempLog); } catch { }
        }
    }

    [Fact]
    public void AnsiParser_ParsesSgrColorsAndBoldSegments()
    {
        IReadOnlyList<AnsiSegment> segs = AnsiParser.ParseLine("\x1B[1;32mREADY\x1B[0m on http://localhost:5175");
        Assert.Equal(2, segs.Count);
        Assert.Equal("READY", segs[0].Text);
        Assert.Equal("#4ADE80", segs[0].ColorHex);
        Assert.True(segs[0].IsBold);
        Assert.Equal(" on http://localhost:5175", segs[1].Text);
        Assert.Null(segs[1].ColorHex);
        Assert.False(segs[1].IsBold);
    }

    [Fact]
    public void AnsiParser_ParseLineWithLinks_KeepsSplitColoredUrlAsSingleLink()
    {
        const string viteLine = "\x1B[32m  ➜  \x1B[0m\x1B[1mLocal:\x1B[22m   \x1B[36mhttp://localhost:\x1B[1m5173\x1B[22m/\x1B[39m";
        IReadOnlyList<LogRun> runs = AnsiParser.ParseLineWithLinks(viteLine);

        Assert.Equal("  ➜  Local:   http://localhost:5173/", string.Concat(runs.Select(r => r.Text)));

        var linkRuns = runs.Where(r => r.LinkUrl is not null).ToList();
        Assert.Equal(3, linkRuns.Count);
        Assert.All(linkRuns, r => Assert.Equal("http://localhost:5173/", r.LinkUrl));
        Assert.Equal("http://localhost:", linkRuns[0].Text);
        Assert.False(linkRuns[0].IsBold);
        Assert.Equal("5173", linkRuns[1].Text);
        Assert.True(linkRuns[1].IsBold);
        Assert.Equal("/", linkRuns[2].Text);
        Assert.False(linkRuns[2].IsBold);
    }

    [Fact]
    public void TaskSupervisor_EnforcesBurstLimit_AndDistinguishesStates()
    {
        bool externalRunning = false;
        using var supervisor = new TaskSupervisor(
            repoRoot: Path.GetTempPath(),
            jobPrefix: $"Local\\launchdeck-test-{Environment.ProcessId}-",
            externalDetector: _ => externalRunning);

        var work = new WorkItem { Id = "demo-work", Label = "Demo Work" };

        Assert.Equal(TaskRunState.Stopped, supervisor.GetState(work));
        externalRunning = true;
        Assert.Equal(TaskRunState.External, supervisor.GetState(work));

        DateTimeOffset t0 = DateTimeOffset.UtcNow;
        for (int i = 0; i < TaskSupervisor.MaxBurstLaunches; i++)
        {
            Assert.True(supervisor.TryReserveBurstSlot(work.Id, t0.AddSeconds(i)));
        }
        Assert.False(supervisor.TryReserveBurstSlot(work.Id, t0.AddSeconds(10)));
        Assert.True(supervisor.TryReserveBurstSlot(work.Id, t0.AddSeconds(65)));
    }

    [Fact]
    public void Win32JobObject_AssignsHiddenChild_FiresIocpOnStopSafe()
    {
        string testPrefix = $"Local\\launchdeck-test-{Environment.ProcessId}-{Guid.NewGuid():N}-";
        using var job = Win32JobObject.CreateNamed("ping-child", testPrefix, enableIocp: true);

        var zeroSignal = new ManualResetEventSlim(false);
        job.JobZeroProcesses += (_, _) => zeroSignal.Set();

        using var proc = new Process
        {
            StartInfo = new ProcessStartInfo
            {
                FileName = "cmd.exe",
                Arguments = "/c ping -n 10 127.0.0.1 >nul",
                CreateNoWindow = true,
                UseShellExecute = false
            }
        };

        Assert.True(proc.Start());
        try
        {
            Assert.True(job.AssignProcess(proc));
            Assert.True(job.IsProcessInJob(proc));
            Assert.Contains(proc.Id, job.GetMemberPids());

            int killed = job.StopSafe();
            Assert.True(killed >= 1);
            Assert.True(proc.WaitForExit(3000));
            Assert.True(zeroSignal.Wait(3000), "IOCP JOB_OBJECT_MSG_ACTIVE_PROCESS_ZERO did not fire within 3s");
        }
        finally
        {
            if (!proc.HasExited)
            {
                try { proc.Kill(entireProcessTree: true); } catch { }
            }
        }
    }

    [Fact]
    public void TaskManifest_CreateSlugId_GeneratesUniqueSlugs_AndSupportsCrudRoundtrip()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"launchdeck-crud-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        string manifestPath = Path.Combine(tempDir, "works.json");

        try
        {
            var manifest = new TaskManifest();
            string slug1 = manifest.CreateSlugId("My App Server");
            Assert.Equal("my-app-server", slug1);

            manifest.Works.Add(new WorkItem
            {
                Id = slug1,
                Label = "My App Server",
                Steps = [new WorkStep { Type = "terminal", Cmd = "npm run dev" }]
            });
            string slug2 = manifest.CreateSlugId("My App Server");
            Assert.Equal("my-app-server-2", slug2);

            TaskManifest.Save(manifestPath, manifest);
            var loaded = TaskManifest.Load(manifestPath);
            Assert.Single(loaded.Works);

            loaded.Works.RemoveAll(w => w.Id == slug1);
            TaskManifest.Save(manifestPath, loaded);
            Assert.Empty(TaskManifest.Load(manifestPath).Works);
        }
        finally
        {
            try { Directory.Delete(tempDir, recursive: true); } catch { }
        }
    }
}
