namespace Rastro;

/// <summary>Done: cuándo se completó, o 0.</summary>
public sealed record TaskRow(long Id, string Text, long Done, string Project);

/// <summary>Publicación del feed. Session: la sesión que acompaña, o 0 si es libre. Parent: la publicación que comenta, o 0.</summary>
/// <summary>Image: la primera foto. Album: todas, separadas por comas, solo si hay más de una.</summary>
public sealed record PostRow(long Id, long Session, long Parent, long At, string Text, string Image, bool Liked, bool Hidden, string Album = "")
{
    /// <summary>Una versión anterior de Rastro, que solo conoce Image, pudo cambiarla sin tocar Album.</summary>
    public string[] Photos => Album.Length == 0 ? Image.Length == 0 ? [] : [Image]
        : Album.Split(',') is var all && (Image.Length == 0 || all.Contains(Image)) ? all : [Image, .. all];
}

public sealed record SessionRow(long Id, string Project, long Start, SessionState State, List<(long start, long end)> Parts);

public sealed unsafe partial class Store : ISink, ISessionSink, IDisposable
{
    const int Row = 100, Done = 101;
    nint db;
    readonly Dictionary<string, long> apps = [];

    public Store(string file)
    {
        nint h;
        int rc = Native.sqlite3_open_v2(file, &h, 6 /* leer, escribir, crear */, 0);
        db = h;
        if (rc != 0) throw Error("abrir");
        Native.sqlite3_busy_timeout(db, 3000);
        Run("PRAGMA journal_mode=WAL");
        Run("PRAGMA synchronous=FULL");
        Run("PRAGMA cache_size=-256");
        Run("CREATE TABLE IF NOT EXISTS app(id INTEGER PRIMARY KEY, key TEXT NOT NULL UNIQUE, name TEXT NOT NULL)");
        Run("CREATE TABLE IF NOT EXISTS title(id INTEGER PRIMARY KEY, text TEXT NOT NULL UNIQUE)");
        Run("CREATE TABLE IF NOT EXISTS segment(id INTEGER PRIMARY KEY, app_id INTEGER NOT NULL, title_id INTEGER NOT NULL, start_utc INTEGER NOT NULL, end_utc INTEGER NOT NULL)");
        Run("CREATE INDEX IF NOT EXISTS segment_end ON segment(end_utc)");
        Run("CREATE TABLE IF NOT EXISTS open_minutes(day INTEGER NOT NULL, app_id INTEGER NOT NULL, minutes INTEGER NOT NULL, PRIMARY KEY(day, app_id)) WITHOUT ROWID");
        Run("CREATE TABLE IF NOT EXISTS session(id INTEGER PRIMARY KEY, project TEXT NOT NULL, start_utc INTEGER NOT NULL, state INTEGER NOT NULL)");
        Run("CREATE TABLE IF NOT EXISTS part(id INTEGER PRIMARY KEY, session_id INTEGER NOT NULL, start_utc INTEGER NOT NULL, end_utc INTEGER NOT NULL)");
        Run("CREATE INDEX IF NOT EXISTS part_session ON part(session_id)");
        Run("CREATE TABLE IF NOT EXISTS task(id INTEGER PRIMARY KEY, text TEXT NOT NULL, done_utc INTEGER NOT NULL DEFAULT 0, session_id INTEGER NOT NULL DEFAULT 0)");
        Run("CREATE TABLE IF NOT EXISTS project(id INTEGER PRIMARY KEY, name TEXT NOT NULL UNIQUE, created_utc INTEGER NOT NULL)");
        Run("CREATE TABLE IF NOT EXISTS token(id INTEGER PRIMARY KEY, day INTEGER NOT NULL, model TEXT NOT NULL, folder TEXT NOT NULL, fresh INTEGER NOT NULL, output INTEGER NOT NULL, cached INTEGER NOT NULL)");
        Run("CREATE TABLE IF NOT EXISTS token_file(path TEXT PRIMARY KEY, offset INTEGER NOT NULL) WITHOUT ROWID");
        Run("CREATE TABLE IF NOT EXISTS setting(key TEXT PRIMARY KEY, value TEXT NOT NULL) WITHOUT ROWID");
        Run("CREATE TABLE IF NOT EXISTS post(id INTEGER PRIMARY KEY, session_id INTEGER NOT NULL DEFAULT 0, parent INTEGER NOT NULL DEFAULT 0, at_utc INTEGER NOT NULL, text TEXT NOT NULL DEFAULT '', image TEXT NOT NULL DEFAULT '', liked INTEGER NOT NULL DEFAULT 0, hidden INTEGER NOT NULL DEFAULT 0)");
        Column("post", "album", "TEXT NOT NULL DEFAULT ''");
        Run("CREATE TABLE IF NOT EXISTS cloud(kind TEXT NOT NULL, uid TEXT NOT NULL, id INTEGER NOT NULL, hash TEXT NOT NULL, PRIMARY KEY(kind,uid)) WITHOUT ROWID"); // ver CloudStore.cs
        Run("CREATE TABLE IF NOT EXISTS work_commit(hash TEXT PRIMARY KEY, repo TEXT NOT NULL, at_utc INTEGER NOT NULL, subject TEXT NOT NULL, added INTEGER NOT NULL, removed INTEGER NOT NULL) WITHOUT ROWID"); // no se sincroniza
        Run("CREATE TABLE IF NOT EXISTS money(id INTEGER PRIMARY KEY, day INTEGER NOT NULL, cents INTEGER NOT NULL, source TEXT NOT NULL, note TEXT NOT NULL DEFAULT '', created_utc INTEGER NOT NULL)");
        Run("CREATE TABLE IF NOT EXISTS habit(id INTEGER PRIMARY KEY, name TEXT NOT NULL, times INTEGER NOT NULL, days INTEGER NOT NULL, project TEXT NOT NULL, minutes INTEGER NOT NULL, created_utc INTEGER NOT NULL, archived INTEGER NOT NULL DEFAULT 0)");
        Run("CREATE TABLE IF NOT EXISTS habit_day(id INTEGER PRIMARY KEY, habit_id INTEGER NOT NULL, day INTEGER NOT NULL, UNIQUE(habit_id, day))");
        Run("CREATE TABLE IF NOT EXISTS aim(id INTEGER PRIMARY KEY, name TEXT NOT NULL, know TEXT NOT NULL, from_day INTEGER NOT NULL, to_day INTEGER NOT NULL, plan_if TEXT NOT NULL, plan_then TEXT NOT NULL, created_utc INTEGER NOT NULL, state INTEGER NOT NULL DEFAULT 0, reviewed INTEGER NOT NULL DEFAULT 0, why INTEGER NOT NULL DEFAULT 0, seen INTEGER NOT NULL DEFAULT 0)"); // ver Aims.cs
        Run("CREATE TABLE IF NOT EXISTS aim_step(id INTEGER PRIMARY KEY, aim_id INTEGER NOT NULL, pos INTEGER NOT NULL, name TEXT NOT NULL, kind INTEGER NOT NULL, target INTEGER NOT NULL, base INTEGER NOT NULL, ref TEXT NOT NULL, habit_id INTEGER NOT NULL, months INTEGER NOT NULL, to_day INTEGER NOT NULL, value INTEGER NOT NULL)");
        Column("habit", "amount", "INTEGER NOT NULL DEFAULT 0");
        Column("habit", "unit", "TEXT NOT NULL DEFAULT ''");
        Column("habit_day", "count", "INTEGER NOT NULL DEFAULT 0"); // 0: hecho sin más
        Column("app", "path", "TEXT NOT NULL DEFAULT ''");
        Column("app", "kind", "INTEGER NOT NULL DEFAULT -1"); // -1: sin elegir
        Column("token", "tool", "INTEGER NOT NULL DEFAULT 0"); // los de antes son de Claude Code
        Column("task", "project", "TEXT NOT NULL DEFAULT ''");
        Column("project", "goal", "INTEGER NOT NULL DEFAULT 0"); // horas por semana
    }

