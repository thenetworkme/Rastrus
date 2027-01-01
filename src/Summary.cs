using System.Text.Json;

namespace Rastro;

/// <summary>Datos de la ventana: tiempo por app y día del último año, y las sesiones con sus partes.</summary>
public static class Summary
{
    public static byte[] Build(Store store, DateTime now)
    {
        long Utc(DateTime d) => new DateTimeOffset(DateTime.SpecifyKind(d, DateTimeKind.Unspecified)).ToUnixTimeMilliseconds();
        var first = now.Date.AddDays(-364);
        long from = Utc(first), clock = Utc(now);

        var days = new Dictionary<DateTime, Dictionary<long, long>>();
        DateTime day = first;
        long start = from, end = Utc(first.AddDays(1));
        var sessions = store.Sessions(from);
        var parts = sessions.SelectMany(s => s.Parts.Select(p => (p.start, end: s.State == SessionState.Running && p == s.Parts[^1] ? Math.Max(p.end, clock) : p.end, s.Id))).OrderBy(p => p.start).ToList();
        var inside = sessions.ToDictionary(s => s.Id, _ => new Dictionary<long, long>()); // tiempo por app dentro de cada sesión
        int at = 0;
        store.EachSegment(from, (app, s, e) =>
        {
            while (at < parts.Count && parts[at].end <= s) at++; // los tramos y las partes llegan en orden y no se solapan
            for (int i = at; i < parts.Count && parts[i].start < e; i++)
            {
                var apps = inside[parts[i].Id];
                apps[app] = apps.GetValueOrDefault(app) + Math.Max(0, Math.Min(e, parts[i].end) - Math.Max(s, parts[i].start));
            }
            for (s = Math.Max(s, from); s < e;)
            {
                if (s < start || s >= end)
                {
                    day = DateTimeOffset.FromUnixTimeMilliseconds(s).LocalDateTime.Date;
                    (start, end) = (Utc(day), Utc(day.AddDays(1)));
                }
                long stop = Math.Min(e, end);
                if (!days.TryGetValue(day, out var d)) days[day] = d = [];
                d[app] = d.GetValueOrDefault(app) + stop - s;
                s = stop;
            }
        });

        using var ms = new MemoryStream();
        using (var w = new Utf8JsonWriter(ms))
        {
            w.WriteStartObject();
            w.WriteNumber("now", clock);
            w.WriteNumber("goal", int.TryParse(store.Get("goal"), out int g) ? g : 40);
            w.WriteString("theme", store.Get("theme"));
            var times = Pomodoro.Times(store.Get("pomodoro")) ?? Pomodoro.Times(Pomodoro.Default)!;
            w.WriteString("card", store.Get("card") ?? "orbit");
            w.WriteString("cardseen", store.Get("cardseen") ?? "");
            w.WriteStartObject("recap");
            w.WriteString("hour", store.Get("recap") ?? Recap.Default);
            foreach (string part in (string[])["day", "seen", "show"]) w.WriteString(part, store.Get("recap" + part) ?? "");
            w.WriteEndObject();
            w.WriteBoolean("aimshow", store.Get("aimshow") == "1"); // se llega desde el aviso del domingo
            w.WriteStartObject("pomodoro");
            w.WriteBoolean("on", store.Get("pomodoro_on") == "1");
            w.WriteStartArray("times");
            foreach (int t in times) w.WriteNumberValue(t);
            w.WriteEndArray();
            // El de la sesión en curso: descanso, bloque, si avanza, duración de la fase, lo que faltaba y a qué hora. Lo escribe SyncPomodoro.
            long[] live = [.. (store.Get("pomodoro_now") ?? "").Split(',').Select(x => long.TryParse(x, out long v) ? v : 0)];
            if (live.Length == 6 && sessions.Any(s => s.State != SessionState.Ended))
            {
                w.WriteStartObject("now");
                w.WriteBoolean("rest", live[0] != 0);
                w.WriteNumber("round", live[1]);
                w.WriteNumber("left", live[2] == 0 ? live[4] : Math.Max(0, live[4] - Math.Max(0, clock - live[5])));
                w.WriteBoolean("counting", live[2] != 0);
                w.WriteEndObject();
            }
            w.WriteEndObject();
            if (store.Cut(clock) is { } cut)
            {
                w.WriteStartObject("cut");
                w.WriteString("project", cut.Project);
                w.WriteNumber("minutes", cut.Parts.Sum(p => p.end - p.start) / 60_000d);
                w.WriteNumber("at", cut.Parts[^1].end);
                w.WriteEndObject();
            }
            w.WriteString("update", store.Get("update") is { } ready && Update.Newer(ready, Update.Current) ? ready : "");
            w.WriteStartObject("apps");
            foreach (var (id, _, name) in store.Apps()) w.WriteString(id.ToString(), name);
            w.WriteEndObject();
            w.WriteStartObject("kinds");
            foreach (var (id, kind) in store.Kinds()) w.WriteNumber(id.ToString(), (int)kind);
            w.WriteEndObject();
            w.WriteStartObject("days");
            foreach (var (d, used) in days)
            {
                w.WriteStartObject($"{d:yyyy-MM-dd}");
                foreach (var (app, t) in used) w.WriteNumber(app.ToString(), t);
                w.WriteEndObject();
            }
            w.WriteEndObject();
            var done = store.TasksDone();
            var perSession = done.CountBy(t => t.session).ToDictionary();
            foreach (var s in sessions) Extend(s, clock);
            var commits = Commits.BySession(sessions, store.CommitsFrom(from));
            w.WriteStartArray("sessions");
            foreach (var s in sessions)
            {
                w.WriteStartObject();
                w.WriteNumber("id", s.Id);
                w.WriteString("project", s.Project);
                w.WriteNumber("start", s.Start);
                w.WriteNumber("state", (int)s.State);
                w.WriteNumber("tasks", perSession.GetValueOrDefault(s.Id));
                w.WriteNumber("xp", Progress.SessionXp(s.Parts.Sum(p => p.end - p.start) / 60_000d));
                w.WriteStartArray("apps");
                foreach (var (app, _) in inside[s.Id].Where(a => a.Value >= 30_000).OrderByDescending(a => a.Value).Take(5)) w.WriteNumberValue(app);
                w.WriteEndArray();
                w.WriteStartArray("parts");
                foreach (var (a, b) in s.Parts)
                {
                    w.WriteStartArray();
                    w.WriteNumberValue(a);
                    w.WriteNumberValue(b);
                    w.WriteEndArray();
                }
                w.WriteEndArray();
                if (commits.TryGetValue(s.Id, out var made))
                {
                    w.WriteStartArray("commits");
                    foreach (var c in made)
                    {
                        w.WriteStartArray();
                        w.WriteNumberValue(c.At);
                        w.WriteStringValue(Path.GetFileName(c.Repo));
                        w.WriteStringValue(c.Subject);
                        w.WriteNumberValue(c.Added);
                        w.WriteNumberValue(c.Removed);
                        w.WriteEndArray();
                    }
                    w.WriteEndArray();
                }
                w.WriteEndObject();
            }
            w.WriteEndArray();
            w.WriteStartObject("repos");
            w.WriteBoolean("git", Commits.Git != null);
            w.WriteBoolean("asked", store.Get("repos") != null);
            w.WriteStartArray("folders");
            foreach (string f in Commits.Folders(store)) w.WriteStringValue(f);
            w.WriteEndArray();
            w.WriteEndObject();
            w.WriteStartArray("tasks");
            foreach (var t in store.Tasks(0, from))
            {
                w.WriteStartObject();
                w.WriteNumber("id", t.Id);
                w.WriteString("text", t.Text);
                w.WriteNumber("done", t.Done);
                w.WriteString("project", t.Project);
                w.WriteEndObject();
            }
            w.WriteEndArray();
            w.WriteBoolean("moneyhide", store.Get("moneyhide") == "1");
            w.WriteStartArray("money");
            foreach (var m in store.MoneyRows())
            {
                w.WriteStartArray();
                w.WriteNumberValue(m.Id);
                w.WriteNumberValue(m.Day);
                w.WriteNumberValue(m.Cents);
                w.WriteStringValue(m.Source);
                w.WriteStringValue(m.Note);
                w.WriteEndArray();
            }
            w.WriteEndArray();
            w.WriteStartArray("posts");
            var posts = store.Posts();
            var comments = posts.Where(p => p.Parent != 0).ToLookup(p => p.Parent);
            foreach (var p in posts.Where(p => p.Parent == 0))
            {
                w.WriteStartObject();
                w.WriteNumber("id", p.Id);
                w.WriteNumber("session", p.Session);
                w.WriteNumber("at", p.At);
                w.WriteString("text", p.Text);
                w.WriteStartArray("images");
                foreach (string photo in p.Photos) w.WriteStringValue(photo);
                w.WriteEndArray();
                w.WriteBoolean("liked", p.Liked);
                w.WriteBoolean("hidden", p.Hidden);
                w.WriteStartArray("comments");
                foreach (var c in comments[p.Id])
                {
                    w.WriteStartObject();
                    w.WriteNumber("id", c.Id);
                    w.WriteNumber("at", c.At);
                    w.WriteString("text", c.Text);
                    w.WriteEndObject();
                }
                w.WriteEndArray();
                w.WriteEndObject();
            }
            w.WriteEndArray();
            w.WriteStartObject("me");
            w.WriteString("name", store.Get("name") ?? Environment.UserName);
            foreach (var field in (string[])["photo", "banner", "bio", "instagram", "linkedin", "github", "web"]) w.WriteString(field, store.Get(field) ?? "");
            w.WriteEndObject();
            w.WriteStartObject("phone");
            w.WriteBoolean("on", Phone.On(store));
            w.WriteString("topic", store.Get("phone_topic") ?? "");
            w.WriteEndObject();
            w.WriteStartObject("cloud"); // la cuenta; nunca su clave
            w.WriteBoolean("on", store.Get("cloud_token") is { Length: > 0 });
            w.WriteBoolean("needed", Cloud.Needed(store));
            w.WriteBoolean("goal", store.Get("goal") != null); // si ya eligió su meta semanal
            w.WriteString("name", store.Get("cloud_name") ?? "");
            w.WriteNumber("last", long.TryParse(store.Get("cloud_last"), out long synced) ? synced : 0);
            w.WriteString("error", store.Get("cloud_error") ?? "");
            w.WriteEndObject();
            static int Day(DateTime d) => d.Year * 10000 + d.Month * 100 + d.Day;
            var tokens = store.Tokens(Day(first));
            w.WriteStartObject("ai"); // tokens de cada programa en los últimos 7 días; los que no se usaron no van
            var week = Enumerable.Range(0, 7).Select(i => Day(now.AddDays(i - 6))).ToArray();
            foreach (var tool in Enum.GetValues<Tool>())
            {
                long[] used = [.. week.Select(d => tokens.Where(t => t.Tool == tool && t.Day == d).Sum(t => t.Fresh + t.Output))];
                if (used.Sum() == 0) continue;
                w.WriteStartArray(tool.ToString().ToLowerInvariant());
                foreach (long n in used) w.WriteNumberValue(n);
                w.WriteEndArray();
            }
            w.WriteEndObject();
            w.WritePropertyName("limits");
            w.WriteRawValue(store.Get("limits") ?? "{}");
            w.WriteStartObject("claude");
            foreach (var date in tokens.Where(t => t.Tool == Tool.Claude).GroupBy(t => t.Day))
            {
                w.WriteStartArray($"{date.Key / 10000}-{date.Key / 100 % 100:00}-{date.Key % 100:00}");
                foreach (var t in date)
                {
                    w.WriteStartArray();
                    w.WriteStringValue(t.Model);
                    w.WriteStringValue(t.Folder);
                    w.WriteNumberValue(t.Fresh);
                    w.WriteNumberValue(t.Output);
                    w.WriteNumberValue(t.Cached);
                    w.WriteEndArray();
                }
                w.WriteEndArray();
            }
            w.WriteEndObject();
            w.WriteStartArray("projects");
            var goals = store.Goals();
            foreach (var (id, name) in store.Projects())
            {
                w.WriteStartObject();
                w.WriteNumber("id", id);
                w.WriteString("name", name);
                w.WriteNumber("goal", goals[id]);
                w.WriteEndObject();
            }
            w.WriteEndArray();
            var all = store.Sessions(0); // el progreso cuenta desde siempre, no solo el último año
            foreach (var s in all) Extend(s, clock);
            var time = Habits.Time(all);
            var habits = WriteHabits(w, store, time, now);
            WriteAims(w, store, new(time, [.. store.ProjectTasksDone().Select(t => (DateTimeOffset.FromUnixTimeMilliseconds(t.at).LocalDateTime.Date, t.project))], habits, store.MoneyRows().GroupBy(m => m.Day).ToDictionary(g => g.Key, g => g.Sum(m => m.Cents)), now));
            WriteProgress(w, Progress.Build(all, done.Select(t => t.at), now));
            w.WriteNumber("tokens", store.Tokens(0).Where(t => t.Tool == Tool.Claude).Sum(t => t.Fresh + t.Output));
            w.WriteEndObject();
        }
        return ms.ToArray();
    }

