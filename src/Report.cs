using System.Text;
using System.Text.Json;

namespace Rastro;

public static class Report
{
    const int TitlesPerApp = 25;
    const string DesktopKey = "(escritorio)";

    public sealed class Day
    {
        public DateTime Date;
        public long Start, End;
        public Dictionary<long, long> Used = [], Open = [];
        public Dictionary<(long app, string title), long> Titles = [];
        public List<(long app, long start, long end)> Line = [];
        public List<(long app, string title, long start, long end)> Parts = [];
    }

    /// <summary>Reparte los tramos por día local; uno que cruza la medianoche se parte.</summary>
    public static List<Day> Split(IEnumerable<(long app, string title, long start, long end)> segments, DateTime today, int count)
    {
        var days = new List<Day>();
        for (int i = count - 1; i >= 0; i--)
        {
            var date = today.Date.AddDays(-i);
            days.Add(new Day { Date = date, Start = Utc(date), End = Utc(date.AddDays(1)) });
        }
        foreach (var (app, title, start, end) in segments)
            foreach (var d in days)
            {
                long s = Math.Max(start, d.Start), e = Math.Min(end, d.End);
                if (e <= s) continue;
                d.Used[app] = d.Used.GetValueOrDefault(app) + e - s;
                d.Titles[(app, title)] = d.Titles.GetValueOrDefault((app, title)) + e - s;
                d.Parts.Add((app, title, s, e));
                if (d.Line.Count > 0 && d.Line[^1] is var p && p.app == app && s - p.end <= 2000) d.Line[^1] = (app, p.start, e);
                else d.Line.Add((app, s, e));
            }
        return days;
    }

    public static string FileName(DateTime month) => $"reporte-{month:yyyy-MM}.html";

    /// <summary>Actualiza el archivo del mes en curso y completa los de meses pasados que quedaron a medias o
    /// son anteriores a las reglas actuales. Devuelve la ruta del actual.</summary>
    public static string Write(Store store, string dir, DateTime now)
    {
        string config = Path.Combine(dir, "config.json");
        var rules = Rules.Load(config);
        var changed = File.Exists(config) && !rules.Broken ? File.GetLastWriteTime(config) : DateTime.MinValue;
        var current = new DateTime(now.Year, now.Month, 1);
        if (store.FirstStart() is long t)
        {
            var d = Local(t);
            for (var m = new DateTime(d.Year, d.Month, 1); m < current; m = m.AddMonths(1))
            {
                string old = Path.Combine(dir, FileName(m));
                var written = File.Exists(old) ? File.GetLastWriteTime(old) : DateTime.MinValue;
                if (written < m.AddMonths(1) || written < changed) File.WriteAllText(old, Build(store, m, now, rules));
            }
        }
        string file = Path.Combine(dir, FileName(current));
        File.WriteAllText(file, Build(store, current, now, rules));
        return file;
    }

