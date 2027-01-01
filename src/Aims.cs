using System.Globalization;

namespace Rastro;

/// <summary>Una meta. From y To: aaaammdd; To es 0 si no tiene fecha. If y Then: el plan para cuando algo la frene.
/// Reviewed: el último día en que se revisó, y Why qué la frenó. Seen: cuántas submetas cumplidas ya se celebraron.</summary>
public sealed record Aim(long Id, string Name, string Know, int From, int To, string If, string Then, long Created = 0, AimState State = AimState.Active, int Reviewed = 0, int Why = 0, int Seen = 0);

/// <summary>Una submeta. Target: en centésimas si es un número, en céntimos si son ganancias, y si no horas, tareas o semanas. Base: de dónde parte un número.
/// Ref: la unidad, o el proyecto de las horas y las tareas. Value: solo lo anotado a mano.</summary>
public sealed record AimStep(long Id, long Aim, int Pos, string Name, AimKind Kind, long Target = 0, long Base = 0, string Ref = "", long Habit = 0, int Months = 0, int To = 0, long Value = 0);

public enum AimState { Active, Later, Done }
public enum AimKind { Hand, Number, Hours, Tasks, Habit, Money }

/// <summary>Cómo va una submeta. Value: en la medida de su tipo; las horas, en minutos. Week: lo de esta semana, o en ganancias lo de este mes.</summary>
public readonly record struct AimProgress(long Value, bool Done, long Week);

/// <summary>Lo que ya se anota en otra parte y hace avanzar las metas.</summary>
public sealed record AimFacts(Dictionary<(string project, DateTime day), double> Time, List<(DateTime day, string project)> Tasks, Dictionary<long, (Habit habit, Func<DateTime, bool> done)> Habits, Dictionary<int, long> Money, DateTime Now);

/// <summary>Reglas de las metas: qué se acepta, cuánto se lleva de cada submeta y cuándo toca revisarlas.</summary>
public static class Aims
{
    public const int MaxActive = 6, MaxSteps = 8, MaxName = 60, MaxText = 120, MaxUnit = 16;
    public const long MaxNumber = 100_000_000_000; // en centésimas

