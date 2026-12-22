namespace Rastro;

public sealed record Challenge(string Text, int Value, int Target)
{
    public bool Done => Value >= Target;
}

/// <summary>Logro permanente. Day: cuándo se consiguió, o null.</summary>
public sealed record Badge(string Name, string Text, string Unit, double Value, double Target, DateTime? Day);

/// <summary>XP, nivel, retos y logros. Nada se guarda: todo sale de las sesiones y tareas, así que cambiar
/// una regla de aquí también cambia lo ya ganado.</summary>
public sealed class Progress
{
    public const int LongSession = 90, Reward = 100, StreakMinutes = 10;

    /// <summary>Hitos dentro de una sesión: a los tantos minutos, tanto XP extra.</summary>
    public static readonly (int minutes, int xp)[] Steps = [(25, 10), (50, 20), (90, 30), (120, 40), (180, 50), (240, 60)];

    /// <summary>Liga según las horas en sesión de los últimos 7 días.</summary>
    public static readonly (string name, int hours)[] Leagues = [("Bronce", 0), ("Plata", 10), ("Oro", 20), ("Platino", 30), ("Diamante", 40), ("Leyenda", 50)];

    public int Xp { get; private init; }
    /// <summary>Horas en sesión de los últimos 7 días, contando hoy.</summary>
    public double Recent { get; private init; }
    public int WeekXp { get; private init; }
    public int Sessions { get; private init; }
    /// <summary>Minutos en sesión desde siempre, y los de la sesión más larga.</summary>
    public double Total { get; private init; }
    public double Longest { get; private init; }
    public int BestStreak { get; private init; }
    public int Level { get; private init; }
    /// <summary>Semanas con actividad, para sus cards: su lunes, el XP ganado y la racha más larga que se alcanzó en ella.</summary>
    public List<(DateTime day, int xp, int streak)> Weeks { get; private init; } = [];
    public List<Challenge> Challenges { get; private init; } = [];
    public List<Badge> Badges { get; private init; } = [];

    /// <summary>XP acumulado con el que empieza un nivel: 0, 100, 300, 600, 1000…</summary>
    public static int Floor(int level) => 50 * level * (level - 1);

    public static DateTime Monday(DateTime d) => d.Date.AddDays(-(((int)d.DayOfWeek + 6) % 7));

    sealed record Item(DateTime Start, double Minutes, string Project)
    {
        public int Xp => SessionXp(Minutes);
    }

    public static int SessionXp(double minutes) => (int)(minutes * (minutes >= LongSession ? 1.2 : 1)) + Steps.Where(s => minutes >= s.minutes).Sum(s => s.xp);

    public static Progress Build(IEnumerable<SessionRow> rows, IEnumerable<long> tasksDone, DateTime now)
    {
        static DateTime Local(long t) => DateTimeOffset.FromUnixTimeMilliseconds(t).LocalDateTime;
        var sessions = new List<Item>();
        var days = new SortedDictionary<DateTime, double>();
        foreach (var r in rows)
        {
            double total = 0;
            foreach (var (from, to) in r.Parts)
            {
                total += Math.Max(0, to - from) / 60_000d;
                for (long t = from; t < to;)
                {
                    var day = Local(t).Date;
                    long stop = Math.Min(to, new DateTimeOffset(day.AddDays(1)).ToUnixTimeMilliseconds());
                    if (stop <= t) stop = to;
                    days[day] = days.GetValueOrDefault(day) + (stop - t) / 60_000d;
                    t = stop;
                }
            }
            if (total > 0) sessions.Add(new(Local(r.Start), total, r.Project));
        }
        sessions.Sort((a, b) => a.Start.CompareTo(b.Start));
        var tasks = tasksDone.Order().Select(Local).ToList();

        // Retos de cada semana con actividad, incluida la actual.
        var byWeek = sessions.ToLookup(s => Monday(s.Start));
        var daysByWeek = days.ToLookup(d => Monday(d.Key), d => d.Value);
        var tasksByWeek = tasks.ToLookup(Monday);
        List<Challenge> Week(DateTime w) => Weekly(w, [.. byWeek[w]], [.. daysByWeek[w]], tasksByWeek[w].Count());
        var current = Monday(now);
        var weeks = byWeek.Select(g => g.Key).Concat(daysByWeek.Select(g => g.Key)).Concat(tasksByWeek.Select(g => g.Key)).Where(w => w <= current).Distinct().Order()
            .Select(w => (day: w, done: Week(w).Count(c => c.Done))).ToList();

        int xp = sessions.Sum(s => s.Xp) + weeks.Sum(w => w.done) * Reward, level = 1;
        while (Floor(level + 1) <= xp) level++;
        int run = 0, best = 0;
        DateTime last = default;
        var streaks = new Dictionary<DateTime, int>();
        foreach (var (d, _) in days.Where(d => d.Value >= StreakMinutes))
        {
            best = Math.Max(best, run = d == last.AddDays(1) ? run + 1 : 1);
            streaks[Monday(d)] = Math.Max(streaks.GetValueOrDefault(Monday(d)), run);
            last = d;
        }
        return new()
        {
            Sessions = sessions.Count,
            Total = sessions.Sum(s => s.Minutes),
            Longest = sessions.Count == 0 ? 0 : sessions.Max(s => s.Minutes),
            BestStreak = best,
            Xp = xp,
            Level = level,
            Recent = days.Where(d => d.Key > now.Date.AddDays(-7) && d.Key <= now.Date).Sum(d => d.Value) / 60,
            WeekXp = byWeek[current].Sum(s => s.Xp) + weeks.Where(w => w.day == current).Sum(w => w.done) * Reward,
            Weeks = [.. weeks.Select(w => (w.day, byWeek[w.day].Sum(s => s.Xp) + w.done * Reward, streaks.GetValueOrDefault(w.day)))],
            Challenges = Week(current),
            Badges = Earned(sessions, days, tasks, weeks),
        };
    }

