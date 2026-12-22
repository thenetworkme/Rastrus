using System.Net;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Rastro;

/// <summary>Code: 401 acceso denegado o sesión caducada, 403 GitHub sin activar en Supabase, 408 nadie terminó de entrar, 409 otra cuenta, 410 cancelado, 429 demasiados intentos, 502 la nube lo rechazó, 503 sin conexión.</summary>
public sealed class CloudException(int code, string message) : Exception(message) { public int Code => code; }

/// <summary>Cuenta y copia en Supabase. Sin cuenta no se conecta a nada, y la ventana solo deja entrar.
/// Todo es síncrono: el Mutex que evita que dos procesos sincronicen a la vez pertenece a un hilo.</summary>
public sealed unsafe partial class Cloud
{
    // Públicos por diseño: identifican el proyecto, no dan acceso. Los datos los protegen las reglas RLS de supabase/migrations.
    const string Url = "https://jprrimmvpiwxzupgkbur.supabase.co", Key = "sb_publishable_4WTFoiZyq6HCAu2kwzZVmg_mpS52zpI";
    const int Page = 1000, Batch = 200, MaxPhoto = 8 << 20;

    readonly string dir;
    readonly HttpClient http;
    readonly Action<Exception> log;
    string access = "";
    DateTime expires;

    public Cloud(string dir, Action<Exception> log, HttpMessageHandler? handler = null)
    {
        (this.dir, this.log) = (dir, log);
        http = new HttpClient(handler ?? new SocketsHttpHandler { AllowAutoRedirect = false, UseCookies = false, PooledConnectionLifetime = TimeSpan.FromMinutes(10) })
        {
            BaseAddress = new(Url), Timeout = TimeSpan.FromSeconds(60), MaxResponseContentBufferSize = 32 << 20,
        };
        http.DefaultRequestHeaders.Add("apikey", Key);
    }

    /// <summary>Hay una cuenta con la sesión iniciada en esta copia.</summary>
    public static bool On(Store s) => s.Get("cloud_token") is { Length: > 0 };

    /// <summary>Falta entrar para usar Rastro. Una sesión caducada no bloquea: sus datos siguen siendo de quien ya entró.</summary>
    public static bool Needed(Store s) => !On(s) && s.Get("cloud_error") != "401";

    // --- Cuenta ---

    /// <summary>Entra con GitHub en el navegador del usuario (OAuth con PKCE, como piden las apps de escritorio): Rastro nunca ve la contraseña,
    /// y el código que vuelve solo sirve junto al secreto que se queda en este proceso. open: abre la dirección.</summary>
    public void SignIn(Action<string> open, CancellationToken cancel, int seconds = 300)
    {
        using (var r = Parse(Send(HttpMethod.Get, "auth/v1/settings", auth: false)))
            if (!r.RootElement.GetProperty("external").GetProperty("github").GetBoolean()) throw new CloudException(403, "GitHub no está activado en Supabase");

        string secret = Random(), path = "/" + Random();
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        string code;
        try
        {
            string back = $"http://127.0.0.1:{((IPEndPoint)listener.LocalEndpoint).Port}{path}";
            open($"{Url}/auth/v1/authorize?provider=github&redirect_to={Uri.EscapeDataString(back)}&code_challenge={Base64Url(SHA256.HashData(Encoding.ASCII.GetBytes(secret)))}&code_challenge_method=s256");
            code = Wait(listener, path, cancel, seconds);
        }
        finally { listener.Stop(); }

        Alone(s =>
        {
            using var r = Parse(Send(HttpMethod.Post, "auth/v1/token?grant_type=pkce", Text(w => { w.WriteString("auth_code", code); w.WriteString("code_verifier", secret); }), auth: false));
            var user = r.RootElement.GetProperty("user");
            string id = user.GetProperty("id").GetString()!, email = Field(user, "email"), name = user.TryGetProperty("user_metadata", out var more) ? Field(more, "user_name") : "";
            if (s.Get("cloud_user") is { } old && old != id)
            {
                // Los datos de esta copia ya están en la otra cuenta: subirlos a esta los mezclaría. Mismo correo: la anterior se borró.
                if (email.Length == 0 || !email.Equals(s.Get("cloud_email"), StringComparison.OrdinalIgnoreCase))
                {
                    access = r.RootElement.GetProperty("access_token").GetString()!;
                    try { Send(HttpMethod.Post, "auth/v1/logout?scope=local"); } catch (CloudException) { }
                    access = "";
                    throw new CloudException(409, "Otra cuenta");
                }
                s.CloudForget();
            }
            s.Set("cloud_user", id);
            s.Set("cloud_email", email);
            s.Set("cloud_name", name.Length > 0 ? "@" + name : email);
            Keep(s, r.RootElement);
            s.Set("cloud_error", "");
        });
    }

