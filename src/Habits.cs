using System.Globalization;

namespace Rastro;

/// <summary>Times: veces por semana, o 0 si es en días fijos. Days: esos días, un bit cada uno desde el lunes.
/// Con Project se cumple solo al llegar a Minutes en sus sesiones del día. Con Amount, al llegar a esa cantidad de Unit.</summary>
public sealed record Habit(long Id, string Name, int Times, int Days, string Project = "", int Minutes = 0, long Created = 0, bool Archived = false, int Amount = 0, string Unit = "");

/// <summary>Rest: no tocaba, o aún se puede. Auto: hecho con las sesiones, así que no se puede desmarcar.</summary>
public enum HabitState { Rest, Done, Auto, Missed }

/// <summary>Cómo va un hábito. Nada de esto se guarda: sale de las marcas y de las sesiones.</summary>
public sealed class Habits
{
    public const int MaxName = 40, MaxProject = 40, MaxUnit = 16, MaxAmount = 10_000, MaxCount = 100_000, Everyday = 127;
    /// <summary>Cuántos días se dibujan, hoy incluido, y cuántos se pueden corregir.</summary>
    public const int Shown = 32, Editable = 7;

    public HabitState[] States { get; private init; } = [];
    /// <summary>Cuánto se hizo cada día, si el hábito tiene cantidad.</summary>
    public int[] Counts { get; private init; } = [];
    /// <summary>La altura de la ola cada día, de 0 a 1: sube al cumplir y baja al fallar.</summary>
    public double[] Levels { get; private init; } = [];
    /// <summary>Días, veces o semanas cumplidos seguidos. Lo de hoy, o lo de esta semana, no corta hasta que termina.</summary>
    public int Run { get; private init; }
    public int Week { get; private init; }
    /// <summary>Hoy cuenta: es uno de sus días, o aún faltan veces esta semana.</summary>
    public bool Due { get; private init; }
    /// <summary>Si no se hace hoy, falla.</summary>
    public bool Must { get; private init; }
    /// <summary>Minutos de hoy en las sesiones de su proyecto.</summary>
    public int Today { get; private init; }
    /// <summary>Si se cumplió un día cualquiera; lo usan las metas.</summary>
    public Func<DateTime, bool> Made { get; private init; } = _ => false;

    public static int Key(DateTime d) => d.Year * 10000 + d.Month * 100 + d.Day;
    public static DateTime Date(int key) => new(key / 10000, key / 100 % 100, key % 100);
    public static bool On(Habit h, DateTime d) => (h.Days & Bit(d)) != 0;
    /// <summary>Cuántos días por semana pide.</summary>
    public static int PerWeek(Habit h) => h.Times > 0 ? h.Times : System.Numerics.BitOperations.PopCount((uint)h.Days);
    static int Bit(DateTime d) => 1 << (((int)d.DayOfWeek + 6) % 7);

    /// <summary>Lee "nombre\nregla\nproyecto\nminutos\ncantidad\nunidad", como lo envía la ventana. La regla es t3 (veces por semana) o d21 (días fijos). null si algo no vale.</summary>
    public static Habit? Read(string text)
    {
        if (text.Length > 300 || text.Split('\n') is not [var name, var rule, var project, var minutes, var amount, var unit]) return null;
        if ((name = Store.OneLine(name, MaxName)).Length == 0 || rule.Length < 2 || !int.TryParse(rule.AsSpan(1), NumberStyles.None, CultureInfo.InvariantCulture, out int n)) return null;
        if (!(rule[0] == 't' && n is >= 1 and <= 7 || rule[0] == 'd' && n is >= 1 and <= Everyday)) return null;
        project = Store.OneLine(project, MaxProject);
        if (!int.TryParse(minutes, NumberStyles.None, CultureInfo.InvariantCulture, out int m) || (project.Length == 0 ? m != 0 : m is < 5 or > 600)) return null;
        unit = Store.OneLine(unit, MaxUnit);
        if (!int.TryParse(amount, NumberStyles.None, CultureInfo.InvariantCulture, out int goal) || (goal == 0 ? unit.Length > 0 : goal > MaxAmount || m > 0)) return null; // con sesiones o con cantidad, no las dos
        bool fixedDays = rule[0] == 'd' || n == 7; // 7 por semana es cada día
        return new(0, name, fixedDays ? 0 : n, rule[0] == 'd' ? n : fixedDays ? Everyday : 0, project, m, Amount: goal, Unit: unit);
    }

    /// <summary>Lee "hábito|aaaammdd|1", o 0 para quitar la marca. Solo la última semana.</summary>
    public static (long id, int day, bool on)? ReadMark(string text, DateTime now)
    {
        if (text.Split('|') is not [var a, var b, "0" or "1"] || !long.TryParse(a, out long id) || ReadDay(b, now) is not { } day) return null;
        return (id, day, text.EndsWith('1'));
    }

    /// <summary>Lee "hábito|aaaammdd|12", la cantidad de ese día, o "+1" para sumarla a la que hubiera.</summary>
    public static (long id, int day, int count, bool add)? ReadCount(string text, DateTime now)
    {
        if (text.Split('|') is not [var a, var b, var c] || !long.TryParse(a, out long id) || ReadDay(b, now) is not { } day) return null;
        bool add = c.StartsWith('+');
        return int.TryParse(add ? c[1..] : c, NumberStyles.None, CultureInfo.InvariantCulture, out int n) && n <= MaxCount && (n > 0 || !add) ? (id, day, n, add) : null;
    }

