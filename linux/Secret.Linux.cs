using System.Runtime.InteropServices;
using System.Security.Cryptography;

namespace Rastro;

/// <summary>La sesión de la cuenta se cifra con una clave que guarda el llavero del escritorio (GNOME Keyring, KWallet…).
/// Si no hay llavero, la clave queda en un archivo que solo puede leer el usuario, fuera de la carpeta de datos: copiar esta no basta para entrar.</summary>
public sealed unsafe partial class Cloud
{
    const string Lib = "libsecret-1.so.0", G = "libglib-2.0.so.0";
    [LibraryImport(Lib)] private static partial int secret_password_storev_sync(nint schema, nint attributes, nint collection, nint label, nint password, nint cancel, nint* error);
    [LibraryImport(Lib)] private static partial nint secret_password_lookupv_sync(nint schema, nint attributes, nint cancel, nint* error);
    [LibraryImport(Lib)] private static partial void secret_password_free(nint p);
    [LibraryImport(G)] private static partial nint g_hash_table_new(nint hash, nint equal);
    [LibraryImport(G)] private static partial int g_hash_table_insert(nint t, nint k, nint v);
    [LibraryImport(G)] private static partial void g_error_free(nint e);

    static string MutexName(string dir) => @"Local\RastroNube-" + Convert.ToHexStringLower(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(dir)))[..12];

    static byte[]? secret;
    static readonly object secretGate = new();

    static string KeyFile => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData, Environment.SpecialFolderOption.Create), "rastro", "clave");

    static byte[]? Crypt(byte[] bytes, bool protect)
    {
        const int Nonce = 12, Tag = 16;
        if (SecretKey(protect) is not { } key) return null;
        using var aes = new AesGcm(key, Tag);
        if (protect)
        {
            var r = new byte[Nonce + Tag + bytes.Length];
            RandomNumberGenerator.Fill(r.AsSpan(0, Nonce));
            aes.Encrypt(r.AsSpan(0, Nonce), bytes, r.AsSpan(Nonce + Tag), r.AsSpan(Nonce, Tag));
            return r;
        }
        if (bytes.Length < Nonce + Tag) return null;
        var text = new byte[bytes.Length - Nonce - Tag];
        try { aes.Decrypt(bytes.AsSpan(0, Nonce), bytes.AsSpan(Nonce + Tag), bytes.AsSpan(Nonce, Tag), text); return text; }
        catch (CryptographicException) { return null; } // cifrado con otra clave
    }

    static byte[]? SecretKey(bool create)
    {
        lock (secretGate)
        {
            if (secret != null) return secret;
            if (File.Exists(KeyFile)) return secret = Decode(File.ReadAllText(KeyFile));
            if (Keyring(null) is { } saved) return secret = Decode(saved);
            if (!create) return null;
            var made = RandomNumberGenerator.GetBytes(32);
            string text = Convert.ToBase64String(made);
            if (Keyring(text) != text)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(KeyFile)!);
                using var f = new FileStream(KeyFile, new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write, UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite });
                f.Write(System.Text.Encoding.ASCII.GetBytes(text));
            }
            return secret = made;
        }
    }

    static byte[]? Decode(string text)
    {
        try { return Convert.FromBase64String(text.Trim()) is { Length: 32 } k ? k : null; }
        catch (FormatException) { return null; }
    }

    /// <summary>Guarda (o solo lee, con null) la clave en el llavero, y devuelve lo que este tiene. null si no hay llavero o no la tiene.</summary>
    static string? Keyring(string? save)
    {
        var strings = new List<nint>();
        nint S(string s) { nint p = Marshal.StringToCoTaskMemUTF8(s); strings.Add(p); return p; }
        // SecretSchema: nombre, opciones, 32 atributos {nombre, tipo} y 8 huecos reservados.
        nint schema = Marshal.AllocHGlobal(16 + 32 * 16 + 8 * 8), table = 0;
        try
        {
            new Span<byte>((void*)schema, 16 + 32 * 16 + 8 * 8).Clear();
            ((nint*)schema)[0] = S("rastro.Cuenta");
            ((nint*)schema)[2] = S("uso");
            nint glib = NativeLibrary.Load(G);
            table = g_hash_table_new(NativeLibrary.GetExport(glib, "g_str_hash"), NativeLibrary.GetExport(glib, "g_str_equal"));
            g_hash_table_insert(table, S("uso"), S("cuenta"));
            nint e = 0;
            if (save != null && secret_password_storev_sync(schema, table, 0, S("Rastro"), S(save), 0, &e) == 0) { if (e != 0) g_error_free(e); return null; }
            nint found = secret_password_lookupv_sync(schema, table, 0, &e);
            if (e != 0) g_error_free(e);
            if (found == 0) return null;
            string r = Marshal.PtrToStringUTF8(found)!;
            secret_password_free(found);
            return r;
        }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException) { return null; }
        finally
        {
            if (table != 0) g_hash_table_unref(table);
            Marshal.FreeHGlobal(schema);
            foreach (var p in strings) Marshal.FreeCoTaskMem(p);
        }
    }

    [LibraryImport(G)] private static partial void g_hash_table_unref(nint t);
}
