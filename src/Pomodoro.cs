namespace Rastro;

/// <summary>Bloques de trabajo y descansos sobre una sesión. El trabajo se mide con el tiempo activo de la sesión,
/// así que pausar o ausentarse lo detiene; el descanso, con el reloj, y deja la sesión en pausa: no cuenta como trabajo.</summary>
public sealed class Pomodoro
{
    public const long Focus = 25 * 60_000, Short = 5 * 60_000, Long = 15 * 60_000;
    public const int Rounds = 4; // tras el último, el descanso es largo

    long from; // trabajo: tiempo activo de la sesión al empezar; descanso: hora a la que empezó

    public bool On { get; private set; }
    public bool Break { get; private set; }
    /// <summary>Bloque actual, de 1 a Rounds. En el descanso, el que se acaba de completar.</summary>
    public int Round { get; private set; }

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

    void Work(Session s, long now) => (Break, Round, from) = (false, Round % Rounds + 1, s.Elapsed(now));
}