    static string Field(JsonElement e, string name) => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString()! : "";
    static string Base64Url(byte[] b) => Convert.ToBase64String(b).TrimEnd('=').Replace('+', '-').Replace('/', '_');
    static string Random() => Base64Url(RandomNumberGenerator.GetBytes(48));

    /// <summary>Espera a que el navegador vuelva con el código. Solo escucha en este PC y solo atiende la ruta secreta.</summary>
    static string Wait(TcpListener listener, string path, CancellationToken cancel, int seconds)
    {
        for (long end = Environment.TickCount64 + seconds * 1000L; Environment.TickCount64 < end;)
        {
            if (cancel.IsCancellationRequested) throw new CloudException(410, "Cancelado");
            if (!listener.Pending()) { Thread.Sleep(100); continue; }
            try
            {
                using var client = listener.AcceptTcpClient();
                client.ReceiveTimeout = client.SendTimeout = 2000; // los navegadores abren conexiones de más
                using var stream = client.GetStream();
                var buf = new byte[8 * 1024];
                int n = 0;
                while (n < buf.Length && buf.AsSpan(0, n).IndexOf("\r\n\r\n"u8) < 0)
                {
                    int r = stream.Read(buf, n, buf.Length - n);
                    if (r == 0) break;
                    n += r;
                }
                var parts = Encoding.ASCII.GetString(buf, 0, n).Split("\r\n")[0].Split(' ');
                var target = parts.Length > 1 ? parts[1].Split('?', 2) : [""];
                bool ours = parts[0] == "GET" && target[0] == path;
                string? code = ours && target.Length > 1 ? target[1].Split('&').FirstOrDefault(p => p.StartsWith("code="))?[5..] : null;
                byte[] page = Encoding.UTF8.GetBytes($"<!doctype html><meta charset=utf-8><title>Rastro</title><body style=\"font:18px system-ui;display:grid;place-items:center;height:90vh\">{(code != null ? "Listo. Ya puedes cerrar esta pestaña y volver a Rastro." : "No se pudo entrar. Vuelve a Rastro e inténtalo otra vez.")}");
                stream.Write(Encoding.ASCII.GetBytes($"HTTP/1.1 {(ours ? 200 : 404)} X\r\nContent-Type: text/html; charset=utf-8\r\nContent-Length: {(ours ? page.Length : 0)}\r\nCache-Control: no-store\r\nReferrer-Policy: no-referrer\r\nContent-Security-Policy: default-src 'none'; style-src 'unsafe-inline'\r\nConnection: close\r\n\r\n"));
                if (ours) stream.Write(page);
                if (code != null) return Uri.UnescapeDataString(code);
                if (ours) throw new CloudException(401, "GitHub no dio acceso");
            }
            catch (Exception e) when (e is IOException or SocketException) { }
        }
        throw new CloudException(408, "Nadie terminó de entrar");
    }

    /// <summary>Cierra la sesión en esta copia. Recuerda la cuenta para no duplicar nada al volver.</summary>
    public void SignOut() => Alone(s =>
    {
        try
        {
            if (On(s)) { Renew(s); Send(HttpMethod.Post, "auth/v1/logout?scope=local"); }
        }
        catch (CloudException) { } // sin conexión basta con olvidarla aquí
        End(s);
        s.Set("cloud_error", "");
    });

    /// <summary>Cierra la sesión en todos los PC. Si la nube no lo confirma, falla y no cambia nada aquí: quien lo pide necesita saberlo.</summary>
    public void SignOutEverywhere() => Alone(s =>
    {
        Renew(s);
        Send(HttpMethod.Post, "auth/v1/logout?scope=global");
        End(s);
        s.Set("cloud_error", "");
    });

    /// <summary>Borra la cuenta y todo lo que hay en la nube. Lo local se queda.</summary>
    public void DeleteAccount() => Alone(s =>
    {
        Renew(s);
        string user = s.Get("cloud_user")!;
        while (true)
        {
            using var list = Parse(Send(HttpMethod.Post, "storage/v1/object/list/fotos", Text(w => { w.WriteString("prefix", user); w.WriteNumber("limit", 100); })));
            string[] names = [.. list.RootElement.EnumerateArray().Select(f => user + "/" + f.GetProperty("name").GetString())];
            if (names.Length == 0) break;
            using var gone = Parse(DeletePhotos(names));
            if (gone.RootElement.GetArrayLength() == 0) throw new CloudException(502, "No se pudieron borrar las fotos de la nube");
        }
        Send(HttpMethod.Post, "rest/v1/rpc/delete_account", Text(_ => { }));
        access = "";
        s.CloudForget();
    });

    // --- Sincronización ---

