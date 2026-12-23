namespace Rastro;

/// <summary>La carrera contra tu mejor semana: cuánto llevas hoy frente a lo que ella llevaba en este mismo momento, de lunes a domingo.</summary>
public sealed class Race
{
    const long Day = 86_400_000, Least = 3_600_000; // con menos de una hora no hay contra qué correr

    readonly DateTime monday;
    readonly List<(long start, long end)> ghost, mine; // en ms desde el lunes, hora local
    readonly long started = -1; // la sesión en curso

    /// <summary>El lunes de la mejor semana y sus horas en ms.</summary>
    public DateTime Best { get; }
    public long Total { get; }

    Race(DateTime monday, DateTime best, List<(long, long)> ghost, List<(long, long)> mine, long started)
    {
        (this.monday, Best, this.ghost, this.mine, this.started) = (monday, best, ghost, mine, started);
        Total = Sum(ghost, long.MaxValue);
    }

    /// <summary>null si aún no hay una semana anterior que valga. live: la sesión en curso, cuyo tiempo se da en cada consulta.</summary>
    public static Race? Build(IEnumerable<SessionRow> sessions, long live, DateTime now)
    {
        var monday = Progress.Monday(now.Date);
        var weeks = new Dictionary<DateTime, List<(long, long)>>();
        long started = -1;
        foreach (var s in sessions)
        {
            if (live != 0 && s.Id == live) { started = Math.Max(0, (long)(Local(s.Start) - monday).TotalMilliseconds); continue; }
            foreach (var (from, to) in s.Parts)
                for (DateTime a = Local(from), b = Local(to); a < b;)
                {
                    var week = Progress.Monday(a.Date);
                    var stop = b < week.AddDays(7) ? b : week.AddDays(7);
                    if (!weeks.TryGetValue(week, out var parts)) weeks[week] = parts = [];
                    parts.Add(((long)(a - week).TotalMilliseconds, (long)(stop - week).TotalMilliseconds));
                    a = stop;
                }
        }
        var best = weeks.Where(w => w.Key < monday).OrderByDescending(w => Sum(w.Value, long.MaxValue)).ThenByDescending(w => w.Key).FirstOrDefault();
        return best.Value == null || Sum(best.Value, long.MaxValue) < Least ? null : new(monday, best.Key, best.Value, weeks.GetValueOrDefault(monday) ?? [], started);
    }

    static DateTime Local(long t) => DateTimeOffset.FromUnixTimeMilliseconds(t).LocalDateTime;
    static long Sum(List<(long start, long end)> parts, long until) => parts.Sum(p => Math.Max(0, Math.Min(p.end, until) - p.start));

    /// <summary>Sigue siendo la semana para la que se calculó.</summary>
    public bool Current(DateTime now) => Progress.Monday(now.Date) == monday;

    long At(DateTime now) => Math.Clamp((long)(now - monday).TotalMilliseconds, 0, 7 * Day);

    /// <summary>Lo que llevas esta semana. current: lo que lleva la sesión en curso.</summary>
    public long Mine(DateTime now, long current) => Sum(mine, long.MaxValue) + Math.Min(current, At(now));

    /// <summary>Ventaja en ms; negativa si vas por detrás.</summary>
    public long Lead(DateTime now, long current) => Mine(now, current) - Sum(ghost, At(now));

    /// <summary>La ventaja desde el lunes hasta ahora: qué parte de la semana y cuántos ms.</summary>
    public List<(float at, long lead)> Line(DateTime now, long current)
    {
        long end = At(now);
        current = Math.Min(current, end);
        var r = new List<(float, long)>();
        for (long t = 0; t < end; t += Day / 12) r.Add((t / (7f * Day), Sum(mine, t) + Live(t) - Sum(ghost, t)));
        r.Add((end / (7f * Day), Lead(now, current)));
        return r;

        long Live(long t) => started < 0 || t <= started || end <= started ? 0 : (long)(current * ((t - started) / (double)(end - started)));
    }

    /// <summary>"Vas 25 min por delante".</summary>
    public static string Say(long lead)
    {
        long m = Math.Abs(lead) / 60_000;
        return m == 0 ? "Vas igual" : $"Vas {(m < 60 ? $"{m} min" : m % 60 == 0 ? $"{m / 60} h" : $"{m / 60} h {m % 60} min")} por {(lead > 0 ? "delante" : "detrás")}";
    }
}
