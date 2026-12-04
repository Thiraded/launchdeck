using Microsoft.Win32;

namespace LaunchDeck.Core.System;

/// <summary>
/// Abstraction over Windows Run registry key operations for testability.
/// </summary>
public interface IStartupRegistryStore
{
    string? GetValue(string name);
    void SetValue(string name, string value);
    void DeleteValue(string name);
}

/// <summary>
/// Reads and writes HKCU\SOFTWARE\Microsoft\Windows\CurrentVersion\Run.
/// </summary>
public sealed class WindowsRunRegistryStore : IStartupRegistryStore
{
    private const string RunKeyPath = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Run";

    public string? GetValue(string name)
    {
        using RegistryKey? key = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: false);
        return key?.GetValue(name) as string;
    }

    public void SetValue(string name, string value)
    {
        using RegistryKey key = Registry.CurrentUser.CreateSubKey(RunKeyPath, writable: true);
        key.SetValue(name, value, RegistryValueKind.String);
    }

    public void DeleteValue(string name)
    {
        using RegistryKey? key = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: true);
        if (key?.GetValue(name) is not null)
        {
            key.DeleteValue(name, throwOnMissingValue: false);
        }
    }
}

/// <summary>
/// Manages LaunchDeck Windows auto-startup registration.
/// </summary>
public sealed class StartupRegistrationService
{
    private readonly IStartupRegistryStore _store;
    private readonly string _valueName;

    public StartupRegistrationService(IStartupRegistryStore? store = null, string valueName = "LaunchDeck")
    {
        _store = store ?? new WindowsRunRegistryStore();
        _valueName = string.IsNullOrWhiteSpace(valueName) ? "LaunchDeck" : valueName;
    }

    public bool IsEnabled() => !string.IsNullOrWhiteSpace(_store.GetValue(_valueName));

    public string? GetRegisteredCommand() => _store.GetValue(_valueName);

    public void SetEnabled(bool enabled, string? executablePath = null)
    {
        if (!enabled)
        {
            _store.DeleteValue(_valueName);
            return;
        }

        string? resolved = executablePath ?? Environment.ProcessPath;
        if (string.IsNullOrWhiteSpace(resolved))
        {
            throw new InvalidOperationException("Cannot determine LaunchDeck executable path for startup registration.");
        }

        string fileName = Path.GetFileName(resolved);
        if (string.Equals(fileName, "dotnet.exe", StringComparison.OrdinalIgnoreCase)
            || string.Equals(fileName, "dotnet", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("Startup registration requires a built LaunchDeck executable (not dotnet.exe host).");
        }

        _store.SetValue(_valueName, $"\"{resolved}\"");
    }
}