    /// <summary>Añade una columna a una base creada por una versión anterior.</summary>
    void Column(string table, string name, string type)
    {
        long found = 0;
        Query($"SELECT count(*) FROM pragma_table_info('{table}') WHERE name='{name}'", s => found = Int(s, 0));
        if (found == 0) Run($"ALTER TABLE {table} ADD COLUMN {name} {type}");
    }

    public long Open(AppId app, string title, long start)
    {
        Run("INSERT INTO segment(app_id,title_id,start_utc,end_utc) VALUES(?,?,?,?)", AppRow(app), TitleRow(title), start, start);
        return Native.sqlite3_last_insert_rowid(db);
    }

    public void SetEnd(long id, long end) => Run("UPDATE segment SET end_utc=? WHERE id=?", end, id);
    public void Delete(long id) => Run("DELETE FROM segment WHERE id=?", id);

    public void AddOpenMinute(int day, IEnumerable<AppId> open)
    {
        Run("BEGIN");
        try
        {
            foreach (var a in open)
                Run("INSERT INTO open_minutes VALUES(?,?,1) ON CONFLICT(day,app_id) DO UPDATE SET minutes=minutes+1", day, AppRow(a));
            Run("COMMIT");
        }
        catch
        {
            apps.Clear(); // el ROLLBACK puede deshacer apps recién creadas
            Run("ROLLBACK");
            throw;
        }
    }

    public List<(long id, string key, string name)> Apps()
    {
        var r = new List<(long, string, string)>();
        Query("SELECT id,key,name FROM app", s => r.Add((Int(s, 0), Text(s, 1), Text(s, 2))));
        return r;
    }

