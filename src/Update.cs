using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Rastro;

/// <summary>Versiones nuevas. Se descargan solas y se instalan cuando el usuario lo pide. Solo vale un instalador firmado con la clave
/// de Rastro, que no está en el repositorio ni en GitHub: entrar en la cuenta que los publica no basta para colar uno.</summary>
public sealed class Update
{
    const string Url = "https://github.com/thenetworkme/Rastrus/releases/latest/download/";
    const string Key = "MFkwEwYHKoZIzj0CAQYIKoZIzj0DAQcDQgAE1RyGc32O30LZ/hb5zUtd77Hb9i/pyvxOxaifsC4GY+NIS1Myqj28mWwPOlZN6fRM0Xniec4mOHqSk3AURukPFA==";
    const long MaxSize = 200 << 20;

    sealed record Release(string Version, string File, long Size, string Hash);

    public static string Current => typeof(Update).Assembly.GetName().Version!.ToString(3);

    /// <summary>Solo se actualiza la copia que puso el instalador, no una de desarrollo.</summary>
    public static bool Installed => File.Exists(Path.Combine(AppContext.BaseDirectory, "unins000.exe"));

    readonly string folder, key, current;
    readonly HttpClient http;

    public Update(string dir, HttpMessageHandler? handler = null, string? key = null, string? current = null)
    {
        (folder, this.key, this.current) = (Path.Combine(dir, "actualizacion"), key ?? Key, current ?? Current);
        // GitHub responde con una redirección a otro servidor suyo; .NET no sigue ninguna que baje de https a http.
        http = new HttpClient(handler ?? new SocketsHttpHandler { UseCookies = false }) { BaseAddress = new(Url), Timeout = TimeSpan.FromMinutes(10) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("Rastro"); // no dice nada más de quien pregunta
    }

    string Note => Path.Combine(folder, "version.json");

    /// <summary>Descarga la versión nueva, si la hay. Devuelve cuál queda lista para instalar, o "".</summary>
    public string Check()
    {
        byte[] note;
        using (var r = Get("version.json"))
        {
            if (r == null) return Ready() is { } had ? had.version : "";
            note = Read(r, 10_000);
        }
        if (Verify(note) is not { } next) { Clean(); return ""; } // la publicada es esta o una anterior
        if (Ready() is { } ready && ready.version == next.Version) return next.Version;

        Clean();
        Directory.CreateDirectory(folder);
        string part = Path.Combine(folder, "descarga.parte");
        using (var r = Get(next.File) ?? throw new IOException("Falta el instalador publicado"))
        using (var from = r.Content.ReadAsStream())
        using (var to = File.Create(part))
        {
            var buf = new byte[81920];
            long total = 0;
            for (int n; (n = from.Read(buf)) > 0; to.Write(buf, 0, n))
                if ((total += n) > next.Size) throw new InvalidDataException("El instalador descargado es más grande de lo anunciado");
        }
        if (!Same(part, next)) { File.Delete(part); throw new InvalidDataException("El instalador descargado no coincide con el firmado"); }
        File.Move(part, Path.Combine(folder, next.File), true);
        File.WriteAllBytes(Note, note);
        return next.Version;
    }

    /// <summary>La versión descargada, comprobada otra vez entera: se llama justo antes de ejecutarla.</summary>
    public (string version, string file)? Ready()
    {
        if (!File.Exists(Note) || Verify(File.ReadAllBytes(Note)) is not { } r) return null;
        string file = Path.Combine(folder, r.File);
        return File.Exists(file) && Same(file, r) ? (r.Version, file) : null;
    }

    public static bool Newer(string? version, string than) => Version.TryParse(version, out var v) && v > Version.Parse(than);

    void Clean() { if (Directory.Exists(folder)) Directory.Delete(folder, true); }

    /// <summary>null si no es más nueva que esta. Sin una firma válida, falla.</summary>
    Release? Verify(byte[] note)
    {
        using var doc = JsonDocument.Parse(note);
        var e = doc.RootElement;
        string version = e.GetProperty("version").GetString()!, hash = e.GetProperty("sha256").GetString()!;
        long size = e.GetProperty("size").GetInt64();
        using var signer = ECDsa.Create();
        signer.ImportSubjectPublicKeyInfo(Convert.FromBase64String(key), out _);
        if (!signer.VerifyData(Encoding.UTF8.GetBytes($"Rastro|{version}|{size}|{hash}"), Convert.FromBase64String(e.GetProperty("firma").GetString()!), HashAlgorithmName.SHA256))
            throw new InvalidDataException("La versión publicada no lleva la firma de Rastro");
        if (size is < 1 or > MaxSize || !Version.TryParse(version, out var v)) throw new InvalidDataException("Versión publicada no válida");
        return Newer(version, current) ? new(version, $"Rastro-{v}-instalador.exe", size, hash) : null;
    }

    static bool Same(string file, Release r)
    {
        using var f = File.OpenRead(file);
        return f.Length == r.Size && Convert.ToHexString(SHA256.HashData(f)).Equals(r.Hash, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>null si no hay nada publicado o no hay conexión.</summary>
    HttpResponseMessage? Get(string file)
    {
        try
        {
            var r = http.Send(new(HttpMethod.Get, file), HttpCompletionOption.ResponseHeadersRead);
            if (r.IsSuccessStatusCode) return r;
            r.Dispose();
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException) { }
        return null;
    }

    static byte[] Read(HttpResponseMessage r, int max)
    {
        using var s = r.Content.ReadAsStream();
        var buf = new byte[max];
        return buf[..s.ReadAtLeast(buf, max, false)];
    }
}
