using System;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;
using AppLock.Core.Abstractions;
using AppLock.Core.Interop;

namespace AppLock.Core.Security;

/// <summary>
/// Wraps DPAPI (CryptProtectData) at CurrentUser scope, with a fixed application entropy.
///
/// Why this matters for a 4-digit PIN: 10,000 candidates fall to a GPU in milliseconds, so PBKDF2
/// alone cannot protect an offline copy of the file. Wrapping the verifier in DPAPI ties it to the
/// Windows account's master key, so an attacker who merely copies state.dat to another machine
/// cannot even begin to test candidates. See docs/05-seguridad-limitaciones.md.
///
/// P/Invoke is used instead of System.Security.Cryptography.ProtectedData to keep the project free
/// of NuGet packages.
/// </summary>
public sealed class DpapiProtector : ISecretProtector
{
    private static readonly byte[] ApplicationEntropy =
        Encoding.UTF8.GetBytes("AppLock.Desktop/v1/state-entropy");

    public byte[] Protect(byte[] plaintext)
    {
        ArgumentNullException.ThrowIfNull(plaintext);
        return Transform(plaintext, protect: true);
    }

    public byte[] Unprotect(byte[] ciphertext)
    {
        ArgumentNullException.ThrowIfNull(ciphertext);
        return Transform(ciphertext, protect: false);
    }

    private static byte[] Transform(byte[] input, bool protect)
    {
        var inputHandle = GCHandle.Alloc(input, GCHandleType.Pinned);
        var entropyHandle = GCHandle.Alloc(ApplicationEntropy, GCHandleType.Pinned);
        var output = default(NativeMethods.DATA_BLOB);

        try
        {
            var inBlob = new NativeMethods.DATA_BLOB
            {
                cbData = input.Length,
                pbData = inputHandle.AddrOfPinnedObject(),
            };
            var entropyBlob = new NativeMethods.DATA_BLOB
            {
                cbData = ApplicationEntropy.Length,
                pbData = entropyHandle.AddrOfPinnedObject(),
            };

            var ok = protect
                ? NativeMethods.CryptProtectData(ref inBlob, "AppLock", ref entropyBlob,
                    IntPtr.Zero, IntPtr.Zero, NativeMethods.CRYPTPROTECT_UI_FORBIDDEN, out output)
                : NativeMethods.CryptUnprotectData(ref inBlob, IntPtr.Zero, ref entropyBlob,
                    IntPtr.Zero, IntPtr.Zero, NativeMethods.CRYPTPROTECT_UI_FORBIDDEN, out output);

            if (!ok)
                throw new Win32Exception(Marshal.GetLastWin32Error(),
                    protect ? "CryptProtectData failed." : "CryptUnprotectData failed.");

            var result = new byte[output.cbData];
            Marshal.Copy(output.pbData, result, 0, output.cbData);
            return result;
        }
        finally
        {
            if (output.pbData != IntPtr.Zero)
                NativeMethods.LocalFree(output.pbData);
            if (inputHandle.IsAllocated)
                inputHandle.Free();
            if (entropyHandle.IsAllocated)
                entropyHandle.Free();
        }
    }
}

/// <summary>
/// Escape hatch for environments where DPAPI is unavailable (rare, but a corrupt profile can do it).
/// Data is stored unencrypted; the store logs a loud warning when this is used.
/// </summary>
public sealed class PassthroughProtector : ISecretProtector
{
    public byte[] Protect(byte[] plaintext) => plaintext;
    public byte[] Unprotect(byte[] ciphertext) => ciphertext;
}