    public List<(long app, string title, long start, long end)> Segments(long from)
    {
        var r = new List<(long, string, long, long)>();
        Query("SELECT s.app_id,t.text,s.start_utc,s.end_utc FROM segment s JOIN title t ON t.id=s.title_id WHERE s.end_utc>? AND s.end_utc>s.start_utc ORDER BY s.start_utc",
            s => r.Add((Int(s, 0), Text(s, 1), Int(s, 2), Int(s, 3))), from);
        return r;
    }

    public long? FirstStart()
    {
        long? r = null;
        Query("SELECT start_utc FROM segment ORDER BY start_utc LIMIT 1", s => r = Int(s, 0));
        return r;
    }

    public List<(int day, long app, long minutes)> OpenMinutes(int fromDay)
    {
        var r = new List<(int, long, long)>();
        Query("SELECT day,app_id,minutes FROM open_minutes WHERE day>=?", s => r.Add(((int)Int(s, 0), Int(s, 1), Int(s, 2))), fromDay);
        return r;
    }

    public void EachSegment(long from, Action<long, long, long> row) =>
        Query("SELECT app_id,start_utc,end_utc FROM segment WHERE end_utc>? AND end_utc>start_utc ORDER BY start_utc", s => row(Int(s, 0), Int(s, 1), Int(s, 2)), from);

    public string AppPath(long id)
    {
        string p = "";
        Query("SELECT path FROM app WHERE id=?", s => p = Text(s, 0), id);
        return p;
    }

    public long IdOf(AppId a) => AppRow(a);

    /// <summary>Tipo de cada app: el elegido por el usuario o, si no eligió, el que le toca por defecto.</summary>
    public Dictionary<long, AppKind> Kinds()
    {
        var r = new Dictionary<long, AppKind>();
        Query("SELECT id,key,kind FROM app", s => r[Int(s, 0)] = Int(s, 2) is >= 0 and var k ? (AppKind)k : Kind.Default(Text(s, 1)));
        return r;
    }

    public void SetKind(long app, AppKind kind) => Run("UPDATE app SET kind=? WHERE id=?", (long)kind, app);

    // --- Sesiones ---

    public long Begin(string project, long start)
    {
        Run("INSERT INTO session(project,start_utc,state) VALUES(?,?,1)", project, start);
        return Native.sqlite3_last_insert_rowid(db);
    }

    public void SetProject(long id, string project) => Run("UPDATE session SET project=? WHERE id=?", project, id);
    public void SetState(long id, SessionState state) => Run("UPDATE session SET state=? WHERE id=?", (long)state, id);

    public long OpenPart(long session, long start)
    {
        Run("INSERT INTO part(session_id,start_utc,end_utc) VALUES(?,?,?)", session, start, start);
        return Native.sqlite3_last_insert_rowid(db);
    }

    public void EndPart(long part, long end) => Run("UPDATE part SET end_utc=? WHERE id=?", end, part);
    public void DeletePart(long part) => Run("DELETE FROM part WHERE id=?", part);

    public void Discard(long session)
    {
        Run("UPDATE task SET session_id=0 WHERE session_id=?", session); // SQLite puede reutilizar el número de sesión
        Run("DELETE FROM part WHERE session_id=?", session);
        Run("DELETE FROM session WHERE id=?", session);
    }

    /// <summary>Sesiones que quedaron abiertas porque el proceso murió o la PC se apagó. Las de menos de un minuto se descartan, como al terminarlas.</summary>
    public void CloseSessions()
    {
        long cut = 0;
        Query("SELECT id FROM session WHERE state<>0 ORDER BY id DESC LIMIT 1", s => cut = Int(s, 0));
        if (cut != 0) Set("cut", cut.ToString());
        var brief = new List<long>();
        Query("SELECT id FROM session WHERE state<>0 AND (SELECT IFNULL(SUM(end_utc-start_utc),0) FROM part WHERE session_id=session.id)<?", s => brief.Add(Int(s, 0)), Session.Minimum);
        foreach (long id in brief) Discard(id);
        Run("UPDATE session SET state=0 WHERE state<>0");
    }

    const long CutOffer = 12 * 60 * 60_000;

    /// <summary>La última sesión, si se cortó sin que el usuario la terminara y hace menos de 12 h: se ofrece seguirla.</summary>
    public SessionRow? Cut(long now)
    {
        if (!long.TryParse(Get("cut"), out long id)) return null;
        var s = Sessions(now - CutOffer).Find(s => s.Id == id && s.State == SessionState.Ended);
        if (s == null) return null;
        // Sessions omite las partes anteriores al límite; aquí hacen falta todas.
        return Sessions(0).Find(x => x.Id == id);
    }

