using System.Diagnostics;
using System.Text;

namespace Rastro;

public sealed record CommitRow(string Hash, string Repo, long At, string Subject, int Added, int Removed);

/// <summary>Los commits que hiciste, leídos de las carpetas que elijas. Solo lee, solo los tuyos, y no salen de esta PC: guarda la hora, el mensaje y cuántas líneas cambiaron, nunca el código.</summary>
public static class Commits
{
    const int Deep = 3, MaxRepos = 60;
    static readonly string[] Skip = ["node_modules", "vendor", "AppData"];

    /// <summary>El programa git, o null si no está instalado.</summary>
    public static string? Git { get; } = FindGit();

    static string? FindGit()
    {
        bool windows = OperatingSystem.IsWindows();
        string name = windows ? "git.exe" : "git";
        IEnumerable<string> places = (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries);
        if (windows) places = places.Append(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Git", "cmd"));
        return places.Where(Path.IsPathFullyQualified).Select(p => Path.Combine(p, name)).FirstOrDefault(File.Exists);
    }

    /// <summary>Las carpetas elegidas, una por línea.</summary>
    public static string[] Folders(Store store) => (store.Get("repos") ?? "").Split('\n', StringSplitOptions.RemoveEmptyEntries);

    /// <summary>Añade una carpeta. false si no hay ningún repositorio dentro.</summary>
    public static bool Add(Store store, string folder)
    {
        folder = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));
        if (Find(folder).Count == 0) return false;
        var all = Folders(store);
        if (!all.Contains(folder)) store.Set("repos", string.Join('\n', all.Append(folder)));
        return true;
    }

    public static void Remove(Store store, string folder)
    {
        string[] left = [.. Folders(store).Where(f => f != folder)];
        store.Set("repos", string.Join('\n', left));
        seen.Clear(); // si la vuelve a añadir, se lee de nuevo
        Prune(store, left);
    }

    /// <summary>Borra los commits de los repositorios que ya no se siguen.</summary>
    static void Prune(Store store, string[] folders)
    {
        var keep = folders.SelectMany(Find).ToHashSet();
        foreach (string repo in store.CommitRepos())
            if (!keep.Contains(repo) && !folders.Any(f => Inside(repo, f))) store.DeleteCommits(repo, 0);
    }

    static bool Inside(string path, string folder) => path == folder || path.StartsWith(Path.TrimEndingDirectorySeparator(folder) + Path.DirectorySeparatorChar, StringComparison.Ordinal);

    /// <summary>Los repositorios de una carpeta: ella misma, los que tenga hasta tres niveles dentro o el que la contiene.</summary>
    public static List<string> Find(string folder)
    {
        var found = new List<string>();
        if (!Directory.Exists(folder)) return found;
        string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        Look(folder, Path.Exists(Path.Combine(folder, ".git")) && !Inside(home, folder) ? 1 : 0);
        for (string? up = folder; found.Count == 0 && up != null && !Inside(home, up); up = Path.GetDirectoryName(up)) // hay quien guarda su carpeta de usuario en git: no es un proyecto
            if (Path.Exists(Path.Combine(up, ".git"))) found.Add(up);
        return found;

        void Look(string at, int level)
        {
            if (level > 0 && Path.Exists(Path.Combine(at, ".git"))) { found.Add(at); return; }
            if (level == Deep) return;
            foreach (var d in new DirectoryInfo(at).EnumerateDirectories("*", new EnumerationOptions { IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint | FileAttributes.System }))
            {
                if (found.Count >= MaxRepos) return;
                if (!d.Name.StartsWith('.') && !Skip.Contains(d.Name, StringComparer.OrdinalIgnoreCase)) Look(d.FullName, level + 1);
            }
        }
    }

    static readonly System.Collections.Concurrent.ConcurrentDictionary<string, (DateTime, long)> seen = [];

    /// <summary>Busca commits nuevos. Un repositorio solo se vuelve a leer cuando se movió su historial.</summary>
    public static void Update(Store store, Action<Exception> log)
    {
        lock (seen) Search(store, log);
    }

    static void Search(Store store, Action<Exception> log)
    {
        var folders = Folders(store);
        if (Git == null || folders.Length == 0) return;
        var known = store.CommitRepos().ToHashSet();
        long first = store.Sessions(0).Select(s => s.Start).DefaultIfEmpty(long.MaxValue).Min();
        if (first == long.MaxValue) return; // sin sesiones no hay dónde ponerlos
        foreach (string repo in folders.SelectMany(Find).Distinct())
            try
            {
                var stamp = Stamp(repo);
                if (seen.TryGetValue(repo, out var before) && before == stamp) continue;
                // La primera vez, desde tu primera sesión; luego basta con dos semanas, por si se rehicieron.
                long since = known.Contains(repo) ? Math.Max(first, DateTimeOffset.UtcNow.AddDays(-14).ToUnixTimeMilliseconds()) : first;
                if (Read(repo, since) is not { } rows) continue;
                store.SetCommits(repo, since, rows);
                seen[repo] = stamp;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception) { log(e); }
        Prune(store, Folders(store)); // pudo quitarse alguna mientras tanto
    }

    /// <summary>Cuándo se movió por última vez el historial de esta copia de trabajo.</summary>
    static (DateTime, long) Stamp(string repo)
    {
        string git = Path.Combine(repo, ".git");
        if (File.Exists(git) && File.ReadAllText(git) is var link && link.StartsWith("gitdir:")) git = Path.GetFullPath(link[7..].Trim(), repo); // copia de trabajo enlazada
        var f = new FileInfo(Path.Combine(git, "logs", "HEAD"));
        if (!f.Exists) f = new(Path.Combine(git, "HEAD"));
        return f.Exists ? (f.LastWriteTimeUtc, f.Length) : default;
    }

    /// <summary>Tus commits desde un momento, sin las fusiones. null si git no pudo leerlos.</summary>
    static List<CommitRow>? Read(string repo, long since)
    {
        if (Run(repo, "config", "--get", "user.email")?.Trim() is not { Length: > 0 } me) return null;
        string? text = Run(repo, "log", "--branches", "HEAD", "--no-merges", "--no-show-signature", "--no-ext-diff", "--no-textconv", "--numstat", "--fixed-strings", "--regexp-ignore-case",
            $"--author=<{me}>", $"--since={since / 1000}", "--format=%x1e%H%x1f%at%x1f%s", "--");
        return text == null ? null : [.. Parse(text, repo).Where(c => c.At >= since)];
    }

    /// <summary>Por commit: RS, identificador, US, hora, US, mensaje; y una línea por archivo con lo añadido y lo quitado, "-" si es binario.</summary>
    public static IEnumerable<CommitRow> Parse(string text, string repo)
    {
        foreach (string block in text.Split('\x1e', StringSplitOptions.RemoveEmptyEntries))
        {
            var lines = block.Split('\n');
            var head = lines[0].Split('\x1f');
            if (head.Length < 3 || !long.TryParse(head[1], out long at)) continue;
            int added = 0, removed = 0;
            foreach (string line in lines.Skip(1))
            {
                var n = line.Split('\t');
                if (n.Length < 3) continue;
                if (int.TryParse(n[0], out int a)) added += a;
                if (int.TryParse(n[1], out int r)) removed += r;
            }
            string subject = head[2].Trim();
            yield return new(head[0], repo, at * 1000, subject.Length > 200 ? subject[..200] : subject, added, removed);
        }
    }

    /// <summary>Ejecuta git sin escribir nada ni lanzar los programas que el repositorio pudiera pedir en su configuración.</summary>
    static string? Run(string repo, params string[] args)
    {
        var info = new ProcessStartInfo(Git!) { WorkingDirectory = Path.GetDirectoryName(Git), CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true, StandardOutputEncoding = Encoding.UTF8 };
        foreach (string a in (string[])["--no-pager", "-C", repo, "-c", "core.fsmonitor=false", "-c", "log.showSignature=false", "-c", "i18n.logOutputEncoding=UTF-8", .. args]) info.ArgumentList.Add(a);
        info.Environment["GIT_OPTIONAL_LOCKS"] = info.Environment["GIT_TERMINAL_PROMPT"] = "0";
        info.Environment["GIT_NO_LAZY_FETCH"] = "1";
        using var p = Process.Start(info)!;
        p.ErrorDataReceived += (_, _) => { };
        p.BeginErrorReadLine();
        var text = p.StandardOutput.ReadToEndAsync();
        if (text.Wait(60_000) && p.WaitForExit(5000)) return p.ExitCode == 0 ? text.Result : null;
        p.Kill(true);
        return null;
    }

    /// <summary>Los commits de cada sesión: los hechos entre su inicio y su final, con cinco minutos de margen para el que se hace justo al terminar.</summary>
    public static Dictionary<long, List<CommitRow>> BySession(List<SessionRow> sessions, List<CommitRow> commits)
    {
        var r = new Dictionary<long, List<CommitRow>>();
        foreach (var c in commits.OrderBy(c => c.At))
            if (sessions.Where(s => s.Parts.Count > 0 && s.Start <= c.At && c.At < s.Parts[^1].end + 5 * 60_000).MaxBy(s => s.Start) is { } s)
            {
                if (!r.TryGetValue(s.Id, out var list)) r[s.Id] = list = [];
                list.Add(c);
            }
        return r;
    }
}
