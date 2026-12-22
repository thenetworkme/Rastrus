using System.Text.Json;

namespace Rastro;

/// <summary>Un proyecto o categoría de config.json. Si trae apps y títulos, deben coincidir ambos.</summary>
public sealed record Category(string Name, string[] Apps, string[] Titles, bool Focus);

/// <summary>Reglas de categorías. Solo las lee el reporte, así que también valen para lo ya guardado.</summary>
public sealed class Rules
{
    public List<Category> List { get; } = [];
    public bool Broken { get; private set; }
    readonly Dictionary<(string, string), int> cache = [];

    public static Rules Load(string file)
    {
        try { return File.Exists(file) ? Parse(File.ReadAllText(file)) : new(); }
        catch (Exception e) when (e is JsonException or InvalidOperationException or FormatException or IOException or UnauthorizedAccessException)
        {
            return new() { Broken = true };
        }
    }

    public static Rules Parse(string json)
    {
        using var doc = JsonDocument.Parse(json, Config.Json);
        var r = new Rules();
        if (!doc.RootElement.TryGetProperty("categorias", out var list)) return r;
        foreach (var c in list.EnumerateArray())
        {
            string[] Get(string name) => c.TryGetProperty(name, out var v) ? [.. v.EnumerateArray().Select(x => x.GetString() ?? "").Where(x => x.Length > 0)] : [];
            string name = c.TryGetProperty("nombre", out var n) ? n.GetString() ?? "" : "";
            if (name.Length == 0) throw new FormatException("Categoría sin nombre");
            r.List.Add(new(name, Get("apps"), Get("titulos"), !c.TryGetProperty("enfoque", out var f) || f.GetBoolean()));
        }
        return r;
    }

    /// <summary>Índice de la primera categoría que coincide, o -1.</summary>
    public int Find(string appKey, string title)
    {
        if (cache.TryGetValue((appKey, title), out int i)) return i;
        return cache[(appKey, title)] = List.FindIndex(c => (c.Apps.Length > 0 || c.Titles.Length > 0)
            && (c.Apps.Length == 0 || Config.Matches(c.Apps, appKey))
            && (c.Titles.Length == 0 || c.Titles.Any(t => title.Contains(t, StringComparison.OrdinalIgnoreCase))));
    }
}

public enum AppKind { Neutral = 0, Focus = 1, Distraction = 2 }

/// <summary>Qué tipo de app es mientras el usuario no elija otra cosa en la ventana. Solo se marca lo evidente.</summary>
public static class Kind
{
    static readonly HashSet<string> focus = ["code", "cursor", "devenv", "rider64", "idea64", "pycharm64", "webstorm64", "antigravity", "unity", "windowsterminal", "claude",
        "winword", "excel", "powerpnt", "onenote", "obsidian", "notion", "figma", "photoshop", "illustrator", "blender", "capcut", "mstsc", "msrdc", "windows365",
        "gnome-terminal", "gnome-terminal-server", "x-terminal-emulator", "xterm", "konsole", "xfce4-terminal", "tilix", "kitty", "alacritty", "jetbrains-idea", "jetbrains-idea-ce", "jetbrains-pycharm", "jetbrains-pycharm-ce",
        "jetbrains-webstorm", "jetbrains-rider", "libreoffice-writer", "libreoffice-calc", "libreoffice-impress", "gimp", "inkscape"];
    static readonly HashSet<string> distraction = ["discord", "telegram", "telegramdesktop", "telegram-desktop", "whatsapp", "whatsapp.root", "steam", "steamwebhelper", "epicgameslauncher", "netflix", "dofus"];

    public static AppKind Default(string key) => focus.Contains(key) ? AppKind.Focus : distraction.Contains(key) ? AppKind.Distraction : AppKind.Neutral;
}

public sealed record Block(string Label, long Start, long End, long Active);

public static class Focus
{
    const long Minimum = 25 * 60_000, Interruption = 60_000;

    /// <summary>Bloques de 25 min o más en lo mismo. Se toleran interrupciones de hasta 1 min mientras
    /// al menos el 80% del bloque siga siendo lo mismo. label null: ese tramo no cuenta como enfoque.</summary>
    public static List<Block> Blocks(IEnumerable<(string? label, long start, long end)> segments)
    {
        var open = new Dictionary<string, Block>();
        var done = new List<Block>();
        void Finish(Block b) { if (b.Active >= Minimum) done.Add(b); }
        foreach (var (label, start, end) in segments)
        {
            if (label == null) continue;
            if (open.TryGetValue(label, out var b))
            {
                long active = b.Active + end - start;
                if (start - b.End <= Interruption && active * 10 >= (end - b.Start) * 8)
                {
                    open[label] = b with { End = end, Active = active };
                    continue;
                }
                Finish(b);
            }
            open[label] = new(label, start, end, end - start);
        }
        foreach (var b in open.Values) Finish(b);
        done.Sort((x, y) => x.Start.CompareTo(y.Start));
        return done;
    }
}
