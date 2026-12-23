namespace Rastro;

/// <summary>Bloques de trabajo y descansos sobre una sesión. El trabajo se mide con el tiempo activo de la sesión,
/// así que pausar o ausentarse lo detiene; el descanso, con el reloj, y deja la sesión en pausa: no cuenta como trabajo.</summary>
public sealed class Pomodoro
{
    public const int Rounds = 4; // tras el último, el descanso es largo

    public const string Default = "25,5,15";

    long from; // trabajo: tiempo activo de la sesión al empezar; descanso: hora a la que empezó

    public bool On { get; private set; }
    public bool Break { get; private set; }
    /// <summary>Bloque actual, de 1 a Rounds. En el descanso, el que se acaba de completar.</summary>
    public int Round { get; private set; }

    public long Focus { get; private set; } = 25 * 60_000;
    public long Short { get; private set; } = 5 * 60_000;
    public long Long { get; private set; } = 15 * 60_000;

    /// <summary>Minutos de trabajo, descanso y descanso largo, separados por comas. null si no son válidos.</summary>
    public static int[]? Times(string? text)
    {
        var parts = (text ?? "").Split(',');
        if (parts.Length != 3) return null;
        var r = new int[3];
        for (int i = 0; i < 3; i++) if (!int.TryParse(parts[i], out r[i]) || r[i] < 1 || r[i] > (i == 0 ? 180 : 60)) return null;
        return r;
    }

    /// <summary>Cambia los tiempos, también los de la fase en curso. Si no son válidos, usa los de siempre.</summary>
    public void Use(string? times)
    {
        var t = Times(times) ?? Times(Default)!;
        (Focus, Short, Long) = (t[0] * 60_000L, t[1] * 60_000L, t[2] * 60_000L);
    }

    public long Length => !Break ? Focus : Round == Rounds ? Long : Short;
    public long Left(Session s, long now) => Math.Clamp(from + Length - (Break ? now : s.Elapsed(now)), 0, Length);

    public void Start(Session s, long now)
    {
        if (!s.Active) return;
        (On, Break, Round, from) = (true, false, 1, s.Elapsed(now));
    }

    /// <summary>Lo apaga. Si estaba en un descanso, la sesión sigue.</summary>
    public void Stop(Session s, long now)
    {
        if (On && Break) s.Resume(now);
        On = Break = false;
    }

    /// <summary>Cambia de fase cuando toca. Devuelve true si hay que avisar.</summary>
    public bool Tick(Session s, long now)
    {
        if (!On) return false;
        s.Tick(now);
        if (!s.Active) { On = Break = false; return false; }
        if (Break && s.State == SessionState.Running) { Work(s, now); return false; } // el usuario se saltó el descanso
        if (Left(s, now) > 0) return false;
        if (Break)
        {
            s.Resume(now);
            Work(s, now);
        }
        else
        {
            s.Pause(now);
            (Break, from) = (true, now);
        }
        return true;
    }

    /// <summary>Qué decir al cambiar de fase.</summary>
    public (string title, string text) Notice(long now)
    {
        if (!Break) return ("Terminó el descanso", $"Empieza el bloque {Round} de {Rounds}: {Focus / 60_000} min.");
        string until = DateTimeOffset.FromUnixTimeMilliseconds(now + Length).LocalDateTime.ToString("H:mm");
        return (Round == Rounds ? "Hora del descanso largo" : "Hora de descansar", $"Completaste el bloque {Round} de {Rounds}. Descansa {Length / 60_000} min, hasta las {until}.");
    }

    void Work(Session s, long now) => (Break, Round, from) = (false, Round % Rounds + 1, s.Elapsed(now));
}
