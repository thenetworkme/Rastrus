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
        store.EachSegment(from, (app, s, e) =>
        {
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
            w.WriteStartArray("sessions");
            foreach (var s in store.Sessions(from))
            {
                Extend(s, clock);
                w.WriteStartObject();
                w.WriteNumber("id", s.Id);
                w.WriteString("project", s.Project);
                w.WriteNumber("start", s.Start);
                w.WriteNumber("state", (int)s.State);
                w.WriteNumber("tasks", perSession.GetValueOrDefault(s.Id));
                w.WriteStartArray("parts");
                foreach (var (a, b) in s.Parts)
                {
                    w.WriteStartArray();
                    w.WriteNumberValue(a);
                    w.WriteNumberValue(b);
                    w.WriteEndArray();
                }
                w.WriteEndArray();
                w.WriteEndObject();
            }
            w.WriteEndArray();
            w.WriteStartArray("tasks");
            foreach (var t in store.Tasks(0, Utc(now.Date.AddDays(-6))))
            {
                w.WriteStartObject();
                w.WriteNumber("id", t.Id);
                w.WriteString("text", t.Text);
                w.WriteNumber("done", t.Done);
                w.WriteString("project", t.Project);
                w.WriteEndObject();
            }
            w.WriteEndArray();
            w.WriteStartObject("claude");
            foreach (var date in store.Tokens(first.Year * 10000 + first.Month * 100 + first.Day).GroupBy(t => t.Day))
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
            WriteProgress(w, Progress.Build(all, done.Select(t => t.at), now));
            w.WriteEndObject();
        }
        return ms.ToArray();
    }

    /// <summary>La parte abierta se guarda cada minuto; aquí llega hasta ahora.</summary>
    static void Extend(SessionRow s, long clock)
    {
        if (s.State == SessionState.Running) s.Parts[^1] = (s.Parts[^1].start, Math.Max(s.Parts[^1].end, clock));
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
        w.WriteStartArray("leagues");
        foreach (var (name, hours) in Progress.Leagues)
        {
            w.WriteStartObject();
            w.WriteString("name", name);
            w.WriteNumber("hours", hours);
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