    /// <summary>Trae lo nuevo, lo une y sube lo que cambió aquí. No hace nada sin cuenta o si otro proceso ya está en ello.</summary>
    public void Sync()
    {
        try
        {
            Alone(s =>
            {
                if (!On(s)) return;
                try
                {
                    Renew(s);
                    Pull(s);
                    PushPhotos(s); // antes que las filas que las citan
                    Push(s);
                    PullPhotos(s);
                    s.Set("cloud_last", DateTimeOffset.UtcNow.ToUnixTimeMilliseconds().ToString());
                    s.Set("cloud_error", "");
                }
                catch (CloudException e)
                {
                    s.Set("cloud_error", e.Code.ToString());
                    throw;
                }
            }, wait: false);
        }
        catch (TimeoutException) { }
    }

    void Pull(Store s)
    {
        var changes = new Dictionary<string, List<JsonElement>>();
        var cursors = new Dictionary<string, long>();
        // Al revés: así, lo que cita una fila ya leída siempre llega después, aunque otro PC esté subiendo a la vez.
        foreach (var (kind, fields) in Store.CloudTables.Reverse())
        {
            var rows = changes[kind] = [];
            long rev = s.CloudCursor(kind);
            for (int got = -1; got != 0;)
            {
                using var page = Parse(Send(HttpMethod.Get, $"rest/v1/{kind}?select={string.Join(',', fields)},rev&rev=gt.{rev}&order=rev.asc&limit={Page}"));
                got = page.RootElement.GetArrayLength();
                foreach (var row in page.RootElement.EnumerateArray()) { rows.Add(row.Clone()); rev = row.GetProperty("rev").GetInt64(); }
            }
            cursors[kind] = rev;
        }
        if (changes.Values.All(c => c.Count == 0)) return;
        foreach (string photo in s.CloudMerge(changes, cursors)) File.Delete(PhotoFile(photo));
    }

    void Push(Store s)
    {
        var pending = s.CloudPending();
        foreach (var (kind, _) in Store.CloudTables)
            foreach (var rows in pending[kind].Chunk(Batch))
            {
                Send(HttpMethod.Post, $"rest/v1/{kind}?on_conflict=user_id,id", Content("[" + string.Join(',', rows.Select(r => r.body)) + "]"), prefer: "resolution=merge-duplicates,return=minimal");
                s.CloudSent(kind, rows);
            }
        // Fotos que ya nadie usa, cuando las filas que las citaban ya cambiaron.
        string[] unused = [.. s.CloudImagesSent().Except(s.CloudImages())];
        foreach (var some in unused.Chunk(100))
        {
            DeletePhotos([.. some.Select(p => s.Get("cloud_user") + "/" + p + ".jpg")]);
            foreach (string p in some) s.CloudImageSent(p, false);
        }
    }

    string PhotoFile(string name) => Path.Combine(dir, "fotos", name + ".jpg");

    void PushPhotos(Store s)
    {
        foreach (string name in s.CloudImages().Except(s.CloudImagesSent()))
            Photo(() =>
            {
                if (!File.Exists(PhotoFile(name))) return;
                var body = new ByteArrayContent(File.ReadAllBytes(PhotoFile(name)));
                body.Headers.ContentType = new("image/jpeg");
                Send(HttpMethod.Post, $"storage/v1/object/fotos/{s.Get("cloud_user")}/{name}.jpg", body, existing: true);
                s.CloudImageSent(name, true);
            });
    }

    void PullPhotos(Store s)
    {
        foreach (string name in s.CloudImages().Where(n => !File.Exists(PhotoFile(n))))
            Photo(() =>
            {
                byte[] jpeg = Send(HttpMethod.Get, $"storage/v1/object/authenticated/fotos/{s.Get("cloud_user")}/{name}.jpg");
                if (jpeg.Length is < 4 or > MaxPhoto || jpeg[0] != 0xFF || jpeg[1] != 0xD8) return;
                Directory.CreateDirectory(Path.Combine(dir, "fotos"));
                string part = PhotoFile(name) + ".parte";
                File.WriteAllBytes(part, jpeg);
                File.Move(part, PhotoFile(name), true);
                s.CloudImageSent(name, true);
            });
    }

    /// <summary>Una foto que falla no detiene al resto; sin conexión o sin sesión, sí.</summary>
    void Photo(Action work)
    {
        try { work(); }
        catch (CloudException e) when (e.Code == 502) { log(e); }
        catch (IOException e) { log(e); }
    }

    byte[] DeletePhotos(string[] names) => Send(HttpMethod.Delete, "storage/v1/object/fotos", Text(w =>
    {
        w.WriteStartArray("prefixes");
        foreach (string n in names) w.WriteStringValue(n);
        w.WriteEndArray();
    }));

    // --- Sesión con Supabase ---

