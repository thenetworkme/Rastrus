using System.Runtime.InteropServices;

namespace Rastro;

public sealed unsafe partial class Cloud
{
    static string MutexName(string dir) => @"Local\RastroNube:" + dir.ToLowerInvariant().Replace('\\', '/');

    // --- El token se guarda cifrado con la cuenta de Windows (DPAPI): copiar la base a otro PC no sirve para entrar ---

    [StructLayout(LayoutKind.Sequential)] struct Blob { public uint size; public byte* data; }
    [LibraryImport("crypt32")] private static partial int CryptProtectData(Blob* input, nint name, nint entropy, nint reserved, nint prompt, uint flags, Blob* output);
    [LibraryImport("crypt32")] private static partial int CryptUnprotectData(Blob* input, nint name, nint entropy, nint reserved, nint prompt, uint flags, Blob* output);
    [LibraryImport("kernel32")] private static partial nint LocalFree(byte* p);

    static byte[]? Crypt(byte[] bytes, bool protect)
    {
        fixed (byte* p = bytes)
        {
            Blob from = new() { size = (uint)bytes.Length, data = p }, to = default;
            int ok = protect ? CryptProtectData(&from, 0, 0, 0, 0, 1 /* sin ventanas */, &to) : CryptUnprotectData(&from, 0, 0, 0, 0, 1, &to);
            if (ok == 0) return null;
            var r = new Span<byte>(to.data, (int)to.size).ToArray();
            LocalFree(to.data);
            return r;
        }
    }
}