    public List<SessionRow> Sessions(long from)
    {
        var r = new List<SessionRow>();
        Query("SELECT s.id,s.project,s.start_utc,s.state,p.start_utc,p.end_utc FROM session s JOIN part p ON p.session_id=s.id WHERE p.end_utc>=? ORDER BY s.start_utc,s.id,p.start_utc", s =>
        {
            if (r.Count == 0 || r[^1].Id != Int(s, 0)) r.Add(new(Int(s, 0), Text(s, 1), Int(s, 2), (SessionState)Int(s, 3), []));
            r[^1].Parts.Add((Int(s, 4), Int(s, 5)));
        }, from);
        return r;
    }

    // --- Proyectos ---
    // Cada sesión guarda el nombre: quitar un proyecto de la lista no toca sus horas, y volver a crearlo las recupera.

    public List<(long id, string name)> Projects()
    {
        var r = new List<(long, string)>();
        Query("SELECT id,name FROM project ORDER BY id", s => r.Add((Int(s, 0), Text(s, 1))));
        return r;
    }

    /// <summary>Los usados o creados más recientemente, en el orden en que se crearon.</summary>
    public string[] RecentProjects(int max)
    {
        var r = new List<string>();
        Query("""
            SELECT name FROM (SELECT p.id,p.name FROM project p LEFT JOIN session s ON s.project=p.name
            GROUP BY p.id ORDER BY MAX(p.created_utc,IFNULL(MAX(s.start_utc),0)) DESC LIMIT ?) ORDER BY id
            """, s => r.Add(Text(s, 0)), max);
        return [.. r];
    }

    /// <summary>Crea el proyecto si no existe. Devuelve su nombre tal como está guardado y si es nuevo en la lista.</summary>
    public (string name, bool added) AddProject(string name, long now)
    {
        foreach (var p in Projects()) if (Same(p.name, name)) return (p.name, false);
        name = UsedProjects().Find(p => Same(p, name)) ?? name; // recupera sus horas aunque cambien las mayúsculas
        Run("INSERT INTO project(name,created_utc) VALUES(?,?)", name, now);
        return (name, true);
    }

    /// <summary>También cambia sus sesiones, tareas, hábitos y submetas. Devuelve el nombre anterior, o null si el nuevo ya lo usa otro o no existe el proyecto.</summary>
    public string? RenameProject(long id, string name)
    {
        string? old = Projects().Where(p => p.id == id).Select(p => p.name).FirstOrDefault();
        if (old == null || Projects().Select(p => p.name).Concat(UsedProjects()).Any(p => p != old && Same(p, name))) return null;
        Run("BEGIN");
        try
        {
            Run("UPDATE project SET name=? WHERE id=?", name, id);
            Run("UPDATE session SET project=? WHERE project=?", name, old);
            Run("UPDATE task SET project=? WHERE project=?", name, old);
            Run("UPDATE habit SET project=? WHERE project=?", name, old);
            Run($"UPDATE aim_step SET ref=? WHERE ref=? AND kind IN ({(int)AimKind.Hours},{(int)AimKind.Tasks})", name, old);
            Run("COMMIT");
        }
        catch { Run("ROLLBACK"); throw; }
        return old;
    }

    public void RemoveProject(long id) => Run("DELETE FROM project WHERE id=?", id);

    /// <summary>Meta de horas por semana de cada proyecto; 0 si no tiene.</summary>
    public Dictionary<long, int> Goals()
    {
        var r = new Dictionary<long, int>();
        Query("SELECT id,goal FROM project", s => r[Int(s, 0)] = (int)Int(s, 1));
        return r;
    }

    public void SetGoal(long id, int hours) => Run("UPDATE project SET goal=? WHERE id=?", hours, id);

    List<string> UsedProjects()
    {
        var r = new List<string>();
        Query("SELECT project FROM session WHERE project<>'' UNION SELECT project FROM task WHERE project<>''", s => r.Add(Text(s, 0)));
        return r;
    }

    static bool Same(string a, string b) => a.Equals(b, StringComparison.OrdinalIgnoreCase);

    // --- Tokens de Claude Code y Codex ---

    public Dictionary<string, long> TokenFiles()
    {
        var r = new Dictionary<string, long>();
        Query("SELECT path,offset FROM token_file", s => r[Text(s, 0)] = Int(s, 1));
        return r;
    }

    /// <summary>Un mensaje puede venir varias veces, en el mismo archivo o en otro; cuenta una y con sus cifras finales.</summary>
    public void AddTokens(string file, long offset, List<TokenRow> rows)
    {
        Run("BEGIN IMMEDIATE");
        try
        {
            foreach (var t in rows)
                Run("INSERT INTO token(id,day,model,folder,fresh,output,cached,tool) VALUES(?,?,?,?,?,?,?,?) ON CONFLICT(id) DO UPDATE SET fresh=MAX(fresh,excluded.fresh),output=MAX(output,excluded.output),cached=MAX(cached,excluded.cached)",
                    t.Id, t.Day, t.Model, t.Folder, t.Fresh, t.Output, t.Cached, (int)t.Tool);
            Run("INSERT INTO token_file VALUES(?,?) ON CONFLICT(path) DO UPDATE SET offset=excluded.offset", file, offset);
            Run("COMMIT");
        }
        catch { Run("ROLLBACK"); throw; }
    }

