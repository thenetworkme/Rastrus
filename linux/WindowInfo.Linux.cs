namespace Rastro;

/// <summary>App y título de cada ventana. El nombre y el ícono salen del archivo .desktop de la app, como en el menú del escritorio.</summary>
static class WindowInfo
{
    sealed record Entry(string Id, string File, string Name, string Icon, string Class, string Program);

    static readonly AppId Desktop = new("(escritorio)", "Escritorio");
    static readonly Dictionary<string, AppId> known = [];
    static List<Entry>? entries;
    static DateTime read;

    /// <summary>App y título (sin limpiar) de una ventana; app null si no hay nada que registrar.</summary>
    public static (AppId? app, string title) Resolve(nint window)
    {
        nuint w = (nuint)window;
        if (w == 0) return (null, "");
        if (X11.Has(w, "_NET_WM_WINDOW_TYPE", "_NET_WM_WINDOW_TYPE_DESKTOP") || X11.Has(w, "_NET_WM_WINDOW_TYPE", "_NET_WM_WINDOW_TYPE_DOCK")) return (Desktop, "");
        int pid = X11.Pid(w);
        if (pid == Environment.ProcessId) return (null, "");
        var (name, cls) = X11.Class(w);
        if (cls.Length == 0) cls = name;
        if (cls.Length == 0) cls = Path.GetFileName(Executable(pid));
        return cls.Length == 0 ? (null, "") : (App(name, cls), X11.Title(w));
    }

    public static HashSet<AppId> OpenApps()
    {
        var found = new HashSet<AppId>();
        foreach (nuint w in X11.Windows())
            if (!X11.Has(w, "_NET_WM_STATE", "_NET_WM_STATE_SKIP_TASKBAR") && Resolve((nint)w).app is { } a && a != Desktop) found.Add(a);
        return found;
    }

    public static bool FullScreen(nint w) => w != 0 && X11.Has((nuint)w, "_NET_WM_STATE", "_NET_WM_STATE_FULLSCREEN");

    static string Executable(int pid)
    {
        try { return pid == 0 ? "" : File.ResolveLinkTarget($"/proc/{pid}/exe", false)?.FullName ?? ""; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return ""; }
    }

    static AppId App(string name, string cls)
    {
        string key = cls.ToLowerInvariant();
        if (known.TryGetValue(key, out var app)) return app;
        if (entries == null || DateTime.UtcNow - read > TimeSpan.FromMinutes(1)) (entries, read) = (Load(), DateTime.UtcNow); // quizá se acaba de instalar
        return known[key] = Find(entries, name, cls) is { } e ? new(key, e.Name, e.File) : new(key, char.ToUpperInvariant(cls[0]) + cls[1..]);
    }

    static Entry? Find(List<Entry> all, string name, string cls)
    {
        static bool Same(string a, string b) => a.Equals(b, StringComparison.OrdinalIgnoreCase);
        return all.Find(e => Same(e.Class, cls)) ?? all.Find(e => Same(e.Id, cls)) ?? all.Find(e => e.Class.Length > 0 && Same(e.Class, name))
            ?? all.Find(e => Same(e.Program, cls) || Same(e.Program, name)) ?? all.Find(e => Same(e.Id[(e.Id.LastIndexOf('.') + 1)..], cls));
    }

    public static IEnumerable<string> DataFolders()
    {
        string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        yield return Environment.GetEnvironmentVariable("XDG_DATA_HOME") is { Length: > 0 } own ? own : Path.Combine(home, ".local/share");
        foreach (var d in (Environment.GetEnvironmentVariable("XDG_DATA_DIRS") is { Length: > 0 } all ? all : "/usr/local/share:/usr/share").Split(':', StringSplitOptions.RemoveEmptyEntries)) yield return d;
        yield return Path.Combine(home, ".local/share/flatpak/exports/share");
        yield return "/var/lib/flatpak/exports/share";
        yield return "/var/lib/snapd/desktop";
    }

