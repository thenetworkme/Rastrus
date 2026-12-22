using System.Text.Json;

namespace Rastro;

/// <summary>Reglas de privacidad de config.json. Si el archivo está mal escrito no se guarda ningún título.</summary>
public sealed class Config
{
    public static readonly string Default = """
        {
          // Los cambios se aplican solos en un minuto. {nombres}
          // Apps que no se registran:
          "excluirApps": [],
          // Apps de las que solo se guarda el tiempo, sin el título de la ventana:
          // {motivo}
          "sinTitulo": [{sin}],
          // Si el título contiene alguno de estos textos, no se guarda el título:
          "omitirTitulosCon": ["InPrivate", "(Private", "(Privad", "Incognito", "Incógnito", "Private Browsing", "Navegación privada"],
          // Categorías del reporte mensual. Gana la primera que coincide; "titulos" busca texto en el título.
          // Con "enfoque": false, ese tiempo no cuenta como bloque de enfoque.
          "categorias": [
            { "nombre": "Comunicación", "apps": ["discord", "ms-teams", "slack", "whatsapp"], "enfoque": false }
          ]
        }
        """
#if LINUX
        .Replace("{nombres}", "Usa el nombre de la ventana en minúsculas, p. ej. \"discord\"; `xprop WM_CLASS` lo dice.")
        .Replace("{motivo}", "Estos navegadores están aquí porque sus ventanas privadas no se distinguen de las normales. Quita el que quieras.")
        .Replace("{sin}", "\"brave-browser\", \"google-chrome\", \"chromium\", \"chromium-browser\", \"vivaldi-stable\", \"opera\"");
#else
        .Replace("{nombres}", "Usa el nombre del .exe sin extensión, p. ej. \"discord\".")
        .Replace("{motivo}", "Brave está aquí porque sus ventanas privadas no se distinguen de las normales.")
        .Replace("{sin}", "\"brave\"");
#endif

    public static readonly JsonDocumentOptions Json = new() { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true };

    string[] excluded = [], untitled = [], omit = [];
    public bool Broken { get; private set; }

    public static Config Load(string file)
    {
        try
        {
            if (!File.Exists(file)) File.WriteAllText(file, Default);
            return Parse(File.ReadAllText(file));
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException or IOException or UnauthorizedAccessException)
        {
            return new Config { Broken = true };
        }
    }

    public static Config Parse(string json)
    {
        using var doc = JsonDocument.Parse(json, Json);
        string[] Get(string name) => doc.RootElement.TryGetProperty(name, out var v)
            ? [.. v.EnumerateArray().Select(x => x.GetString() ?? "").Where(x => x.Length > 0)] : [];
        return new Config { excluded = Get("excluirApps"), untitled = Get("sinTitulo"), omit = Get("omitirTitulosCon") };
    }

    public bool Excludes(AppId a) => Matches(excluded, a.Key);

    public string Title(AppId a, string raw) =>
        Broken || Matches(untitled, a.Key) || omit.Any(o => raw.Contains(o, StringComparison.OrdinalIgnoreCase)) ? "" : Titles.Clean(raw);

    internal static bool Matches(string[] list, string key) => list.Any(x =>
        (x.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? x[..^4] : x).Equals(key, StringComparison.OrdinalIgnoreCase));
}

public static class Titles
{
    /// <summary>Quita lo que cambia sin que cambie la tarea: animaciones, contadores y el nombre del navegador.</summary>
    public static string Clean(string raw)
    {
        var sb = new System.Text.StringBuilder(raw.Length);
        foreach (char c in raw)
            if (!(c is >= '\u200B' and <= '\u200F' or >= '\u202A' and <= '\u202E' or >= '\u2060' and <= '\u206F' or '\uFEFF')) // invisibles
                sb.Append(char.IsControl(c) ? ' ' : c);
        string s = sb.ToString().Trim();

        int i = 0;
        while (i < s.Length && s[i] is ' ' or '*' or '•' or '·' or >= '\u2800' and <= '\u28FF' or >= '\u25CB' and <= '\u25D7' or >= '\u2722' and <= '\u274B')
            if (++i == s.Length) break;
        if (i < s.Length) s = s[i..];
        if (s.StartsWith('('))
        {
            int end = s.IndexOf(") ", StringComparison.Ordinal);
            if (end > 1 && s[1..end].TrimEnd('+').All(char.IsAsciiDigit)) s = s[(end + 2)..];
        }

        foreach (var tail in (string[])[" - Brave", " - Microsoft Edge", ": Microsoft Edge", " - Google Chrome", " - Chromium", " — Mozilla Firefox"])
            if (s.EndsWith(tail, StringComparison.Ordinal)) s = s[..^tail.Length];
        foreach (var (word, mark) in ((string, string)[])[(" and ", " more page"), (" y ", " página")])
        {
            int at = s.LastIndexOf(word, StringComparison.Ordinal);
            if (at > 0 && at + word.Length < s.Length && char.IsAsciiDigit(s[at + word.Length]) && s.IndexOf(mark, at, StringComparison.Ordinal) > 0) s = s[..at];
        }
        s = s.Trim();
        return s.Length <= 300 ? s : s[..(char.IsHighSurrogate(s[299]) ? 299 : 300)];
    }
}