    /// <summary>Totales por día, programa, modelo y carpeta.</summary>
    public List<TokenRow> Tokens(int fromDay)
    {
        var r = new List<TokenRow>();
        Query("SELECT day,model,folder,SUM(fresh),SUM(output),SUM(cached),tool FROM token WHERE day>=? GROUP BY day,tool,model,folder ORDER BY day",
            s => r.Add(new(0, (int)Int(s, 0), Text(s, 1), Text(s, 2), Int(s, 3), Int(s, 4), Int(s, 5), (Tool)Int(s, 6))), fromDay);
        return r;
    }

    // --- Commits ---

    public List<string> CommitRepos()
    {
        var r = new List<string>();
        Query("SELECT DISTINCT repo FROM work_commit", s => r.Add(Text(s, 0)));
        return r;
    }

    public void DeleteCommits(string repo, long since) => Run("DELETE FROM work_commit WHERE repo=? AND at_utc>=?", repo, since);

    /// <summary>Los de un repositorio desde un momento; reemplazan a los que hubiera, porque pudieron rehacerse.</summary>
    public void SetCommits(string repo, long since, List<CommitRow> rows)
    {
        Run("BEGIN IMMEDIATE");
        try
        {
            DeleteCommits(repo, since);
            foreach (var c in rows) Run("INSERT OR IGNORE INTO work_commit VALUES(?,?,?,?,?,?)", c.Hash, c.Repo, c.At, c.Subject, c.Added, c.Removed); // el mismo puede estar en dos copias del proyecto
            Run("COMMIT");
        }
        catch { Run("ROLLBACK"); throw; }
    }

    public List<CommitRow> CommitsFrom(long from)
    {
        var r = new List<CommitRow>();
        Query("SELECT hash,repo,at_utc,subject,added,removed FROM work_commit WHERE at_utc>=? ORDER BY at_utc", s => r.Add(new(Text(s, 0), Text(s, 1), Int(s, 2), Text(s, 3), (int)Int(s, 4), (int)Int(s, 5))), from);
        return r;
    }

    // --- Tareas ---

    public void AddTask(string text, string project = "") => Run("INSERT INTO task(text,project) VALUES(?,?)", text, project);
    public void SetTaskProject(long id, string project) => Run("UPDATE task SET project=? WHERE id=?", project, id);
    /// <summary>session: en cuál se completó, o 0.</summary>
    public void FinishTask(long id, long at, long session) => Run("UPDATE task SET done_utc=?,session_id=? WHERE id=? AND done_utc=0", at, session, id);
    public void ReopenTask(long id) => Run("UPDATE task SET done_utc=0,session_id=0 WHERE id=?", id);
    /// <summary>Solo borra pendientes: las completadas cuentan para retos y logros.</summary>
    public void DeleteTask(long id) => Run("DELETE FROM task WHERE id=? AND done_utc=0", id);

    /// <summary>Las pendientes y las completadas en esa sesión o desde esa hora.</summary>
    public List<TaskRow> Tasks(long session, long since = long.MaxValue)
    {
        var r = new List<TaskRow>();
        Query("SELECT id,text,done_utc,project FROM task WHERE done_utc=0 OR (session_id<>0 AND session_id=?) OR done_utc>=? ORDER BY id", s => r.Add(new(Int(s, 0), Text(s, 1), Int(s, 2), Text(s, 3))), session, since);
        return r;
    }

    // --- Feed ---
    // Cada sesión terminada es una publicación; solo tiene fila aquí si se le añadió algo.

    public long AddPost(long at, string text, string image = "", long parent = 0)
    {
        Run("INSERT INTO post(parent,at_utc,text,image,album) VALUES(?,?,?,?,?)", parent, at, text, First(image), Rest(image));
        return Native.sqlite3_last_insert_rowid(db);
    }

    static string First(string photos) => photos.Split(',')[0];
    static string Rest(string photos) => photos.Contains(',') ? photos : "";

    /// <summary>La publicación de una sesión, creada la primera vez que hace falta.</summary>
    public long SessionPost(long session, long now)
    {
        long id = 0;
        Query("SELECT id FROM post WHERE session_id=?", s => id = Int(s, 0), session);
        if (id != 0) return id;
        Run("INSERT INTO post(session_id,at_utc) VALUES(?,?)", session, now);
        return Native.sqlite3_last_insert_rowid(db);
    }