    /// <summary>Los tramos de un día, en minutos desde medianoche: app, inicio y fin. Los seguidos de la misma app van juntos.</summary>
    public static byte[] Day(Store store, DateTime day)
    {
        static long Utc(DateTime d) => new DateTimeOffset(DateTime.SpecifyKind(d, DateTimeKind.Unspecified)).ToUnixTimeMilliseconds();
        long from = Utc(day.Date), to = Utc(day.Date.AddDays(1));
        var all = new List<(long app, long start, long end)>();
        store.EachSegment(from, (app, s, e) =>
        {
            (s, e) = (Math.Max(s, from), Math.Min(e, to));
            if (s >= e) return;
            if (all.Count > 0 && all[^1] is var last && last.app == app && s - last.end < 5000) all[^1] = (app, last.start, e);
            else all.Add((app, s, e));
        });
        using var ms = new MemoryStream();
        using (var w = new Utf8JsonWriter(ms))
        {
            w.WriteStartArray();
            foreach (var (app, s, e) in all)
            {
                w.WriteStartArray();
                w.WriteNumberValue(app);
                w.WriteNumberValue(Math.Round((s - from) / 60_000d, 2));
                w.WriteNumberValue(Math.Round((e - from) / 60_000d, 2));
                w.WriteEndArray();
            }
            w.WriteEndArray();
        }
        return ms.ToArray();
    }

