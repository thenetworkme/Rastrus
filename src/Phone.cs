using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Rastro;

/// <summary>Los avisos del pomodoro en el teléfono, con la app ntfy. Solo si el usuario los activa, y sin decir nada de lo que hace.
/// Al empezar el descanso se deja programado en ntfy el de volver, así llega aunque el PC se suspenda.
/// Ajustes: phone_on, phone_topic, phone_want (lo que debería estar programado: "fin,minutos") y phone_sent (lo que ya lo está: "fin,canal,cuándo se programó").</summary>
public sealed class Phone
{
    const string Url = "https://ntfy.sh/";
    const int Settle = 6_000; // ntfy responde que canceló, pero no lo hace si acaba de recibirlo
    const int Soonest = 11_000; // no programa a menos de 10 s

    readonly HttpClient http;
    readonly Action<int> sleep;
    readonly Func<long> clock;

    public Phone(HttpMessageHandler? handler = null, Action<int>? sleep = null, Func<long>? clock = null)
    {
        http = new HttpClient(handler ?? new SocketsHttpHandler { AllowAutoRedirect = false, UseCookies = false }) { BaseAddress = new(Url), Timeout = TimeSpan.FromSeconds(15) };
        this.sleep = sleep ?? Thread.Sleep;
        this.clock = clock ?? (() => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
    }

    /// <summary>Quien sepa el nombre del canal puede leerlo: hace de contraseña. Sin letras que se confundan al escribirlo.</summary>
    public static string NewTopic() => "rastro-" + RandomNumberGenerator.GetString("abcdefghjkmnpqrstuvwxyz23456789", 12);

    public static bool On(Store s) => s.Get("phone_on") == "1" && s.Get("phone_topic") is { Length: > 0 };

    /// <summary>El aviso de volver de ese descanso ya está en manos de ntfy.</summary>
    public static bool Planned(Store s, long end) => (s.Get("phone_sent") ?? "").StartsWith(end + ",");

    public void Test(string topic) => Publish(topic, "Rastro", "Los avisos del pomodoro llegarán así.");

    /// <summary>Deja en ntfy lo que pide phone_want. Se puede repetir: lo ya hecho no se envía otra vez.</summary>
    public void Sync(Store s)
    {
        for (int tries = 0; ; tries++)
            try { Step(s); return; }
            catch (CloudException e) when (e.Code == 503 && tries < 3) { sleep(5_000); }
    }

    void Step(Store s)
    {
        while (true)
        {
            string want = On(s) ? s.Get("phone_want") ?? "" : "", sent = s.Get("phone_sent") ?? "";
            long end = long.TryParse(want.Split(',')[0], out long e) ? e : 0;
            bool moved = false;
            if (sent.Split(',') is [var a, var topic, var b] && long.TryParse(a, out long old) && long.TryParse(b, out long at))
            {
                if (old == end) return;
                if (moved = old > clock() + 1_000)
                {
                    sleep((int)Math.Clamp(at + Settle - clock(), 0, Settle));
                    if (old > clock()) Send(HttpMethod.Delete, $"{topic}/{old}");
                }
                s.Set("phone_sent", "");
                if (moved && (s.Get("phone_want") ?? "") != want) continue; // cambió mientras se esperaba
            }
            if (end == 0) return;
            string to = s.Get("phone_topic")!;
            long left = end - clock();
            if (left < -120_000) return; // ya no viene a cuento
            Publish(to, "A trabajar", "Terminó el descanso.", end.ToString(), left <= 0 ? 0 : Math.Max(end, clock() + Soonest));
            s.Set("phone_sent", $"{end},{to},{clock()}");
            if (left > 30_000 && !moved) Publish(to, "Hora de descansar", $"Descansa {want.Split(',')[1]} min.");
        }
    }

    void Publish(string topic, string title, string message, string id = "", long at = 0)
    {
        using var ms = new MemoryStream();
        using (var w = new Utf8JsonWriter(ms))
        {
            w.WriteStartObject();
            w.WriteString("topic", topic);
            w.WriteString("title", title);
            w.WriteString("message", message);
            w.WriteNumber("priority", 4);
            if (id.Length > 0) w.WriteString("sequence_id", id);
            if (at > 0) w.WriteString("delay", (at / 1000).ToString());
            w.WriteEndObject();
        }
        Send(HttpMethod.Post, "", new StringContent(Encoding.UTF8.GetString(ms.ToArray()), Encoding.UTF8, "application/json"));
    }

    void Send(HttpMethod method, string path, HttpContent? body = null)
    {
        using var q = new HttpRequestMessage(method, path) { Content = body };
        try
        {
            using var r = http.Send(q);
            if (r.IsSuccessStatusCode) return;
            int code = (int)r.StatusCode;
            throw new CloudException(code == 429 ? 429 : code >= 500 ? 503 : 502, $"ntfy: {method} respondió {code}"); // sin el nombre del canal: acaba en errores.log
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or IOException) { throw new CloudException(503, "Sin conexión con ntfy: " + e.GetType().Name); }
    }

    /// <summary>Uno a la vez: si no, saltarse un descanso recién empezado podría cancelar antes de programar.</summary>
    public static void Alone(string dir, Action<Store> work)
    {
        using var mutex = new Mutex(false, @"Local\RastroTelefono-" + Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(dir.ToLowerInvariant())))[..12]);
        try { if (!mutex.WaitOne(90_000)) return; }
        catch (AbandonedMutexException) { }
        try
        {
            using var s = new Store(Path.Combine(dir, "rastro.db"));
            work(s);
        }
        finally { mutex.ReleaseMutex(); }
    }
}