    static List<Entry> Load()
    {
        var all = new Dictionary<string, Entry>(); // el del usuario va antes y gana
        foreach (var folder in DataFolders().Distinct().Select(d => Path.Combine(d, "applications")).Where(Directory.Exists))
            foreach (var file in Directory.EnumerateFiles(folder, "*.desktop", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true }))
            {
                string id = Path.GetFileNameWithoutExtension(file);
                if (all.ContainsKey(id)) continue;
                try { if (Read(id, file) is { } e) all[id] = e; }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            }
        return [.. all.Values];
    }

    static Entry? Read(string id, string file)
    {
        var v = Values(file);
        string Get(string k) => v.GetValueOrDefault(k, "");
        string language = (Environment.GetEnvironmentVariable("LC_MESSAGES") ?? Environment.GetEnvironmentVariable("LANG") ?? "").Split('.')[0], shortened = language.Split('_')[0];
        string name = Get($"Name[{language}]") is { Length: > 0 } full ? full : Get($"Name[{shortened}]") is { Length: > 0 } some ? some : Get("Name");
        if (name.Length == 0) return null;
        // "env VAR=1 programa %U" y parecidos: interesa el programa.
        string program = Get("Exec").Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(x => x.Trim('"')).FirstOrDefault(x => x is not ("env" or "/usr/bin/env") && !x.Contains('=')) ?? "";
        return new(id, file, name, Get("Icon"), Get("StartupWMClass"), Path.GetFileName(program));
    }

    /// <summary>La sección [Desktop Entry] de un archivo .desktop.</summary>
    static Dictionary<string, string> Values(string file)
    {
        var v = new Dictionary<string, string>();
        bool inside = false;
        foreach (var line in File.ReadLines(file))
        {
            if (line.StartsWith('[')) { if (inside) break; inside = line.Trim() == "[Desktop Entry]"; continue; }
            int at = line.IndexOf('=');
            if (inside && at > 0) v.TryAdd(line[..at].Trim(), line[(at + 1)..].Trim());
        }
        return v;
    }

    /// <summary>Archivo del ícono de una app, buscado en el tema del escritorio y en los que este usa de reserva.</summary>
    public static string? IconFile(string desktop, string? theme)
    {
        string icon = Values(desktop).GetValueOrDefault("Icon", "");
        if (icon.Length == 0) return null;
        if (icon.StartsWith('/')) return File.Exists(icon) ? icon : null;
        var roots = DataFolders().Select(d => Path.Combine(d, "icons")).Prepend(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".icons")).Where(Directory.Exists).Distinct().ToList();
        var themes = new List<string>();
        void Add(string name)
        {
            if (name.Length == 0 || themes.Contains(name) || themes.Count > 12) return;
            themes.Add(name);
            foreach (var r in roots)
                if (Path.Combine(r, name, "index.theme") is var index && File.Exists(index))
                {
                    foreach (var up in (File.ReadLines(index).FirstOrDefault(l => l.StartsWith("Inherits="))?[9..] ?? "").Split(',')) if (up.Trim() != "hicolor") Add(up.Trim());
                    return;
                }
        }
        Add(theme ?? "");
        Add("hicolor");
        foreach (var t in themes)
            foreach (var r in roots)
                foreach (var size in (string[])["64", "96", "128", "256", "scalable", "48", "512", "32"])
                    foreach (var folder in size == "scalable" ? (string[])["scalable/apps", "apps/scalable"] : [$"{size}x{size}/apps", $"apps/{size}"])
                        foreach (var kind in (string[])["png", "svg"])
                            if (Path.Combine(r, t, folder, $"{icon}.{kind}") is var f && File.Exists(f)) return f;
        return ((string[])["png", "svg"]).Select(k => $"/usr/share/pixmaps/{icon}.{k}").FirstOrDefault(File.Exists);
    }
}
