using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Rastro;

/// <summary>Tokens de una respuesta de Claude Code o Codex. Fresh: entrada nueva, incluida la que se guarda en caché. Cached: contexto releído.</summary>
public sealed record TokenRow(long Id, int Day, string Model, string Folder, long Fresh, long Output, long Cached, Tool Tool = Tool.Claude);

/// <summary>Lee los registros que Claude Code guarda en esta PC. Solo toma los números de uso, el modelo y la carpeta; nunca el texto.</summary>
public static class ClaudeUsage
{
    public static string Root => Path.Combine(Environment.GetEnvironmentVariable("CLAUDE_CONFIG_DIR") is { Length: > 0 } d ? d
        : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".claude"), "projects");

    /// <summary>Lee lo que se haya añadido desde la última vez.</summary>
    public static void Update(Store store, string root)
    {
        if (!Directory.Exists(root)) return;
        Scan(store, new DirectoryInfo(root).EnumerateFiles("*.jsonl", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true }), f => Path.GetRelativePath(root, f.FullName), name =>
        {
            string project = name.Split(Path.DirectorySeparatorChar)[0];
            return (line => Parse(line, project), true);
        });
    }

    /// <summary>Lee lo nuevo de cada archivo. open: cómo se lee una línea suya, y si puede seguir donde quedó o debe empezar de nuevo.</summary>
    internal static void Scan(Store store, IEnumerable<FileInfo> files, Func<FileInfo, string> key, Func<string, (Func<ReadOnlyMemory<byte>, TokenRow?> parse, bool resume)> open)
    {
        var seen = store.TokenFiles();
        foreach (var f in files)
        {
            string name = key(f);
            long offset = seen.GetValueOrDefault(name);
            try
            {
                long size = f.Length;
                if (size == offset) continue;
                if (size < offset) offset = 0; // se reescribió; repetir mensajes no los duplica
                var (parse, resume) = open(name);
                if (!resume) offset = 0;
                var rows = new List<TokenRow>();
                long end = Read(f.FullName, offset, parse, rows);
                if (end != seen.GetValueOrDefault(name)) store.AddTokens(name, end, rows);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } // se intenta de nuevo en la próxima vuelta
        }
    }

    /// <summary>Devuelve hasta dónde leyó: el final de la última línea completa.</summary>
    static long Read(string file, long offset, Func<ReadOnlyMemory<byte>, TokenRow?> parse, List<TokenRow> rows)
    {
        using var s = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 0);
        s.Position = offset;
        var buf = new byte[256 * 1024];
        int n = 0, scanned = 0;
        while (true)
        {
            if (n == buf.Length) Array.Resize(ref buf, buf.Length * 2);
            int r = s.Read(buf, n, buf.Length - n);
            if (r == 0) return offset;
            n += r;
            int start = 0, nl;
            while ((nl = buf.AsSpan(scanned, n - scanned).IndexOf((byte)'\n')) >= 0)
            {
                int stop = scanned + nl;
                if (parse(buf.AsMemory(start, stop - start)) is { } row) rows.Add(row);
                start = scanned = stop + 1;
            }
            offset += start;
            Buffer.BlockCopy(buf, start, buf, 0, n - start);
            scanned = n -= start;
        }
    }

    static TokenRow? Parse(ReadOnlyMemory<byte> line, string project)
    {
        // Dentro de un texto las comillas van escapadas, así que esto solo coincide con campos reales.
        if (line.Span.IndexOf("\"usage\":{"u8) < 0 || line.Span.IndexOf("\"type\":\"assistant\""u8) < 0) return null;
        try
        {
            using var doc = JsonDocument.Parse(line);
            var j = doc.RootElement;
            if (j.GetProperty("type").GetString() != "assistant") return null;
            var m = j.GetProperty("message");
            var u = m.GetProperty("usage");
            string id = m.GetProperty("id").GetString()!, model = m.GetProperty("model").GetString()!;
            if (model == "<synthetic>") return null; // avisos del programa, no son respuestas del modelo
            long Get(string name) => u.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetInt64() : 0;
            var day = j.GetProperty("timestamp").GetDateTimeOffset().LocalDateTime;
            string cwd = j.TryGetProperty("cwd", out var c) ? c.GetString() ?? "" : "";
            return new(BinaryPrimitives.ReadInt64LittleEndian(SHA256.HashData(Encoding.UTF8.GetBytes(id))), day.Year * 10000 + day.Month * 100 + day.Day,
                model, Folder(cwd, project), Get("input_tokens") + Get("cache_creation_input_tokens"), Get("output_tokens"), Get("cache_read_input_tokens"));
        }
        catch (Exception e) when (e is JsonException or KeyNotFoundException or InvalidOperationException or FormatException or ArgumentNullException) { return null; }
    }

    /// <summary>Carpeta donde se abrió Claude Code, aunque luego haya entrado en otra. Sus registros la guardan con "-" en vez de símbolos.</summary>
    public static string Folder(string cwd, string project)
    {
        if (project.Contains("claude-mem", StringComparison.Ordinal)) return "claude-mem"; // complemento que trabaja solo
        for (string? d = cwd; !string.IsNullOrEmpty(d); d = Path.GetDirectoryName(d))
            if (string.Concat(d.Select(ch => char.IsAsciiLetterOrDigit(ch) ? ch : '-')).Equals(project, StringComparison.OrdinalIgnoreCase))
                return Path.GetFileName(d) is { Length: > 0 } name ? name : d;
        return project[(project.LastIndexOf('-') + 1)..] is { Length: > 0 } last ? last : project;
    }
}