    /// <summary>La parte abierta se guarda cada minuto; aquí llega hasta ahora.</summary>
    static void Extend(SessionRow s, long clock)
    {
        if (s.State == SessionState.Running) s.Parts[^1] = (s.Parts[^1].start, Math.Max(s.Parts[^1].end, clock));
    }

    /// <summary>days: el estado de cada día hasta hoy (ver HabitState). wave: la altura de la ola en ellos.</summary>
    static Dictionary<long, (Habit habit, Func<DateTime, bool> done)> WriteHabits(Utf8JsonWriter w, Store store, Dictionary<(string project, DateTime day), double> time, DateTime now)
    {
        var marks = store.HabitMarks();
        var made = new Dictionary<long, (Habit, Func<DateTime, bool>)>();
        w.WriteStartArray("habits");
        foreach (var h in store.HabitRows())
        {
            var v = Habits.Build(h, marks.GetValueOrDefault(h.Id) ?? [], time, now);
            made[h.Id] = (h, v.Made);
            w.WriteStartObject();
            w.WriteNumber("id", h.Id);
            w.WriteString("name", h.Name);
            w.WriteNumber("times", h.Times);
            w.WriteNumber("on", h.Days);
            w.WriteString("project", h.Project);
            w.WriteNumber("minutes", h.Minutes);
            w.WriteNumber("amount", h.Amount);
            w.WriteString("unit", h.Unit);
            w.WriteBoolean("archived", h.Archived);
            w.WriteStartArray("days");
            foreach (var s in v.States) w.WriteNumberValue((int)s);
            w.WriteEndArray();
            w.WriteStartArray("counts");
            foreach (int n in v.Counts) w.WriteNumberValue(n);
            w.WriteEndArray();
            w.WriteStartArray("wave");
            foreach (double l in v.Levels) w.WriteNumberValue(Math.Round(l, 3));
            w.WriteEndArray();
            w.WriteNumber("run", v.Run);
            w.WriteNumber("week", v.Week);
            w.WriteBoolean("due", v.Due);
            w.WriteBoolean("must", v.Must);
            w.WriteNumber("today", v.Today);
            w.WriteEndObject();
        }
        w.WriteEndArray();
        return made;
    }

