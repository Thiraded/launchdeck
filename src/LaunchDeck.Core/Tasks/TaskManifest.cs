using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace LaunchDeck.Core.Tasks;

public sealed class TaskManifest
{
    [JsonPropertyName("version")]
    public int Version { get; set; } = 1;

    [JsonPropertyName("groups")]
    public List<WorkGroup> Groups { get; set; } = [];

    [JsonPropertyName("works")]
    public List<WorkItem> Works { get; set; } = [];

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true
    };

    public WorkItem? FindWork(string id) =>
        Works.FirstOrDefault(w => string.Equals(w.Id, id, StringComparison.Ordinal));

    public string CreateSlugId(string label)
    {
        var sb = new StringBuilder();
        bool prevDash = false;
        foreach (char ch in (label ?? string.Empty).Trim().ToLowerInvariant())
        {
            if (char.IsLetterOrDigit(ch))
            {
                sb.Append(ch);
                prevDash = false;
            }
            else if (!prevDash && sb.Length > 0)
            {
                sb.Append('-');
                prevDash = true;
            }
        }
        string stem = sb.ToString().Trim('-');
        if (stem.Length > 28)
        {
            stem = stem[..28].Trim('-');
        }
        if (string.IsNullOrEmpty(stem))
        {
            stem = "work";
        }

        string candidate = stem;
        int n = 2;
        while (FindWork(candidate) is not null)
        {
            candidate = $"{stem}-{n}";
            n++;
        }
        return candidate;
    }

    public static TaskManifest Load(string path)
    {
        if (!File.Exists(path))
        {
            return new TaskManifest();
        }

        string raw = File.ReadAllText(path);
        var manifest = JsonSerializer.Deserialize<TaskManifest>(raw, JsonOptions) ?? new TaskManifest();
        manifest.Groups ??= [];
        manifest.Works ??= [];
        return manifest;
    }

    public static void Save(string path, TaskManifest manifest)
    {
        ArgumentNullException.ThrowIfNull(manifest);
        string? dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir))
        {
            Directory.CreateDirectory(dir);
        }

        string tempPath = $"{path}.{Guid.NewGuid():N}.tmp";
        string json = JsonSerializer.Serialize(manifest, JsonOptions);
        File.WriteAllText(tempPath, json);
        File.Move(tempPath, path, overwrite: true);
    }

    public static ResolvedWorkCommand ResolveWorkCommand(WorkItem work, string? fallbackWorkingDirectory = null)
    {
        ArgumentNullException.ThrowIfNull(work);

        var resolvedVars = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (work.Vars is not null)
        {
            foreach (var kv in work.Vars)
            {
                if (!string.IsNullOrWhiteSpace(kv.Key))
                {
                    resolvedVars[kv.Key] = ExpandVars(kv.Value, work.Vars);
                }
            }
        }

        string workingDir = fallbackWorkingDirectory ?? Directory.GetCurrentDirectory();
        var terminalCommands = new List<string>();
        var appCommands = new List<string>();

        foreach (WorkStep step in work.Steps ?? [])
        {
            string rawCmd = (step.Cmd ?? string.Empty).Trim();
            if (string.IsNullOrEmpty(rawCmd))
            {
                continue;
            }

            string expanded = ExpandVars(rawCmd, resolvedVars);
            string type = string.IsNullOrWhiteSpace(step.Type) ? "terminal" : step.Type.Trim();

            if (string.Equals(type, "app", StringComparison.OrdinalIgnoreCase))
            {
                appCommands.Add(expanded);
                continue;
            }

            if (TryExtractCdTarget(expanded, out string? cdTarget))
            {
                workingDir = cdTarget!;
                continue;
            }

            terminalCommands.Add(expanded);
        }

        string? combinedTerminal = terminalCommands.Count switch
        {
            0 => null,
            1 => terminalCommands[0],
            _ => string.Join(" & ", terminalCommands)
        };

        return new ResolvedWorkCommand(
            WorkingDirectory: workingDir,
            EnvironmentVariables: resolvedVars,
            TerminalCommand: combinedTerminal,
            AppCommands: appCommands,
            IsTerminalWork: combinedTerminal is not null);
    }

    public static string ExpandVars(string input, IReadOnlyDictionary<string, string>? vars)
    {
        if (string.IsNullOrEmpty(input))
        {
            return string.Empty;
        }

        return ExpandRecursive(input, vars, new HashSet<string>(StringComparer.OrdinalIgnoreCase));
    }

    private static readonly Regex VarPattern = new(@"%([A-Za-z_][A-Za-z0-9_]*)%", RegexOptions.Compiled);

    private static string ExpandRecursive(string input, IReadOnlyDictionary<string, string>? vars, HashSet<string> seen)
    {
        return VarPattern.Replace(input, match =>
        {
            string key = match.Groups[1].Value;
            if (!seen.Add(key))
            {
                return match.Value;
            }
            try
            {
                if (vars is not null && vars.TryGetValue(key, out string? val))
                {
                    return ExpandRecursive(val, vars, seen);
                }
                string? env = Environment.GetEnvironmentVariable(key);
                return env ?? match.Value;
            }
            finally
            {
                seen.Remove(key);
            }
        });
    }

    private static bool TryExtractCdTarget(string cmd, out string? target)
    {
        target = null;
        if (!cmd.StartsWith("cd", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        string rest = cmd[2..].Trim();
        if (rest.StartsWith("/d", StringComparison.OrdinalIgnoreCase))
        {
            rest = rest[2..].Trim();
        }
        if (string.IsNullOrEmpty(rest))
        {
            return false;
        }

        if (rest.Length >= 2 && rest[0] == '"' && rest[^1] == '"')
        {
            rest = rest[1..^1];
        }

        target = rest;
        return !string.IsNullOrWhiteSpace(target);
    }
}

public sealed class WorkGroup
{
    [JsonPropertyName("id")]
    public string Id { get; set; } = string.Empty;

    [JsonPropertyName("label")]
    public string Label { get; set; } = string.Empty;
}

public sealed class WorkItem
{
    [JsonPropertyName("id")]
    public string Id { get; set; } = string.Empty;

    [JsonPropertyName("label")]
    public string Label { get; set; } = string.Empty;

    [JsonPropertyName("group")]
    public string? Group { get; set; }

    [JsonPropertyName("icon")]
    public string? Icon { get; set; }

    [JsonPropertyName("match")]
    public string? Match { get; set; }

    [JsonPropertyName("hotkey")]
    public string? Hotkey { get; set; }

    [JsonPropertyName("log")]
    public string? Log { get; set; }

    [JsonPropertyName("vars")]
    public Dictionary<string, string>? Vars { get; set; }

    [JsonPropertyName("steps")]
    public List<WorkStep>? Steps { get; set; }
}

public sealed class WorkStep
{
    [JsonPropertyName("type")]
    public string Type { get; set; } = "terminal";

    [JsonPropertyName("cmd")]
    public string Cmd { get; set; } = string.Empty;
}

public sealed record ResolvedWorkCommand(
    string WorkingDirectory,
    IReadOnlyDictionary<string, string> EnvironmentVariables,
    string? TerminalCommand,
    IReadOnlyList<string> AppCommands,
    bool IsTerminalWork);
