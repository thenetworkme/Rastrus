using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Rastro;

public enum Tool { Claude, Codex }

/// <summary>Tokens de Codex, de los registros que guarda en esta PC, y límites de Codex y Claude Code. Como en ClaudeUsage, solo números, modelo, carpeta y fecha.</summary>
public static class AgentUsage
{
    static string Home => Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
    public static string Codex => Environment.GetEnvironmentVariable("CODEX_HOME") is { Length: > 0 } d ? d : Path.Combine(Home, ".codex");
    public static string ClaudeLimitsFile => Path.Combine(Path.GetDirectoryName(ClaudeUsage.Root)!, "statusline", ".usage-cache.json");

    /// <summary>Modelo y carpeta que van delante de los tokens en cada registro de Codex.</summary>
    sealed class Head { public string Model = "", Folder = ""; }
    static readonly Dictionary<string, Head> heads = [];

    public static void Update(Store store, string codex)
    {
        // Codex comprime (.zst) las sesiones de hace más de una semana; las que Rastro leyó antes ya están guardadas.
        var options = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true };
        foreach (var sub in (string[])["sessions", "archived_sessions"])
            if (new DirectoryInfo(Path.Combine(codex, sub)) is { Exists: true } folder)
                ClaudeUsage.Scan(store, folder.EnumerateFiles("*.jsonl", options), f => "codex:" + f.Name, name =>
                {
                    bool known = heads.TryGetValue(name, out var head);
                    if (!known) heads[name] = head = new();
                    return (line => ParseCodex(line, head!), known); // sin saber su modelo hay que leerlo desde el principio
                });
    }

    /// <summary>Los límites de cada programa: [usado %, cuándo se renueva] de las 5 horas y de la semana. Lo último que dejaron en esta PC.</summary>
    public static string Limits(string codex, string claude)
    {
        using var m = new MemoryStream();
        using (var w = new Utf8JsonWriter(m))
        {
            w.WriteStartObject();
            try { Write(w, "claude", ClaudeLimits(claude)); } catch (Exception e) when (Bad(e)) { }
            try { Write(w, "codex", CodexLimits(codex)); } catch (Exception e) when (Bad(e)) { }
            w.WriteEndObject();
        }
        return Encoding.UTF8.GetString(m.ToArray());

        static void Write(Utf8JsonWriter w, string name, (double used, long resets)?[] windows)
        {
            if (windows.All(x => x is null)) return;
            w.WriteStartArray(name);
            foreach (var x in windows)
                if (x is { } v) { w.WriteStartArray(); w.WriteNumberValue(v.used); w.WriteNumberValue(v.resets); w.WriteEndArray(); }
                else w.WriteNullValue();
            w.WriteEndArray();
        }
    }

    static bool Bad(Exception e) => e is IOException or UnauthorizedAccessException or JsonException or KeyNotFoundException or InvalidOperationException or FormatException;

    /// <summary>Claude Code solo da sus límites a la barra de estado; se leen si esta los guarda en este archivo.</summary>
    static (double, long)?[] ClaudeLimits(string file)
    {
        if (!File.Exists(file)) return [null, null];
        using var doc = JsonDocument.Parse(File.ReadAllText(file));
        var j = doc.RootElement;
        (double, long)? One(string name) => j.TryGetProperty(name, out var used) && j.TryGetProperty(name + "Resets", out var at) ? (used.GetDouble(), (long)at.GetDouble()) : null;
        return [One("fiveHour"), One("sevenDay")];
    }

    /// <summary>Codex los repite en cada respuesta: basta el final de los registros más recientes.</summary>
    static (double, long)?[] CodexLimits(string codex)
    {
        var folder = new DirectoryInfo(Path.Combine(codex, "sessions"));
        if (!folder.Exists) return [null, null];
        (double, long)?[] best = [null, null];
        DateTimeOffset last = default;
        foreach (var f in folder.EnumerateFiles("*.jsonl", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true }).OrderByDescending(f => f.LastWriteTimeUtc).Take(5))
        {
            using var s = new FileStream(f.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            s.Position = Math.Max(0, s.Length - 1024 * 1024);
            foreach (var line in new StreamReader(s).ReadToEnd().Split('\n').Reverse())
            {
                if (!line.Contains("\"rate_limits\":{")) continue;
                try
                {
                    using var doc = JsonDocument.Parse(line);
                    var j = doc.RootElement;
                    var r = j.GetProperty("payload").GetProperty("rate_limits");
                    if (Text(r, "limit_id") is not ("" or "codex")) continue; // límites aparte de algún modelo
                    var at = j.GetProperty("timestamp").GetDateTimeOffset();
                    if (at <= last) break;
                    (double, long)?[] found = [null, null];
                    foreach (var name in (string[])["primary", "secondary"])
                        if (r.TryGetProperty(name, out var x) && x.ValueKind == JsonValueKind.Object && Number(x, "window_minutes") is 300 or 10080)
                            found[Number(x, "window_minutes") == 300 ? 0 : 1] = (x.GetProperty("used_percent").GetDouble(), Number(x, "resets_at") * 1000);
                    if (found.All(x => x is null)) continue;
                    (best, last) = (found, at);
                    break;
                }
                catch (Exception e) when (Bad(e)) { } // línea cortada
            }
        }
        return best;
    }

    static long Id(string text) => BinaryPrimitives.ReadInt64LittleEndian(SHA256.HashData(Encoding.UTF8.GetBytes(text)));
    static long Number(JsonElement e, string name) => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetInt64() : 0;
    static string Text(JsonElement e, string name) => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString()! : "";
    static int Day(JsonElement e, string name) => e.GetProperty(name).GetDateTimeOffset().LocalDateTime is var d ? d.Year * 10000 + d.Month * 100 + d.Day : 0;

    static TokenRow? ParseCodex(ReadOnlyMemory<byte> line, Head head)
    {
        var s = line.Span;
        bool tokens = s.IndexOf("\"type\":\"token_count\""u8) >= 0;
        if (!tokens && s.IndexOf("\"type\":\"turn_context\""u8) < 0 && s.IndexOf("\"type\":\"session_meta\""u8) < 0) return null;
        try
        {
            using var doc = JsonDocument.Parse(line);
            var j = doc.RootElement;
            var p = j.GetProperty("payload");
            if (Text(j, "type") is "turn_context" or "session_meta")
            {
                if (Text(p, "model") is { Length: > 0 } model) head.Model = model;
                if (Path.GetFileName(Path.TrimEndingDirectorySeparator(Text(p, "cwd"))) is { Length: > 0 } folder) head.Folder = folder;
                return null;
            }
            if (Text(p, "type") != "token_count" || !p.TryGetProperty("info", out var info) || info.ValueKind != JsonValueKind.Object) return null;
            var u = info.GetProperty("last_token_usage");
            // El acumulado distingue cada respuesta: Codex repite el aviso, y al continuar una sesión la copia a otro archivo.
            // La entrada incluye lo releído de caché.
            long cached = Number(u, "cached_input_tokens"), output = Number(u, "output_tokens"), fresh = Math.Max(0, Number(u, "input_tokens") - cached);
            return fresh + output + cached == 0 ? null : new(Id("codex" + info.GetProperty("total_token_usage").GetRawText() + u.GetRawText()), Day(j, "timestamp"), head.Model, head.Folder, fresh, output, cached, Tool.Codex);
        }
        catch (Exception e) when (e is JsonException or KeyNotFoundException or InvalidOperationException or FormatException or ArgumentException) { return null; }
    }
}