    static void WriteAims(Utf8JsonWriter w, Store store, AimFacts facts)
    {
        var steps = store.AimSteps().ToLookup(s => s.Aim);
        w.WriteStartArray("aims");
        foreach (var a in store.AimRows())
        {
            w.WriteStartObject();
            w.WriteNumber("id", a.Id);
            w.WriteString("name", a.Name);
            w.WriteString("know", a.Know);
            w.WriteNumber("from", a.From);
            w.WriteNumber("to", a.To);
            w.WriteString("if", a.If);
            w.WriteString("then", a.Then);
            w.WriteNumber("state", (int)a.State);
            w.WriteNumber("why", a.Why);
            w.WriteNumber("seen", a.Seen);
            w.WriteBoolean("due", Aims.ReviewDue(a, facts.Now));
            w.WriteStartArray("steps");
            foreach (var s in steps[a.Id])
            {
                var v = Aims.Build(s, a.From, facts);
                w.WriteStartObject();
                w.WriteNumber("id", s.Id);
                w.WriteString("name", s.Name);
                w.WriteNumber("kind", (int)s.Kind);
                w.WriteNumber("target", s.Target);
                w.WriteNumber("base", s.Base);
                w.WriteString("ref", s.Ref);
                w.WriteNumber("habit", s.Habit);
                w.WriteNumber("months", s.Months);
                w.WriteNumber("to", s.To);
                w.WriteNumber("value", v.Value);
                w.WriteBoolean("done", v.Done);
                w.WriteNumber("week", v.Week);
                w.WriteEndObject();
            }
            w.WriteEndArray();
            w.WriteEndObject();
        }
        w.WriteEndArray();
    }

