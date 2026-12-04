using System.ComponentModel;
using System.Runtime.InteropServices;

namespace LaunchDeck.Core.GoogleTasks;

/// <summary>
/// Encrypts and decrypts user-scoped secrets at rest via Windows DPAPI (crypt32.dll)
/// without requiring System.Security.Cryptography.ProtectedData NuGet packages.
/// </summary>
public static class DpapiProtector
{
    private const int CryptProtectUiForbidden = 0x01;

    [StructLayout(LayoutKind.Sequential)]
    private struct DataBlob
    {
        public int cbData;
        public IntPtr pbData;
    }

    [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CryptProtectData(
        ref DataBlob pDataIn,
        string? szDataDescr,
        IntPtr pOptionalEntropy,
        IntPtr pvReserved,
        IntPtr pPromptStruct,
        int dwFlags,
        out DataBlob pDataOut);

    [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CryptUnprotectData(
        ref DataBlob pDataIn,
        IntPtr ppszDataDescr,
        IntPtr pOptionalEntropy,
        IntPtr pvReserved,
        IntPtr pPromptStruct,
        int dwFlags,
        out DataBlob pDataOut);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr LocalFree(IntPtr hMem);

    public static byte[] Protect(byte[] plaintext)
    {
        ArgumentNullException.ThrowIfNull(plaintext);
        if (plaintext.Length == 0)
        {
            return [];
        }

        var inBlob = default(DataBlob);
        var outBlob = default(DataBlob);
        try
        {
            inBlob.cbData = plaintext.Length;
            inBlob.pbData = Marshal.AllocHGlobal(plaintext.Length);
            Marshal.Copy(plaintext, 0, inBlob.pbData, plaintext.Length);

            if (!CryptProtectData(ref inBlob, null, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, CryptProtectUiForbidden, out outBlob))
            {
                throw new Win32Exception(Marshal.GetLastWin32Error(), "DPAPI CryptProtectData failed.");
            }

            byte[] result = new byte[outBlob.cbData];
            if (outBlob.cbData > 0)
            {
                Marshal.Copy(outBlob.pbData, result, 0, outBlob.cbData);
            }
            return result;
        }
        finally
        {
            if (inBlob.pbData != IntPtr.Zero)
            {
                Marshal.FreeHGlobal(inBlob.pbData);
            }
            if (outBlob.pbData != IntPtr.Zero)
            {
                LocalFree(outBlob.pbData);
            }
        }
    }

    public static byte[] Unprotect(byte[] ciphertext)
    {
        ArgumentNullException.ThrowIfNull(ciphertext);
        if (ciphertext.Length == 0)
        {
            return [];
        }

        var inBlob = default(DataBlob);
        var outBlob = default(DataBlob);
        try
        {
            inBlob.cbData = ciphertext.Length;
            inBlob.pbData = Marshal.AllocHGlobal(ciphertext.Length);
            Marshal.Copy(ciphertext, 0, inBlob.pbData, ciphertext.Length);

            if (!CryptUnprotectData(ref inBlob, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, CryptProtectUiForbidden, out outBlob))
            {
                throw new Win32Exception(Marshal.GetLastWin32Error(), "DPAPI CryptUnprotectData failed.");
            }

            byte[] result = new byte[outBlob.cbData];
            if (outBlob.cbData > 0)
            {
                Marshal.Copy(outBlob.pbData, result, 0, outBlob.cbData);
            }
            return result;
        }
        finally
        {
            if (inBlob.pbData != IntPtr.Zero)
            {
                Marshal.FreeHGlobal(inBlob.pbData);
            }
            if (outBlob.pbData != IntPtr.Zero)
            {
                LocalFree(outBlob.pbData);
            }
        }
    }
}
