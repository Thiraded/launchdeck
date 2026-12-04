using System.Runtime.InteropServices;

namespace LaunchDeck.Core.System;

/// <summary>
/// Creates, inspects, and removes the LaunchDeck Desktop shortcut (.lnk) using ShellLink COM interop.
/// </summary>
public sealed class DesktopShortcutService
{
    private readonly string _desktopDirectory;
    private readonly string _shortcutName;

    public DesktopShortcutService(string? desktopDirectory = null, string shortcutName = "LaunchDeck")
    {
        _desktopDirectory = string.IsNullOrWhiteSpace(desktopDirectory)
            ? Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory)
            : desktopDirectory;
        _shortcutName = string.IsNullOrWhiteSpace(shortcutName) ? "LaunchDeck" : shortcutName;
    }

    public string ShortcutPath => Path.Combine(_desktopDirectory, $"{_shortcutName}.lnk");

    public bool Exists() => File.Exists(ShortcutPath);

    public string CreateOrUpdateShortcut(string? targetExePath = null, string? description = null)
    {
        string? resolvedTarget = targetExePath ?? Environment.ProcessPath;
        if (string.IsNullOrWhiteSpace(resolvedTarget))
        {
            throw new InvalidOperationException("Cannot determine LaunchDeck executable path for shortcut creation.");
        }

        string? parentDir = Path.GetDirectoryName(ShortcutPath);
        if (!string.IsNullOrEmpty(parentDir))
        {
            Directory.CreateDirectory(parentDir);
        }

        var shellLink = (IShellLinkW)(object)new ShellLinkCoClass();
        try
        {
            shellLink.SetPath(resolvedTarget);
            string? workingDir = Path.GetDirectoryName(resolvedTarget);
            if (!string.IsNullOrEmpty(workingDir))
            {
                shellLink.SetWorkingDirectory(workingDir);
            }
            shellLink.SetDescription(string.IsNullOrWhiteSpace(description) ? "LaunchDeck - Floating Workspace & Service Deck" : description);
            shellLink.SetIconLocation(resolvedTarget, 0);

            var persistFile = (IPersistFile)shellLink;
            persistFile.Save(ShortcutPath, fRemember: true);
        }
        finally
        {
            if (Marshal.IsComObject(shellLink))
            {
                Marshal.FinalReleaseComObject(shellLink);
            }
        }

        return ShortcutPath;
    }

    public bool RemoveShortcut()
    {
        if (!File.Exists(ShortcutPath))
        {
            return false;
        }

        File.Delete(ShortcutPath);
        return true;
    }

    [ComImport]
    [Guid("00021401-0000-0000-C000-000000000046")]
    private sealed class ShellLinkCoClass
    {
    }

    [ComImport]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    [Guid("000214F9-0000-0000-C000-000000000046")]
    private interface IShellLinkW
    {
        void GetPath([Out, MarshalAs(UnmanagedType.LPWStr)] global::System.Text.StringBuilder pszFile, int cchMaxPath, nint pfd, uint fFlags);
        void GetIDList(out nint ppidl);
        void SetIDList(nint pidl);
        void GetDescription([Out, MarshalAs(UnmanagedType.LPWStr)] global::System.Text.StringBuilder pszName, int cchMaxName);
        void SetDescription([MarshalAs(UnmanagedType.LPWStr)] string pszName);
        void GetWorkingDirectory([Out, MarshalAs(UnmanagedType.LPWStr)] global::System.Text.StringBuilder pszDir, int cchMaxPath);
        void SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string pszDir);
        void GetArguments([Out, MarshalAs(UnmanagedType.LPWStr)] global::System.Text.StringBuilder pszArgs, int cchMaxPath);
        void SetArguments([MarshalAs(UnmanagedType.LPWStr)] string pszArgs);
        void GetHotkey(out short pwHotkey);
        void SetHotkey(short wHotkey);
        void GetShowCmd(out int piShowCmd);
        void SetShowCmd(int iShowCmd);
        void GetIconLocation([Out, MarshalAs(UnmanagedType.LPWStr)] global::System.Text.StringBuilder pszIconPath, int cchIconPath, out int piIcon);
        void SetIconLocation([MarshalAs(UnmanagedType.LPWStr)] string pszIconPath, int iIcon);
        void SetRelativePath([MarshalAs(UnmanagedType.LPWStr)] string pszPathRel, uint dwReserved);
        void Resolve(nint hwnd, uint fFlags);
        void SetPath([MarshalAs(UnmanagedType.LPWStr)] string pszFile);
    }

    [ComImport]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    [Guid("0000010B-0000-0000-C000-000000000046")]
    private interface IPersistFile
    {
        void GetClassID(out Guid pClassID);
        [PreserveSig]
        int IsDirty();
        void Load([MarshalAs(UnmanagedType.LPWStr)] string pszFileName, uint dwMode);
        void Save([MarshalAs(UnmanagedType.LPWStr)] string pszFileName, [MarshalAs(UnmanagedType.Bool)] bool fRemember);
        void SaveCompleted([MarshalAs(UnmanagedType.LPWStr)] string pszFileName);
        void GetCurFile([MarshalAs(UnmanagedType.LPWStr)] out string ppszFileName);
    }
}