    public PostRow? Post(long id) => Posts("id=?", id).FirstOrDefault();
    public List<PostRow> Posts() => Posts("1");
    public void SetPostText(long id, string text) => Run("UPDATE post SET text=? WHERE id=?", text, id);
    /// <summary>Una o varias, separadas por comas; vacío: ninguna.</summary>
    public void SetPostImage(long id, string photos) => Run("UPDATE post SET image=?,album=? WHERE id=?", First(photos), Rest(photos), id);
    public void SetPostLiked(long id, bool on) => Run("UPDATE post SET liked=? WHERE id=?", on ? 1 : 0, id);
    public void SetPostHidden(long id, bool on) => Run("UPDATE post SET hidden=? WHERE id=?", on ? 1 : 0, id);
    public void DeletePost(long id) => Run("DELETE FROM post WHERE id=? OR parent=?", id, id);

    List<PostRow> Posts(string where, params object[] args)
    {
        var r = new List<PostRow>();
        Query($"SELECT id,session_id,parent,at_utc,text,image,liked,hidden,album FROM post WHERE {where} ORDER BY at_utc,id",
            s => r.Add(new(Int(s, 0), Int(s, 1), Int(s, 2), Int(s, 3), Text(s, 4), Text(s, 5), Int(s, 6) != 0, Int(s, 7) != 0, Text(s, 8))), args);
        return r;
    }

    public List<(long at, long session)> TasksDone()
    {
        var r = new List<(long, long)>();
        Query("SELECT done_utc,session_id FROM task WHERE done_utc<>0", s => r.Add((Int(s, 0), Int(s, 1))));
        return r;
    }

    // --- Ganancias ---

    /// <summary>Sin distinguir mayúsculas, un origen ya usado conserva cómo se escribió la primera vez.</summary>
    public long AddMoney(MoneyRow m, long now)
    {
        string source = MoneySources().Find(s => Same(s, m.Source)) ?? m.Source;
        Run("INSERT INTO money(day,cents,source,note,created_utc) VALUES(?,?,?,?,?)", m.Day, m.Cents, source, m.Note, now);
        return Native.sqlite3_last_insert_rowid(db);
    }

    public void DeleteMoney(long id) => Run("DELETE FROM money WHERE id=?", id);

    /// <summary>En el orden en que se anotaron.</summary>
    public List<MoneyRow> MoneyRows()
    {
        var r = new List<MoneyRow>();
        Query("SELECT id,day,cents,source,note FROM money ORDER BY created_utc,id", s => r.Add(new(Int(s, 0), (int)Int(s, 1), Int(s, 2), Text(s, 3), Text(s, 4))));
        return r;
    }

    public long MoneyOn(int day)
    {
        long r = 0;
        Query("SELECT IFNULL(SUM(cents),0) FROM money WHERE day=?", s => r = Int(s, 0), day);
        return r;
    }

    /// <summary>De dónde vienen, los usados más recientemente primero.</summary>
    public List<string> MoneySources()
    {
        var r = new List<string>();
        Query("SELECT source FROM money GROUP BY source ORDER BY MAX(created_utc) DESC,MAX(id) DESC", s => r.Add(Text(s, 0)));
        return r;
    }

    // --- Hábitos ---

    /// <summary>En el orden en que se crearon.</summary>
    public List<Habit> HabitRows()
    {
        var r = new List<Habit>();
        Query("SELECT id,name,times,days,project,minutes,created_utc,archived,amount,unit FROM habit ORDER BY created_utc,id",
            s => r.Add(new(Int(s, 0), Text(s, 1), (int)Int(s, 2), (int)Int(s, 3), Text(s, 4), (int)Int(s, 5), Int(s, 6), Int(s, 7) != 0, (int)Int(s, 8), Text(s, 9))));
        return r;
    }

    public long AddHabit(Habit h, long now)
    {
        Run("INSERT INTO habit(name,times,days,project,minutes,created_utc,amount,unit) VALUES(?,?,?,?,?,?,?,?)", h.Name, h.Times, h.Days, h.Project, h.Minutes, now, h.Amount, h.Unit);
        return Native.sqlite3_last_insert_rowid(db);
    }

    public void SetHabit(long id, Habit h) => Run("UPDATE habit SET name=?,times=?,days=?,project=?,minutes=?,amount=?,unit=? WHERE id=?", h.Name, h.Times, h.Days, h.Project, h.Minutes, h.Amount, h.Unit, id);
    public void SetHabitArchived(long id, bool on) => Run("UPDATE habit SET archived=? WHERE id=?", on ? 1 : 0, id);

    /// <summary>Con todas sus marcas.</summary>
    public void DeleteHabit(long id)
    {
        Run("DELETE FROM habit_day WHERE habit_id=?", id);
        Run("DELETE FROM habit WHERE id=?", id);
    }

    public void MarkHabit(long id, int day, bool on)
    {
        if (on) Run("INSERT OR IGNORE INTO habit_day(habit_id,day) SELECT id,? FROM habit WHERE id=?", day, id);
        else Run("DELETE FROM habit_day WHERE habit_id=? AND day=?", id, day);
    }