    public static string Build(Store store, DateTime month, DateTime now, Rules rules)
    {
        bool live = now < month.AddMonths(1);
        var last = live ? now.Date : month.AddMonths(1).AddDays(-1);
        // El mes en curso incluye los días previos que necesitan "Ayer" y "7 días".
        var first = live && last.AddDays(-6) < month ? last.AddDays(-6) : month;
        var before = month.AddMonths(-1);
        var segments = store.Segments(Utc(before));
        var days = Split(segments, last, (last - first).Days + 1);
        var apps = store.Apps();
        var keys = apps.ToDictionary(a => a.id, a => a.key);
        var names = apps.ToDictionary(a => a.id, a => a.name);
        foreach (var (day, app, minutes) in store.OpenMinutes(Key(first)))
            if (days.Find(d => Key(d.Date) == day) is { } d) d.Open[app] = minutes * 60_000;

        // Mismo orden que las pestañas del reporte. En los periodos a medias se compara hasta la misma hora.
        var today = now.Date;
        (DateTime from, DateTime to)[] previous = live
            ? [(today.AddDays(-1), now.AddDays(-1)), (today.AddDays(-2), today.AddDays(-1)), (today.AddDays(-13), now.AddDays(-7)), (before, now.AddMonths(-1))]
            : [(before, month)];
        long tracked = store.FirstStart() ?? long.MaxValue;

        using var ms = new MemoryStream();
        using (var w = new Utf8JsonWriter(ms)) // escapa < > &, así que es seguro dentro de <script>
        {
            w.WriteStartObject();
            w.WriteNumber("now", Utc(now));
            w.WriteNumber("month", Utc(month));
            w.WriteBoolean("live", live);
            w.WriteBoolean("rulesBroken", rules.Broken);
            w.WriteStartArray("cats");
            foreach (var c in rules.List) w.WriteStringValue(c.Name);
            w.WriteEndArray();
            w.WriteStartObject("apps");
            foreach (var (id, _, name) in apps) w.WriteString(id.ToString(), name);
            w.WriteEndObject();

            w.WriteStartArray("previous");
            foreach (var (from, to) in previous)
            {
                if (tracked > Utc(from)) { w.WriteNullValue(); continue; } // no hay datos del periodo completo
                var used = new Dictionary<long, long>();
                var cats = new Dictionary<long, long>();
                foreach (var (app, title, start, end) in segments)
                {
                    long time = Math.Min(end, Utc(to)) - Math.Max(start, Utc(from));
                    if (time <= 0) continue;
                    used[app] = used.GetValueOrDefault(app) + time;
                    int c = rules.Find(keys[app], title);
                    cats[c] = cats.GetValueOrDefault(c) + time;
                }
                w.WriteStartObject();
                Map(w, "used", used);
                Map(w, "cats", cats);
                w.WriteEndObject();
            }
            w.WriteEndArray();

            w.WriteStartArray("days");
            for (int i = 0; i < days.Count; i++)
            {
                var d = days[i];
                w.WriteStartObject();
                w.WriteNumber("start", d.Start);
                Map(w, "used", d.Used);
                Map(w, "open", d.Open);

                w.WriteStartObject("cats"); // categoría -> app -> tiempo
                foreach (var c in d.Titles.GroupBy(t => rules.Find(keys[t.Key.app], t.Key.title)))
                    Map(w, c.Key.ToString(), c.GroupBy(t => t.Key.app).ToDictionary(g => g.Key, g => g.Sum(t => t.Value)));
                w.WriteEndObject();

                w.WriteNumber("switches", Switches(d.Line.Where(l => keys[l.app] != DesktopKey).Select(l => l.app)));
                w.WriteStartArray("blocks");
                foreach (var b in Focus.Blocks(d.Parts.Select(p => (Label(p.app, p.title), p.start, p.end))))
                {
                    w.WriteStartArray();
                    w.WriteStringValue(b.Label);
                    w.WriteNumberValue(b.Start);
                    w.WriteNumberValue(b.End);
                    w.WriteNumberValue(b.Active);
                    w.WriteEndArray();
                }
                w.WriteEndArray();

                w.WriteStartObject("titles");
                foreach (var g in d.Titles.GroupBy(t => t.Key.app))
                {
                    var sorted = g.OrderByDescending(t => t.Value).ToList();
                    w.WriteStartArray(g.Key.ToString());
                    foreach (var t in sorted.Take(TitlesPerApp)) Pair(w, t.Key.title, t.Value);
                    long rest = sorted.Skip(TitlesPerApp).Sum(t => t.Value);
                    if (rest > 0) Pair(w, null, rest);
                    w.WriteEndArray();
                }
                w.WriteEndObject();
                w.WriteStartArray("line");
                if (live && i >= days.Count - 2) // solo ayer y hoy tienen línea de tiempo
                    foreach (var (app, s, e) in d.Line)
                    {
                        w.WriteStartArray();
                        w.WriteNumberValue(app);
                        w.WriteNumberValue(s);
                        w.WriteNumberValue(e);
                        w.WriteEndArray();
                    }
                w.WriteEndArray();
                w.WriteEndObject();
            }
            w.WriteEndArray();
            w.WriteEndObject();
        }
        using var r = new StreamReader(typeof(Report).Assembly.GetManifestResourceStream("report.html")!);
        return r.ReadToEnd().Replace("/*DATA*/null", Encoding.UTF8.GetString(ms.ToArray()));

        string? Label(long app, string title)
        {
            if (keys[app] == DesktopKey) return null;
            int c = rules.Find(keys[app], title);
            return c < 0 ? names[app] : rules.List[c].Focus ? rules.List[c].Name : null;
        }
    }

    public static int Switches(IEnumerable<long> apps)
    {
        int n = 0;
        long previous = -1;
        foreach (long a in apps)
        {
            if (previous != -1 && a != previous) n++;
            previous = a;
        }
        return n;
    }

    static DateTime Local(long utc) => DateTimeOffset.FromUnixTimeMilliseconds(utc).LocalDateTime;
    static long Utc(DateTime local) => new DateTimeOffset(DateTime.SpecifyKind(local, DateTimeKind.Unspecified)).ToUnixTimeMilliseconds();
    static int Key(DateTime d) => d.Year * 10000 + d.Month * 100 + d.Day;

    static void Map(Utf8JsonWriter w, string name, Dictionary<long, long> map)
    {
        w.WriteStartObject(name);
        foreach (var (k, v) in map) w.WriteNumber(k.ToString(), v);
        w.WriteEndObject();
    }

    static void Pair(Utf8JsonWriter w, string? title, long ms)
    {
        w.WriteStartArray();
        if (title == null) w.WriteNullValue(); else w.WriteStringValue(title);
        w.WriteNumberValue(ms);
        w.WriteEndArray();
    }
}