    /// <summary>Consigue un token de acceso vigente. El de renovación cambia en cada uso y se guarda al momento.</summary>
    void Renew(Store s)
    {
        if (access.Length > 0 && DateTime.UtcNow < expires) return;
        string? saved = Unprotect(s.Get("cloud_token"));
        if (saved == null) { End(s); throw new CloudException(401, "Hay que volver a iniciar sesión"); }
        try
        {
            using var r = Parse(Send(HttpMethod.Post, "auth/v1/token?grant_type=refresh_token", Text(w => w.WriteString("refresh_token", saved)), auth: false));
            Keep(s, r.RootElement);
        }
        catch (CloudException e) when (e.Code is 401 or 403) { End(s); throw new CloudException(401, "La sesión caducó"); }
    }

    void Keep(Store s, JsonElement r)
    {
        s.Set("cloud_token", Protect(r.GetProperty("refresh_token").GetString()!));
        access = r.GetProperty("access_token").GetString()!;
        expires = DateTime.UtcNow.AddSeconds(r.GetProperty("expires_in").GetInt32() - 120);
    }

    void End(Store s)
    {
        access = "";
        s.Unset("cloud_token");
    }

    void Alone(Action<Store> work, bool wait = true)
    {
        using var mutex = new Mutex(false, @"Local\RastroNube:" + dir.ToLowerInvariant().Replace('\\', '/'));
        try { if (!mutex.WaitOne(wait ? 90_000 : 0)) throw new TimeoutException("Otra sincronización sigue en marcha"); }
        catch (AbandonedMutexException) { } // el otro proceso murió; ahora es nuestro
        try
        {
            using var s = new Store(Path.Combine(dir, "rastro.db"));
            work(s);
        }
        finally { mutex.ReleaseMutex(); }
    }

    // --- HTTP ---

    static StringContent Content(string json) => new(json, Encoding.UTF8, "application/json");
    static JsonDocument Parse(byte[] body) => JsonDocument.Parse(body);

    static StringContent Text(Action<Utf8JsonWriter> fields)
    {
        using var ms = new MemoryStream();
        using (var w = new Utf8JsonWriter(ms)) { w.WriteStartObject(); fields(w); w.WriteEndObject(); }
        return Content(Encoding.UTF8.GetString(ms.ToArray()));
    }

    /// <summary>Los errores llevan la ruta y el código del servidor, nunca el contenido ni las claves: acaban en errores.log.</summary>
    byte[] Send(HttpMethod method, string path, HttpContent? body = null, bool auth = true, string? prefer = null, bool existing = false)
    {
        using var q = new HttpRequestMessage(method, path) { Content = body };
        if (auth) q.Headers.Authorization = new AuthenticationHeaderValue("Bearer", access);
        if (prefer != null) q.Headers.Add("Prefer", prefer);
        int status;
        byte[] answer;
        try
        {
            using var r = http.Send(q);
            status = (int)r.StatusCode;
            using var ms = new MemoryStream();
            r.Content.ReadAsStream().CopyTo(ms);
            answer = ms.ToArray();
            if (r.IsSuccessStatusCode) return answer;
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or IOException) { throw new CloudException(503, "Sin conexión con la nube: " + e.GetType().Name); }

        string code = "";
        try
        {
            using var doc = Parse(answer);
            foreach (string f in (string[])["error_code", "code", "statusCode", "error"])
                if (code.Length == 0 && doc.RootElement.ValueKind == JsonValueKind.Object && doc.RootElement.TryGetProperty(f, out var v) && v.ValueKind == JsonValueKind.String) code = v.GetString()!;
            if (existing && (status == 409 || doc.RootElement.TryGetProperty("statusCode", out var c) && c.ToString() == "409")) return answer; // ya estaba subida
        }
        catch (JsonException) { }
        if (code.Length > 60) code = code[..60];
        bool login = path.StartsWith("auth/");
        int kind = status == 429 ? 429
            : status >= 500 ? 503
            : code is "signup_disabled" or "provider_disabled" ? 403
            : status == 401 || login && status is 400 or 403 or 404 ? 401
            : 502;
        if (kind == 401) access = "";
        throw new CloudException(kind, $"Nube: {method} {path.Split('?')[0].Split("/fotos/")[0]} respondió {status} {code}");
    }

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

    static string Protect(string text) => Convert.ToBase64String(Crypt(Encoding.UTF8.GetBytes(text), true) ?? throw new InvalidOperationException("Windows no pudo cifrar la sesión"));

    static string? Unprotect(string? saved)
    {
        if (string.IsNullOrEmpty(saved)) return null;
        try { return Crypt(Convert.FromBase64String(saved), false) is { } b ? Encoding.UTF8.GetString(b) : null; }
        catch (FormatException) { return null; }
    }
}