    /// <summary>La cantidad de un día. add: se suma a la que hubiera; así no se pierden pulsaciones seguidas.</summary>
    public void CountHabit(long id, int day, int count, bool add)
    {
        if (count == 0) { MarkHabit(id, day, false); return; }
        Run($"INSERT INTO habit_day(habit_id,day,count) SELECT id,?,? FROM habit WHERE id=? AND amount>0 ON CONFLICT(habit_id,day) DO UPDATE SET count={(add ? $"CASE WHEN count=0 THEN 0 ELSE MIN(count+excluded.count,{Habits.MaxCount}) END" : "excluded.count")}", day, count, id);
    }

    /// <summary>Los días anotados de cada hábito, con su cantidad.</summary>
    public Dictionary<long, Dictionary<int, int>> HabitMarks()
    {
        var r = new Dictionary<long, Dictionary<int, int>>();
        Query("SELECT habit_id,day,count FROM habit_day", s => { if (!r.TryGetValue(Int(s, 0), out var d)) r[Int(s, 0)] = d = []; d[(int)Int(s, 1)] = (int)Int(s, 2); });
        return r;
    }

    // --- Metas ---

    /// <summary>En el orden en que se crearon.</summary>
    public List<Aim> AimRows()
    {
        var r = new List<Aim>();
        Query("SELECT id,name,know,from_day,to_day,plan_if,plan_then,created_utc,state,reviewed,why,seen FROM aim ORDER BY created_utc,id",
            s => r.Add(new(Int(s, 0), Text(s, 1), Text(s, 2), (int)Int(s, 3), (int)Int(s, 4), Text(s, 5), Text(s, 6), Int(s, 7), (AimState)Int(s, 8), (int)Int(s, 9), (int)Int(s, 10), (int)Int(s, 11))));
        return r;
    }

    /// <summary>Las de todas las metas, en orden.</summary>
    public List<AimStep> AimSteps()
    {
        var r = new List<AimStep>();
        Query("SELECT id,aim_id,pos,name,kind,target,base,ref,habit_id,months,to_day,value FROM aim_step ORDER BY aim_id,pos,id",
            s => r.Add(new(Int(s, 0), Int(s, 1), (int)Int(s, 2), Text(s, 3), (AimKind)Int(s, 4), Int(s, 5), Int(s, 6), Text(s, 7), Int(s, 8), (int)Int(s, 9), (int)Int(s, 10), Int(s, 11))));
        return r;
    }

    bool AimsFull() => AimRows().Count(a => a.State == AimState.Active) >= Aims.MaxActive;

    /// <summary>Si ya hay seis activas, queda para más adelante.</summary>
    public long AddAim(Aim a, List<AimStep> steps, long now)
    {
        long id = 0;
        Atomic(() =>
        {
            id = NewAim(a, now, AimsFull() ? AimState.Later : AimState.Active);
            foreach (var s in steps) NewStep(id, s);
        });
        return id;
    }

    long NewAim(Aim a, long now, AimState state)
    {
        Run("INSERT INTO aim(name,know,from_day,to_day,plan_if,plan_then,created_utc,state) VALUES(?,?,?,?,?,?,?,?)", a.Name, a.Know, a.From, a.To, a.If, a.Then, now, (long)state);
        return Native.sqlite3_last_insert_rowid(db);
    }

    long NewStep(long aim, AimStep s)
    {
        Run("INSERT INTO aim_step(aim_id,pos,name,kind,target,base,ref,habit_id,months,to_day,value) VALUES(?,?,?,?,?,?,?,?,?,?,?)", aim, s.Pos, s.Name, (long)s.Kind, s.Target, s.Base, s.Ref, s.Habit, s.Months, s.To, s.Value);
        return Native.sqlite3_last_insert_rowid(db);
    }

    /// <summary>Cambia la meta y sus submetas. Las que siguen conservan lo anotado, salvo que cambie cómo se miden.</summary>
    public void SetAim(long id, Aim a, List<AimStep> steps) => Atomic(() =>
    {
        if (!AimRows().Exists(x => x.Id == id)) return;
        Run("UPDATE aim SET name=?,know=?,from_day=?,to_day=?,plan_if=?,plan_then=? WHERE id=?", a.Name, a.Know, a.From, a.To, a.If, a.Then, id);
        var old = AimSteps().Where(s => s.Aim == id).ToDictionary(s => s.Id);
        foreach (long gone in old.Keys.Except(steps.Select(s => s.Id))) Run("DELETE FROM aim_step WHERE id=?", gone);
        foreach (var s in steps)
            if (!old.TryGetValue(s.Id, out var was)) NewStep(id, s);
            else Run("UPDATE aim_step SET pos=?,name=?,kind=?,target=?,base=?,ref=?,habit_id=?,months=?,to_day=?,value=? WHERE id=?", s.Pos, s.Name, (long)s.Kind, s.Target, s.Base, s.Ref, s.Habit, s.Months, s.To,
                was.Kind != s.Kind || was.Value == was.Base && s.Kind == AimKind.Number ? s.Value : was.Value, s.Id);
    });