    /// <summary>Tres retos por semana (constancia, profundidad y orden), que rotan cada tres semanas.</summary>
    static List<Challenge> Weekly(DateTime monday, Item[] sessions, double[] days, int tasks)
    {
        int turn = (monday - new DateTime(2024, 1, 1)).Days / 7 % 3;
        int Days(int minutes) => days.Count(d => d >= minutes);
        int Sessions(int minutes) => sessions.Count(s => s.Minutes >= minutes);
        return turn switch
        {
            0 => [new("30 min en sesión durante 4 días", Days(30), 4), new("2 sesiones largas, de 90 min o más", Sessions(LongSession), 2), new("Completa 5 tareas", tasks, 5)],
            1 => [new("2 h en sesión durante 3 días", Days(120), 3), new("4 sesiones de 45 min o más", Sessions(45), 4), new("Completa 10 tareas", tasks, 10)],
            _ => [new("30 min en sesión durante 5 días", Days(30), 5), new("Una sesión de 2 h o más", Sessions(120), 1),
                new("Empieza antes de las 10:00 en 3 días", sessions.Where(s => s.Start.Hour is >= 5 and < 10).Select(s => s.Start.Date).Distinct().Count(), 3)],
        };
    }

    static List<Badge> Earned(List<Item> sessions, SortedDictionary<DateTime, double> days, List<DateTime> tasks, List<(DateTime day, int done)> weeks)
    {
        // Cada serie dice qué valor se tenía en cada fecha; el logro se gana la primera vez que alcanza el objetivo.
        var length = sessions.Select(s => (s.Start.Date, s.Minutes)).ToList();
        var day = days.Select(d => (d.Key, d.Value / 60)).ToList();
        List<(DateTime, double)> total = [], streak = [], project = [];
        double sum = 0;
        int run = 0;
        DateTime last = default;
        foreach (var (d, m) in days)
        {
            total.Add((d, (sum += m) / 60));
            if (m < StreakMinutes) continue;
            run = d == last.AddDays(1) ? run + 1 : 1;
            last = d;
            streak.Add((d, run));
        }
        var projects = new Dictionary<string, double>();
        foreach (var s in sessions.Where(s => s.Project.Length > 0))
            project.Add((s.Start.Date, projects[s.Project] = projects.GetValueOrDefault(s.Project) + s.Minutes / 60));
        var done = tasks.Select((t, i) => (t.Date, i + 1d)).ToList();
        var full = weeks.Select(w => (w.day, (double)w.done)).ToList();

        static Badge Make(string name, string text, string unit, double target, List<(DateTime day, double value)> series)
        {
            int i = series.FindIndex(x => x.value >= target);
            return new(name, text, unit, i >= 0 ? target : series.Count == 0 ? 0 : series.Max(x => x.value), target, i >= 0 ? series[i].day : null);
        }
        return
        [
            Make("Primer paso", "Una sesión de 10 min", "min", 10, length),
            Make("A fondo", "Una sesión de 90 min", "min", 90, length),
            Make("Maratón", "Una sesión de 3 h", "min", 180, length),
            Make("Gran día", "6 h en sesión en un día", "h", 6, day),
            Make("Arranque", "3 días de racha", "días", 3, streak),
            Make("Semana entera", "7 días de racha", "días", 7, streak),
            Make("Hábito", "30 días de racha", "días", 30, streak),
            Make("Imparable", "100 días de racha", "días", 100, streak),
            Make("10 horas", "10 h en sesión", "h", 10, total),
            Make("100 horas", "100 h en sesión", "h", 100, total),
            Make("500 horas", "500 h en sesión", "h", 500, total),
            Make("Especialista", "100 h en un proyecto", "h", 100, project),
            Make("Manos a la obra", "10 tareas completadas", "tareas", 10, done),
            Make("Cien hechas", "100 tareas completadas", "tareas", 100, done),
            Make("Pleno", "Los 3 retos en una semana", "retos", 3, full),
        ];
    }
}