    static void WriteProgress(Utf8JsonWriter w, Progress p)
    {
        w.WriteStartObject("progress");
        w.WriteNumber("xp", p.Xp);
        w.WriteNumber("week", p.WeekXp);
        w.WriteNumber("level", p.Level);
        w.WriteNumber("from", Progress.Floor(p.Level));
        w.WriteNumber("to", Progress.Floor(p.Level + 1));
        w.WriteNumber("recent", p.Recent);
        w.WriteNumber("sessions", p.Sessions);
        w.WriteNumber("total", p.Total);
        w.WriteNumber("longest", p.Longest);
        w.WriteNumber("streak", p.BestStreak);
        w.WriteStartArray("leagues");
        foreach (var (name, hours) in Progress.Leagues)
        {
            w.WriteStartObject();
            w.WriteString("name", name);
            w.WriteNumber("hours", hours);
            w.WriteEndObject();
        }
        w.WriteEndArray();
        w.WriteStartArray("weeks");
        foreach (var (day, xp, streak) in p.Weeks)
        {
            w.WriteStartObject();
            w.WriteString("day", day.ToString("yyyy-MM-dd"));
            w.WriteNumber("xp", xp);
            w.WriteNumber("streak", streak);
            w.WriteEndObject();
        }
        w.WriteEndArray();
        w.WriteStartArray("challenges");
        foreach (var c in p.Challenges)
        {
            w.WriteStartObject();
            w.WriteString("text", c.Text);
            w.WriteNumber("value", c.Value);
            w.WriteNumber("target", c.Target);
            w.WriteEndObject();
        }
        w.WriteEndArray();
        w.WriteStartArray("badges");
        foreach (var b in p.Badges)
        {
            w.WriteStartObject();
            w.WriteString("name", b.Name);
            w.WriteString("text", b.Text);
            w.WriteString("unit", b.Unit);
            w.WriteNumber("value", b.Value);
            w.WriteNumber("target", b.Target);
            w.WriteString("day", b.Day?.ToString("yyyy-MM-dd"));
            w.WriteEndObject();
        }
        w.WriteEndArray();
        w.WriteEndObject();
    }
}