    static int? ReadDay(string text, DateTime now) =>
        DateTime.TryParseExact(text, "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day) && day <= now.Date && day > now.Date.AddDays(-Editable) ? Key(day) : null;

    /// <summary>Minutos en sesión de cada proyecto y día local.</summary>
    public static Dictionary<(string project, DateTime day), double> Time(IEnumerable<SessionRow> sessions)
    {
        var r = new Dictionary<(string, DateTime), double>();
        foreach (var s in sessions.Where(s => s.Project.Length > 0))
            foreach (var (from, to) in s.Parts)
                for (long t = from; t < to;)
                {
                    var day = DateTimeOffset.FromUnixTimeMilliseconds(t).LocalDateTime.Date;
                    long stop = Math.Min(to, new DateTimeOffset(day.AddDays(1)).ToUnixTimeMilliseconds());
                    if (stop <= t) stop = to;
                    r[(s.Project, day)] = r.GetValueOrDefault((s.Project, day)) + (stop - t) / 60_000d;
                    t = stop;
                }
        return r;
    }

    /// <summary>marks: los días anotados y su cantidad; 0 es hecho sin más, como los marcados antes de ponerle cantidad.</summary>
    public static Habits Build(Habit h, IReadOnlyDictionary<int, int> marks, Dictionary<(string project, DateTime day), double> time, DateTime now)
    {
        var today = now.Date;
        // Antes de crearlo no hay fallos, pero se puede marcar algún día anterior.
        var from = h.Created > 0 ? DateTimeOffset.FromUnixTimeMilliseconds(h.Created).LocalDateTime.Date : today;
        if (marks.Count > 0 && Date(marks.Keys.Min()) is var first && first < from) from = first;
        if (from > today) from = today; // el reloj de otro PC

        double Spent(DateTime d) => h.Project.Length == 0 ? 0 : time.GetValueOrDefault((h.Project, d));
        bool Auto(DateTime d) => h.Minutes > 0 && d >= from && Spent(d) >= h.Minutes;
        int Amount(DateTime d) => h.Amount > 0 && marks.TryGetValue(Key(d), out int n) ? n == 0 ? h.Amount : n : 0;
        double Part(DateTime d) => h.Amount > 0 ? Math.Min(1, (double)Amount(d) / h.Amount) : 0;
        bool Done(DateTime d) => d <= today && (h.Amount > 0 ? Amount(d) >= h.Amount : marks.ContainsKey(Key(d)) || Auto(d));
        bool On(DateTime d) => Habits.On(h, d);
        int Count(DateTime monday) => Enumerable.Range(0, 7).Count(i => Done(monday.AddDays(i)));

        var monday = Progress.Monday(today);
        int run = 0, week = Count(monday);
        if (h.Times > 0)
        {
            if (week >= h.Times) run++;
            for (var w = monday.AddDays(-7); w.AddDays(6) >= from && Count(w) >= h.Times; w = w.AddDays(-7)) run++;
        }
        else
            for (var d = today; d >= from; d = d.AddDays(-1))
                if (!On(d)) continue;
                else if (Done(d)) run++;
                else if (d != today) break;

        var start = today.AddDays(1 - Shown);
        var states = new HabitState[Shown];
        var counts = new int[Shown];
        var levels = new double[Shown];
        double level = .12;
        for (var d = from < start ? from : start; d <= today; d = d.AddDays(1))
        {
            var state = Auto(d) ? HabitState.Auto : Done(d) ? HabitState.Done : d >= from && d < today && On(d) ? HabitState.Missed : HabitState.Rest;
            if (state is HabitState.Done or HabitState.Auto) level += (1 - level) * (h.Days == Everyday ? .2 : .3);
            else if (state == HabitState.Missed) level *= Drop(Part(d));
            // La semana en que se creó no cuenta como fallo si ya había empezado.
            if (h.Times > 0 && d.DayOfWeek == DayOfWeek.Sunday && d < today && d.AddDays(-6) >= from && Count(d.AddDays(-6)) < h.Times)
                level *= Drop(Math.Min(1, Enumerable.Range(0, 7).Select(i => d.AddDays(-i)).Where(x => !Done(x)).Sum(Part) / h.Times));
            if (d < start) continue;
            int i = (d - start).Days;
            (states[i], counts[i], levels[i]) = (state, Amount(d), level);
        }

        // Fallar baja la ola; quedarse a medias, menos cuanto más cerca de la meta.
        static double Drop(double part) => .4 + .5 * part;

        bool done = Done(today);
        int left = h.Times - week, days = 7 - (today - monday).Days; // los que quedan, con hoy
        return new()
        {
            States = states,
            Counts = counts,
            Levels = levels,
            Run = run,
            Week = week,
            Due = h.Times > 0 ? left > 0 : On(today),
            Must = !done && (h.Times > 0 ? left > 0 && left >= days && from <= monday : On(today)),
            Today = (int)Spent(today),
            Made = Done,
        };
    }
}