    static bool Int(string s, long min, long max, out long v) => long.TryParse(s, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out v) && v >= min && v <= max;
    static bool Day(string s, out int day)
    {
        day = 0;
        if (s == "0") return true;
        if (!DateTime.TryParseExact(s, "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) || d.Year is < 1970 or > 2999) return false;
        day = Habits.Key(d);
        return true;
    }

    /// <summary>Lee la meta como la envía la ventana: nombre, cómo se sabrá, inicio, fin, si y entonces, uno por línea, y luego una línea por submeta con
    /// id, nombre, tipo, meta, base, unidad o proyecto, hábito, meses y fecha, separados por tabuladores. null si algo no vale.</summary>
    public static (Aim aim, List<AimStep> steps)? Read(string text)
    {
        if (text.Length > 4000 || text.Split('\n') is not [var name, var know, var a, var b, var when, var then, .. var rows] || rows.Length is 0 or > MaxSteps) return null;
        (name, know, when, then) = (Store.OneLine(name, MaxName), Store.OneLine(know, MaxText), Store.OneLine(when, MaxText), Store.OneLine(then, MaxText));
        if (name.Length == 0 || know.Length == 0 || when.Length == 0 != (then.Length == 0)) return null;
        if (!Day(a, out int from) || from == 0 || !Day(b, out int to) || to != 0 && to < from) return null;
        var steps = new List<AimStep>();
        foreach (string row in rows)
        {
            if (row.Split('\t') is not [var id, var title, var k, var target, var start, var of, var habit, var months, var until]) return null;
            title = Store.OneLine(title, MaxName);
            if (title.Length == 0 || !Int(id, 0, long.MaxValue, out long i) || !Int(k, 0, 5, out long kind) || !Day(until, out int due) || due != 0 && due < from) return null;
            var type = (AimKind)kind;
            bool number = type == AimKind.Number;
            if (!Int(target, number ? -MaxNumber : 0, number ? MaxNumber : Money.Max, out long t) || !Int(start, -MaxNumber, MaxNumber, out long s) || !Int(habit, 0, long.MaxValue, out long h) || !Int(months, 0, 24, out long m)) return null;
            of = Store.OneLine(of, number ? MaxUnit : Habits.MaxProject);
            bool fits = type switch
            {
                AimKind.Hand => t == 0,
                AimKind.Number => t != s,
                AimKind.Hours or AimKind.Tasks => t is >= 1 and <= 10_000 && of.Length > 0,
                AimKind.Habit => t is >= 1 and <= 520 && h > 0,
                _ => t > 0 && m > 0,
            };
            if (!fits || !number && s != 0 || type != AimKind.Habit && h != 0 || type != AimKind.Money && m != 0 || type is AimKind.Hand or AimKind.Habit or AimKind.Money && of.Length > 0) return null;
            steps.Add(new(i, 0, steps.Count, title, type, t, s, of, h, (int)m, due, s));
        }
        if (steps.Where(s => s.Id != 0).GroupBy(s => s.Id).Any(g => g.Count() > 1)) return null;
        return (new(0, name, know, from, to, when, then), steps);
    }

    /// <summary>Lee "submeta|1250", en centésimas, o "submeta|+50" para sumarlo a lo que hubiera.</summary>
    public static (long id, long value, bool add)? ReadValue(string text)
    {
        if (text.Split('|') is not [var a, var b] || !Int(a, 1, long.MaxValue, out long id)) return null;
        bool add = b.StartsWith('+');
        return Int(add ? b[1..] : b, -MaxNumber, MaxNumber, out long v) ? (id, v, add) : null;
    }

    public static AimProgress Build(AimStep s, int fromDay, AimFacts f)
    {
        var today = f.Now.Date;
        var from = fromDay > 0 ? Habits.Date(fromDay) : today;
        var monday = Progress.Monday(today);
        switch (s.Kind)
        {
            case AimKind.Hand: return new(s.Value, s.Value != 0, 0);
            case AimKind.Number: return new(s.Value, s.Target > s.Base ? s.Value >= s.Target : s.Value <= s.Target, 0);
            case AimKind.Hours:
                double all = 0, week = 0;
                foreach (var ((project, day), m) in f.Time)
                    if (project == s.Ref && day >= from) { all += m; if (day >= monday) week += m; }
                return new((long)all, (long)all >= s.Target * 60, (long)week);
            case AimKind.Tasks:
                var mine = f.Tasks.Where(t => t.project == s.Ref && t.day >= from).ToList();
                return new(mine.Count, mine.Count >= s.Target, mine.Count(t => t.day >= monday));
            case AimKind.Habit:
                if (!f.Habits.TryGetValue(s.Habit, out var h)) return new(0, false, 0);
                int need = Habits.PerWeek(h.habit), weeks = 0;
                int Count(DateTime w) => Enumerable.Range(0, 7).Select(i => w.AddDays(i)).Count(d => d >= from && d <= today && (h.habit.Times > 0 || Habits.On(h.habit, d)) && h.done(d));
                for (var w = Progress.Monday(from); w <= monday; w = w.AddDays(7)) if (Count(w) >= need) weeks++;
                return new(weeks, weeks >= s.Target, Count(monday));
            default:
                long Month(DateTime m) => f.Money.Where(x => x.Key / 100 == m.Year * 100 + m.Month).Sum(x => x.Value);
                var now = new DateTime(today.Year, today.Month, 1);
                int run = 0, best = 0;
                for (var m = new DateTime(from.Year, from.Month, 1); m <= now; m = m.AddMonths(1))
                {
                    if (Month(m) >= s.Target) best = Math.Max(best, ++run);
                    else if (m != now) run = 0; // el mes en curso aún puede llegar
                }
                long earned = from > today ? 0 : Month(now);
                bool done = best >= s.Months;
                return new(s.Months > 1 ? done ? s.Months : run : done ? s.Target : Math.Max(0, earned), done, earned);
        }
    }

    public static DateTime Sunday(DateTime now) => now.Date.AddDays(-(int)now.DayOfWeek);

    /// <summary>Toca revisarla desde cada domingo hasta que se haga. La semana en que se creó no cuenta.</summary>
    public static bool ReviewDue(Aim a, DateTime now)
    {
        int sunday = Habits.Key(Sunday(now));
        return a.State == AimState.Active && a.Reviewed < sunday && a.From < sunday && Habits.Key(DateTimeOffset.FromUnixTimeMilliseconds(a.Created).LocalDateTime) < sunday;
    }

    /// <summary>Si toca avisar: los domingos, una vez, a la misma hora que el aviso del día. last: el último domingo avisado.</summary>
    public static bool NoticeDue(string? hour, string? last, DateTime now, bool busy) =>
        !busy && now.DayOfWeek == DayOfWeek.Sunday && int.TryParse(hour ?? Recap.Default, out int h) && now.Hour >= h && last != Recap.Key(now);
}
