namespace Rastro;

public enum SessionState { Ended = 0, Running = 1, Paused = 2, Away = 3 }

public interface ISessionSink
{
    long Begin(string project, long start);
    void SetProject(long id, string project);
    void SetState(long id, SessionState state);
    long OpenPart(long session, long start);
    void EndPart(long part, long end);
    void DeletePart(long part);
    void Discard(long session);
}

/// <summary>Sesión de trabajo que el usuario inicia y termina. El tiempo activo es la suma de sus partes:
/// pausar o ausentarse cierra una parte y volver abre otra. Como Tracker, recibe la hora por parámetro.</summary>
public sealed class Session(ISessionSink sink)
{
    const long Gap = 90_000, MaxAway = 60 * 60_000;
    public const long Minimum = 60_000;

    long part, partStart, done, last, awayAt;

    public long Id { get; private set; }
    public SessionState State { get; private set; }
    public string Project { get; private set; } = "";
    public long Started { get; private set; }
    public bool Active => State != SessionState.Ended;

    public long Elapsed(long now) => done + (part != 0 ? Math.Max(0, now - partStart) : 0);

    public void Start(string project, long now)
    {
        if (Active) return;
        Project = project;
        Started = last = now;
        done = 0;
        Id = sink.Begin(project, now);
        Open(now);
    }

    /// <summary>Sigue una sesión que se cortó. El hueco no cuenta: empieza una parte nueva.</summary>
    public void Continue(SessionRow cut, long now)
    {
        if (Active) return;
        (Id, Project, Started, last) = (cut.Id, cut.Project, cut.Start, now);
        done = cut.Parts.Sum(p => p.end - p.start);
        Open(now);
    }

    public void SetProject(string project)
    {
        if (!Active) return;
        Project = project;
        sink.SetProject(Id, project);
    }

    public void Pause(long now)
    {
        Tick(now);
        if (State is not (SessionState.Running or SessionState.Away)) return;
        Close(now);
        Set(SessionState.Paused);
    }

    public void Resume(long now)
    {
        if (State is SessionState.Paused or SessionState.Away) Open(now);
    }

    /// <summary>El usuario dejó de estar desde ese instante.</summary>
    public void Away(long since)
    {
        if (State != SessionState.Running) return;
        awayAt = Math.Max(since, partStart);
        Close(awayAt);
        Set(SessionState.Away);
    }

    /// <summary>El usuario está presente.</summary>
    public void Back(long now)
    {
        Tick(now);
        if (State == SessionState.Away) Open(now);
    }

    public void Tick(long now)
    {
        if (State == SessionState.Away && now - awayAt > MaxAway) Stop(now);
        if (State != SessionState.Running) return;
        // Proceso congelado o cambio de hora: ese hueco no es trabajo.
        if (now - last > Gap || now < last - 2000)
        {
            long at = last;
            Close(at);
            if (now - at > MaxAway) { Stop(now); return; }
            Open(now);
        }
        last = Math.Max(last, now);
    }

    public void Checkpoint(long now)
    {
        Tick(now);
        if (part != 0) sink.EndPart(part, Math.Max(now, partStart));
    }

    /// <summary>Termina la sesión. Devuelve false si duró menos de un minuto y se descartó.</summary>
    public bool Stop(long now)
    {
        if (!Active) return false;
        Close(Math.Max(partStart, now - last > Gap ? last : now));
        bool keep = done >= Minimum;
        if (keep) Set(SessionState.Ended);
        else { sink.Discard(Id); State = SessionState.Ended; }
        Id = 0;
        return keep;
    }

    void Open(long now)
    {
        partStart = last = now;
        part = sink.OpenPart(Id, now);
        Set(SessionState.Running);
    }

    void Close(long at)
    {
        if (part == 0) return;
        if (at > partStart) { sink.EndPart(part, at); done += at - partStart; }
        else sink.DeletePart(part);
        part = 0;
    }

    void Set(SessionState s)
    {
        State = s;
        sink.SetState(Id, s);
    }
}
