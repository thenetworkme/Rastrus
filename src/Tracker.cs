namespace Rastro;

public sealed record AppId(string Key, string Name, string Path = "");

public interface ISink
{
    long Open(AppId app, string title, long start);
    void SetEnd(long id, long end);
    void Delete(long id);
}

[Flags]
public enum Hold { None = 0, Locked = 1, Asleep = 2, Paused = 4 }

/// <summary>Decide cuándo empieza y termina cada tramo. No toca Windows ni el reloj: todo llega
/// como parámetro, en milisegundos Unix UTC.</summary>
public sealed class Tracker(ISink sink, long idleMs = 180_000)
{
    const long MinSegment = 1000, TitleSettle = 1900, Gap = 90_000;

    AppId? app;
    string title = "";
    long id, start, last, presence, idleFrom, pendingAt;
    string? pending;
    bool idle;
    Hold hold;

    public bool TitlePending => pending != null;
    public bool Idle => idle;
    public long IdleFrom => idleFrom;
    public Hold Holding => hold;

    /// <summary>Ventana al frente según Windows. newApp == null: nada que registrar.</summary>
    public void Focus(AppId? newApp, string newTitle, long now, long lastInput)
    {
        now = Advance(now);
        Presence(now, lastInput, false);
        if (newApp?.Key == app?.Key)
        {
            TitleSeen(newTitle, now);
            return;
        }
        CloseAt(now);
        app = newApp;
        title = newTitle;
        pending = null;
        OpenAt(now);
    }

    public void Tick(long now, long lastInput, bool displayRequired)
    {
        now = Advance(now);
        Presence(now, lastInput, displayRequired);
    }

    public void SetHold(Hold flag, bool on, long now)
    {
        now = Advance(now);
        var before = hold;
        hold = on ? hold | flag : hold & ~flag;
        if (before == Hold.None && hold != Hold.None) CloseAt(now);
        else if (before != Hold.None && hold == Hold.None)
        {
            idle = false;
            presence = now;
            OpenAt(now);
        }
    }

    /// <summary>Guarda el tramo en curso sin cerrarlo.</summary>
    public void Checkpoint(long now)
    {
        now = Advance(now);
        if (id != 0) sink.SetEnd(id, now);
    }

    public void Stop(long now) => CloseAt(Advance(now));

    // Un título cuenta cuando se ve igual dos veces separadas; así los animados no generan tramos.
    void TitleSeen(string seen, long now)
    {
        if (seen == title) pending = null;
        else if (seen != pending) { pending = seen; pendingAt = now; }
        else if (now - pendingAt >= TitleSettle)
        {
            long at = Math.Max(pendingAt, start);
            bool open = id != 0;
            CloseAt(at);
            title = seen;
            pending = null;
            if (open) OpenAt(at);
        }
    }

    // Si el proceso estuvo congelado (suspensión sin aviso) o cambió el reloj, ese hueco no es uso.
    long Advance(long now)
    {
        if (last != 0 && now < last && last - now <= 2000) now = last;
        if (last != 0 && (now < last || now - last > Gap))
        {
            CloseAt(last);
            pending = null;
            presence = now;
            idleFrom = Math.Min(idleFrom, now);
            OpenAt(now);
        }
        last = now;
        return now;
    }

    void Presence(long now, long lastInput, bool displayRequired)
    {
        if (presence == 0) presence = now;
        presence = Math.Max(presence, Math.Min(lastInput, now));
        if (displayRequired && !idle) presence = now;
        if (idle)
        {
            // Margen de 1 s: la hora de la última entrada se deduce y varía unos milisegundos.
            if (lastInput <= idleFrom + 1000) return;
            idle = false;
            OpenAt(Math.Min(lastInput, now));
        }
        else if (hold == Hold.None && now - presence >= idleMs)
        {
            CloseAt(presence);
            idle = true;
            idleFrom = presence;
        }
    }

    void OpenAt(long t)
    {
        if (app == null || idle || hold != Hold.None) return;
        start = t;
        id = sink.Open(app, title, t);
    }

    void CloseAt(long t)
    {
        if (id == 0) return;
        if (t - start < MinSegment) sink.Delete(id);
        else sink.SetEnd(id, t);
        id = 0;
    }
}