    /// <summary>Lo anotado a mano. add: se suma a lo que hubiera; así no se pierden pulsaciones seguidas.</summary>
    public void SetStepValue(long id, long value, bool add) =>
        Run($"UPDATE aim_step SET value=CASE WHEN kind=0 THEN MIN(1,MAX(0,?)) ELSE MAX({-Aims.MaxNumber},MIN({Aims.MaxNumber},{(add ? "value+" : "")}?)) END WHERE id=? AND kind IN (0,1)", value, value, id);

    /// <summary>false: ya hay seis activas.</summary>
    public bool SetAimState(long id, AimState state)
    {
        if (state == AimState.Active && AimRows().Find(a => a.Id == id)?.State != AimState.Active && AimsFull()) return false;
        Run("UPDATE aim SET state=? WHERE id=?", (long)state, id);
        return true;
    }

    public void SetAimReviewed(long id, int day, int why) => Run("UPDATE aim SET reviewed=?,why=? WHERE id=?", day, why, id);
    public void SetAimSeen(long id, int steps) => Run("UPDATE aim SET seen=? WHERE id=?", steps, id);

    /// <summary>Con sus submetas.</summary>
    public void DeleteAim(long id)
    {
        Run("DELETE FROM aim_step WHERE aim_id=?", id);
        Run("DELETE FROM aim WHERE id=?", id);
    }

    public List<(long at, string project)> ProjectTasksDone()
    {
        var r = new List<(long, string)>();
        Query("SELECT done_utc,project FROM task WHERE done_utc<>0 AND project<>''", s => r.Add((Int(s, 0), Text(s, 1))));
        return r;
    }

    /// <summary>En una línea, sin espacios de más y con un largo máximo.</summary>
    public static string OneLine(string s, int max)
    {
        s = string.Join(' ', s.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        return s.Length > max ? s[..max].TrimEnd() : s;
    }

    // --- Ajustes ---

    public string? Get(string key)
    {
        string? v = null;
        Query("SELECT value FROM setting WHERE key=?", s => v = Text(s, 0), key);
        return v;
    }

    public void Set(string key, string value) => Run("INSERT INTO setting VALUES(?,?) ON CONFLICT(key) DO UPDATE SET value=excluded.value", key, value);

    /// <summary>Cambia cuando otro proceso escribe en la base.</summary>
    public long Version()
    {
        long v = 0;
        Query("PRAGMA data_version", s => v = Int(s, 0));
        return v;
    }

    long AppRow(AppId a)
    {
        if (apps.TryGetValue(a.Key, out long id)) return id;
        Run("INSERT INTO app(key,name,path) VALUES(?,?,?) ON CONFLICT(key) DO UPDATE SET name=excluded.name,path=excluded.path", a.Key, a.Name, a.Path);
        Query("SELECT id FROM app WHERE key=?", s => id = Int(s, 0), a.Key);
        return apps[a.Key] = id;
    }

    long TitleRow(string t)
    {
        long id = 0;
        Query("SELECT id FROM title WHERE text=?", s => id = Int(s, 0), t);
        if (id != 0) return id;
        Run("INSERT INTO title(text) VALUES(?)", t);
        return Native.sqlite3_last_insert_rowid(db);
    }

    void Run(string sql, params object[] args) => Query(sql, null, args);

    void Query(string sql, Action<nint>? row, params object[] args)
    {
        nint st;
        if (Native.sqlite3_prepare_v2(db, sql, -1, &st, 0) != 0) throw Error(sql);
        try
        {
            for (int i = 0; i < args.Length; i++)
            {
                int rc = args[i] is string s
                    ? Native.sqlite3_bind_text16(st, i + 1, s, s.Length * 2, -1 /* que SQLite copie el texto */)
                    : Native.sqlite3_bind_int64(st, i + 1, Convert.ToInt64(args[i]));
                if (rc != 0) throw Error(sql);
            }
            int step;
            while ((step = Native.sqlite3_step(st)) == Row) row?.Invoke(st);
            if (step != Done) throw Error(sql);
        }
        finally { Native.sqlite3_finalize(st); }
    }

    static long Int(nint s, int i) => Native.sqlite3_column_int64(s, i);
    static string Text(nint s, int i) => new(Native.sqlite3_column_text16(s, i));
    Exception Error(string what) => new InvalidOperationException($"SQLite: {new string(Native.sqlite3_errmsg16(db))} ({what})");

    public void Dispose()
    {
        if (db != 0) Native.sqlite3_close_v2(db);
        db = 0;
    }
}
