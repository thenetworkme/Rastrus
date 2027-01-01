using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Rastro;

/// <summary>Lo que la nube necesita de la base local. La tabla "cloud" une cada fila con su identificador en la nube (uid)
/// y guarda la huella de lo último que ambas tenían igual: si la fila ya no coincide, hay un cambio sin subir.
/// Huella vacía: aún no consta que se haya subido.</summary>
public sealed unsafe partial class Store
{
    /// <summary>Campos de cada tabla de la nube, en el orden en que se comparan. Las tablas van antes que las que las citan.
    /// Solo sale del PC lo que está en esta lista.</summary>
    public static readonly (string Kind, string[] Fields)[] CloudTables =
    [
        ("session", ["id", "project", "start_utc", "parts", "deleted"]),
        ("project", ["id", "goal", "created_utc", "deleted"]),
        ("setting", ["id", "value", "deleted"]),
        ("task", ["id", "text", "done_utc", "session_id", "project", "deleted"]),
        ("post", ["id", "session_id", "at_utc", "text", "image", "liked", "hidden", "deleted"]),
        ("comment", ["id", "post_id", "at_utc", "text", "deleted"]),
        ("money", ["id", "day", "cents", "source", "note", "created_utc", "deleted"]),
        ("habit", ["id", "name", "times", "days", "project", "minutes", "created_utc", "archived", "amount", "unit", "deleted"]),
        ("habit_day", ["id", "habit_id", "day", "count", "deleted"]),
        ("aim", ["id", "name", "know", "from_day", "to_day", "plan_if", "plan_then", "created_utc", "state", "reviewed", "why", "seen", "deleted"]),
        ("aim_step", ["id", "aim_id", "pos", "name", "kind", "target", "base", "ref", "habit_id", "months", "to_day", "value", "deleted"]),
        ("album", ["id", "images", "deleted"]), // las publicaciones con varias fotos. Aparte de post: las versiones que no la conocen no pueden estropearla
    ];

    static readonly string[] CloudSettings = ["name", "bio", "instagram", "linkedin", "github", "web", "photo", "banner", "goal"];

    static string[] Fields(string kind) => CloudTables.First(t => t.Kind == kind).Fields;
    static string Hash(string body) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(body)));
    /// <summary>El mismo en todos los PC: si dos marcan el mismo día, escriben la misma fila.</summary>
    static string HabitDayUid(string habit, long day) => new Guid(SHA256.HashData(Encoding.UTF8.GetBytes($"{habit}|{day}")).AsSpan(0, 16)).ToString();
    public static bool IsPhoto(string name) => name.Length == 32 && name.All(char.IsAsciiHexDigitLower);
    public const int MaxPhotos = 10;
    public static bool ArePhotos(string names) => names.Split(',') is { Length: <= MaxPhotos } all && all.All(IsPhoto) && all.Distinct().Count() == all.Length;

    static string Json(string kind, Action<Utf8JsonWriter, int> value)
    {
        using var ms = new MemoryStream();
        using (var w = new Utf8JsonWriter(ms))
        {
            w.WriteStartObject();
            var fields = Fields(kind);
            for (int i = 0; i < fields.Length; i++) { w.WritePropertyName(fields[i]); value(w, i); }
            w.WriteEndObject();
        }
        return Encoding.UTF8.GetString(ms.ToArray());
    }

    static string Body(string kind, params object?[] values) => Json(kind, (w, i) =>
    {
        switch (values[i])
        {
            case null: w.WriteNullValue(); break;
            case string s: w.WriteStringValue(s.Replace("\0", "")); break; // Postgres no admite el carácter nulo
            case bool b: w.WriteBooleanValue(b); break;
            case List<(long start, long end)> parts:
                w.WriteStartArray();
                foreach (var (a, b) in parts) { w.WriteStartArray(); w.WriteNumberValue(a); w.WriteNumberValue(b); w.WriteEndArray(); }
                w.WriteEndArray();
                break;
            default: w.WriteNumberValue(Convert.ToInt64(values[i])); break;
        }
    });

    /// <summary>Fila borrada: conserva solo el identificador.</summary>
    static string Tombstone(string kind, string uid) => kind switch
    {
        "session" => Body(kind, uid, "", 0, new List<(long, long)>(), true),
        "project" => Body(kind, uid, 0, 0, true),
        "setting" => Body(kind, uid, "", true),
        "task" => Body(kind, uid, "", 0, null, "", true),
        "post" => Body(kind, uid, null, 0, "", "", false, false, true),
        "album" => Body(kind, uid, "", true),
        "money" => Body(kind, uid, 0, 0, "", "", 0, true),
        "habit" => Body(kind, uid, "", 0, 0, "", 0, 0, false, 0, "", true),
        "habit_day" => Body(kind, uid, null, 0, 0, true),
        "aim" => Body(kind, uid, "", "", 0, 0, "", "", 0, 0, 0, 0, 0, true),
        "aim_step" => Body(kind, uid, null, 0, "", 0, 0, 0, "", null, 0, 0, 0, true),
        _ => Body(kind, uid, null, 0, "", true),
    };

    /// <summary>Todo lo que debe estar en la nube, por tabla e identificador. assign: da identificador a lo nuevo.</summary>
    Dictionary<string, Dictionary<string, string>> CloudRows(bool assign)
    {
        var ids = new Dictionary<(string, long), string>();
        var known = new HashSet<(string, string)>();
        Query("SELECT kind,uid,id FROM cloud", s => { known.Add((Text(s, 0), Text(s, 1))); if (Int(s, 2) != 0) ids[(Text(s, 0), Int(s, 2))] = Text(s, 1); });
        // El identificador se guarda antes de subir: si se corta a medias, el siguiente intento no duplica la fila.
        string? Uid(string kind, long id, string? fix = null)
        {
            string? uid = fix ?? ids.GetValueOrDefault((kind, id));
            if (uid == null && assign) uid = Guid.NewGuid().ToString();
            if (uid != null && assign && known.Add((kind, uid))) Link(kind, uid, id, "");
            return uid;
        }

        var all = CloudTables.ToDictionary(t => t.Kind, _ => new Dictionary<string, string>());
        var sessions = new Dictionary<long, string>();
        // Una sesión que ya se subió y se reanudó tras un corte sigue estando: sin esto parecería borrada.
        foreach (var s in Sessions(0).Where(s => s.State == SessionState.Ended || ids.ContainsKey(("session", s.Id))))
            if (Uid("session", s.Id) is { } uid)
            {
                sessions[s.Id] = uid;
                all["session"][uid] = Body("session", uid, s.Project, s.Start, s.Parts, false);
            }
        var projects = new List<(string name, long goal, long created)>();
        Query("SELECT name,goal,created_utc FROM project", s => projects.Add((Text(s, 0), Int(s, 1), Int(s, 2))));
        foreach (var p in projects) all["project"][Uid("project", 0, p.name)!] = Body("project", p.name, p.goal, p.created, false);
        foreach (var key in CloudSettings)
            if (Get(key) is { } value) all["setting"][Uid("setting", 0, key)!] = Body("setting", key, value, false);
        var tasks = new List<(long id, string text, long done, long session, string project)>();
        Query("SELECT id,text,done_utc,session_id,project FROM task", s => tasks.Add((Int(s, 0), Text(s, 1), Int(s, 2), Int(s, 3), Text(s, 4))));
        foreach (var t in tasks)
            if (Uid("task", t.id) is { } uid) all["task"][uid] = Body("task", uid, t.text, t.done, sessions.GetValueOrDefault(t.session), t.project, false);
        var posts = new Dictionary<long, string>();
        var rows = Posts();
        foreach (var p in rows.Where(p => p.Parent == 0))
        {
            if (p.Session == 0 && p.Hidden) continue; // borrada; se conserva aquí solo para deshacer
            string? session = sessions.GetValueOrDefault(p.Session);
            if (p.Session != 0 && session == null) continue;
            if (Uid("post", p.Id, session) is not { } uid) continue;
            posts[p.Id] = uid;
            all["post"][uid] = Body("post", uid, session, p.At, p.Text, p.Image, p.Liked, p.Hidden, false);
            if (p.Album.Length > 0 && Uid("album", p.Id, uid) is { } album) all["album"][album] = Body("album", album, p.Album, false);
        }
        foreach (var c in rows.Where(p => p.Parent != 0))
            if (posts.TryGetValue(c.Parent, out var post) && Uid("comment", c.Id) is { } uid) all["comment"][uid] = Body("comment", uid, post, c.At, c.Text, false);
        var money = new List<(long id, long day, long cents, string source, string note, long created)>();
        Query("SELECT id,day,cents,source,note,created_utc FROM money", s => money.Add((Int(s, 0), Int(s, 1), Int(s, 2), Text(s, 3), Text(s, 4), Int(s, 5))));
        foreach (var m in money)
            if (Uid("money", m.id) is { } uid) all["money"][uid] = Body("money", uid, m.day, m.cents, m.source, m.note, m.created, false);
        var habits = new Dictionary<long, string>();
        foreach (var h in HabitRows())
            if (Uid("habit", h.Id) is { } uid)
            {
                habits[h.Id] = uid;
                all["habit"][uid] = Body("habit", uid, h.Name, h.Times, h.Days, h.Project, h.Minutes, h.Created, h.Archived, h.Amount, h.Unit, false);
            }
        var marks = new List<(long id, long habit, long day, long count)>();
        Query("SELECT id,habit_id,day,count FROM habit_day", s => marks.Add((Int(s, 0), Int(s, 1), Int(s, 2), Int(s, 3))));
        foreach (var m in marks)
            if (habits.TryGetValue(m.habit, out var habit) && Uid("habit_day", m.id, HabitDayUid(habit, m.day)) is { } uid) all["habit_day"][uid] = Body("habit_day", uid, habit, m.day, m.count, false);
        var aims = new Dictionary<long, string>();
        foreach (var a in AimRows())
            if (Uid("aim", a.Id) is { } uid)
            {
                aims[a.Id] = uid;
                all["aim"][uid] = Body("aim", uid, a.Name, a.Know, a.From, a.To, a.If, a.Then, a.Created, (int)a.State, a.Reviewed, a.Why, a.Seen, false);
            }
        foreach (var s in AimSteps())
            if (aims.TryGetValue(s.Aim, out var aim) && Uid("aim_step", s.Id) is { } uid)
                all["aim_step"][uid] = Body("aim_step", uid, aim, s.Pos, s.Name, (int)s.Kind, s.Target, s.Base, s.Ref, habits.GetValueOrDefault(s.Habit), s.Months, s.To, s.Value, false);
        return all;
    }

    void Link(string kind, string uid, long id, string hash) =>
        Run("INSERT INTO cloud VALUES(?,?,?,?) ON CONFLICT(kind,uid) DO UPDATE SET id=excluded.id,hash=excluded.hash", kind, uid, id, hash);
    void Unlink(string kind, string uid) => Run("DELETE FROM cloud WHERE kind=? AND uid=?", kind, uid);

    long Linked(string kind, string? uid)
    {
        long id = 0;
        if (uid != null) Query("SELECT id FROM cloud WHERE kind=? AND uid=?", s => id = Int(s, 0), kind, uid);
        return id;
    }

    void Atomic(Action work)
    {
        Run("BEGIN IMMEDIATE");
        try { work(); Run("COMMIT"); }
        catch { Run("ROLLBACK"); throw; }
    }

    public long CloudCursor(string kind) => long.TryParse(Get("cloud:" + kind), out long rev) ? rev : 0;

    /// <summary>Une los cambios de la nube. Lo cambiado aquí y aún sin subir gana. Devuelve las fotos que ya no se usan.</summary>
    public List<string> CloudMerge(Dictionary<string, List<JsonElement>> changes, Dictionary<string, long> cursors)
    {
        var unused = new List<string>();
        Atomic(() =>
        {
            var local = CloudRows(false);
            var applied = new List<(string kind, string uid)>();
            foreach (var (kind, _) in CloudTables)
                foreach (var row in changes[kind])
                {
                    string uid = row.GetProperty("id").GetString()!;
                    bool deleted = row.GetProperty("deleted").GetBoolean(), named = kind is "project" or "setting";
                    if (kind == "session" && Linked(kind, uid) is not 0 and var id && Sessions(0).Exists(s => s.Id == id && s.State != SessionState.Ended)) continue; // en marcha aquí: manda este PC
                    string? hash = null;
                    Query("SELECT hash FROM cloud WHERE kind=? AND uid=?", s => hash = Text(s, 0), kind, uid);
                    var fields = Fields(kind);
                    if (hash == Hash(Json(kind, (w, i) => row.GetProperty(fields[i]).WriteTo(w)))) continue; // ya lo teníamos
                    if (hash == null || hash == "" && named) { if (deleted) continue; } // proyecto o ajuste que ambos tenían de antes: vale el de la nube
                    else if (!local[kind].TryGetValue(uid, out var mine) || Hash(mine) != hash)
                    {
                        if (kind is "post" or "album" && mine != null)
                            foreach (string p in Images(kind, mine)) Unlink("image", p); // otro PC pudo borrar la foto que aquí se conserva
                        continue;
                    }
                    if (Apply(kind, uid, deleted, row, unused)) applied.Add((kind, uid));
                }
            local = CloudRows(false);
            foreach (var (kind, uid) in applied)
                if (local[kind].TryGetValue(uid, out var body)) Run("UPDATE cloud SET hash=? WHERE kind=? AND uid=?", Hash(body), kind, uid);
            foreach (var (kind, rev) in cursors) Set("cloud:" + kind, rev.ToString());
        });
        var used = CloudImages();
        return [.. unused.Where(p => IsPhoto(p) && !used.Contains(p))];
    }

    static string[] Images(string kind, string body)
    {
        using var doc = JsonDocument.Parse(body);
        return doc.RootElement.GetProperty(kind == "post" ? "image" : "images").GetString()!.Split(',');
    }

    /// <summary>Escribe una fila de la nube en la base local. Devuelve false si no queda nada que seguir.</summary>
    bool Apply(string kind, string uid, bool deleted, JsonElement row, List<string> unused)
    {
        string Str(string f) => row.GetProperty(f).GetString() ?? "";
        long Num(string f) => row.GetProperty(f).GetInt64();
        string Photo(string f) => Str(f) is var p && IsPhoto(p) ? p : ""; // el nombre acaba en una ruta de este PC
        long id = Linked(kind, uid);
        if (deleted) Unlink(kind, uid);
        if (deleted && id == 0 && kind is not ("project" or "setting")) return false; // DeletePost(0) borraría todo
        switch (kind)
        {
            case "session":
                if (deleted) { Discard(id); return false; }
                if (id == 0)
                {
                    Run("INSERT INTO session(project,start_utc,state) VALUES('',0,0)");
                    id = Native.sqlite3_last_insert_rowid(db);
                }
                Run("UPDATE session SET project=?,start_utc=? WHERE id=?", Str("project"), Num("start_utc"), id);
                Run("DELETE FROM part WHERE session_id=?", id);
                foreach (var p in row.GetProperty("parts").EnumerateArray())
                    Run("INSERT INTO part(session_id,start_utc,end_utc) VALUES(?,?,?)", id, p[0].GetInt64(), p[1].GetInt64());
                break;
            case "project":
                if (deleted) { Run("DELETE FROM project WHERE name=?", uid); return false; }
                Run("INSERT INTO project(name,goal,created_utc) VALUES(?,?,?) ON CONFLICT(name) DO UPDATE SET goal=excluded.goal,created_utc=excluded.created_utc", uid, Num("goal"), Num("created_utc"));
                break;
            case "setting":
                if (!CloudSettings.Contains(uid)) return false;
                string value = deleted ? "" : uid is "photo" or "banner" ? Photo("value") : Str("value");
                if (uid is "photo" or "banner" && Get(uid) is { } old && old != value) unused.Add(old);
                Set(uid, value);
                if (deleted) return false;
                break;
            case "task":
                if (deleted) { Run("DELETE FROM task WHERE id=?", id); return false; }
                if (id == 0)
                {
                    AddTask("");
                    id = Native.sqlite3_last_insert_rowid(db);
                }
                Run("UPDATE task SET text=?,done_utc=?,session_id=?,project=? WHERE id=?", Str("text"), Num("done_utc"), Linked("session", row.GetProperty("session_id").GetString()), Str("project"), id);
                break;
            case "post":
                if (Post(id) is { } before && (deleted || before.Image != Photo("image"))) unused.AddRange(before.Photos); // CloudMerge deja las que sigan en uso
                if (deleted) { DeletePost(id); return false; }
                long session = Linked("session", row.GetProperty("session_id").GetString());
                if (session == 0 && row.GetProperty("session_id").ValueKind != JsonValueKind.Null) return false;
                if (id == 0) id = session != 0 ? SessionPost(session, Num("at_utc")) : AddPost(Num("at_utc"), "");
                Run("UPDATE post SET session_id=?,at_utc=?,text=?,image=?,liked=?,hidden=? WHERE id=?", session, Num("at_utc"), Str("text"), Photo("image"),
                    row.GetProperty("liked").GetBoolean() ? 1 : 0, row.GetProperty("hidden").GetBoolean() ? 1 : 0, id);
                break;
            case "comment":
                if (deleted) { Run("DELETE FROM post WHERE id=? AND parent<>0", id); return false; }
                long parent = Linked("post", row.GetProperty("post_id").GetString());
                if (parent == 0) return false; // su publicación se borró
                if (id == 0) id = AddPost(Num("at_utc"), "", parent: parent);
                Run("UPDATE post SET parent=?,at_utc=?,text=? WHERE id=?", parent, Num("at_utc"), Str("text"), id);
                break;
            case "album":
                long owner = Linked("post", uid);
                if (Post(owner) is not { } held) return false; // su publicación se borró
                unused.AddRange(held.Photos);
                string images = deleted || !ArePhotos(Str("images")) ? "" : Str("images");
                Run("UPDATE post SET album=? WHERE id=?", images, owner);
                if (deleted) return false;
                id = owner;
                break;
            case "money":
                if (deleted) { DeleteMoney(id); return false; }
                if (id == 0) id = AddMoney(new(0, 0, 0, "", ""), 0);
                Run("UPDATE money SET day=?,cents=?,source=?,note=?,created_utc=? WHERE id=?", Num("day"), Num("cents"), Str("source"), Str("note"), Num("created_utc"), id);
                break;
            case "habit":
                if (deleted) { DeleteHabit(id); return false; }
                if (id == 0) id = AddHabit(new(0, "", 0, 0), 0);
                Run("UPDATE habit SET name=?,times=?,days=?,project=?,minutes=?,created_utc=?,archived=?,amount=?,unit=? WHERE id=?", Str("name"), Num("times"), Num("days"), Str("project"), Num("minutes"), Num("created_utc"), row.GetProperty("archived").GetBoolean() ? 1 : 0, Num("amount"), Str("unit"), id);
                break;
            case "habit_day":
                if (deleted) { Run("DELETE FROM habit_day WHERE id=?", id); return false; }
                long marked = Linked("habit", row.GetProperty("habit_id").GetString()), on = Num("day");
                if (marked == 0 || uid != HabitDayUid(row.GetProperty("habit_id").GetString()!, on)) return false; // su hábito se borró
                MarkHabit(marked, (int)on, true); // pudo marcarse también aquí
                Run("UPDATE habit_day SET count=? WHERE habit_id=? AND day=?", Num("count"), marked, on);
                Query("SELECT id FROM habit_day WHERE habit_id=? AND day=?", s => id = Int(s, 0), marked, on);
                break;
            case "aim":
                if (deleted) { DeleteAim(id); return false; }
                if (id == 0) id = NewAim(new(0, "", "", 0, 0, "", ""), 0, AimState.Active);
                Run("UPDATE aim SET name=?,know=?,from_day=?,to_day=?,plan_if=?,plan_then=?,created_utc=?,state=?,reviewed=?,why=?,seen=? WHERE id=?", Str("name"), Str("know"), Num("from_day"), Num("to_day"), Str("plan_if"), Str("plan_then"), Num("created_utc"), Num("state"), Num("reviewed"), Num("why"), Num("seen"), id);
                break;
            case "aim_step":
                if (deleted) { Run("DELETE FROM aim_step WHERE id=?", id); return false; }
                long whole = Linked("aim", row.GetProperty("aim_id").GetString());
                if (whole == 0) return false; // su meta se borró
                if (id == 0) id = NewStep(whole, new(0, 0, 0, "", AimKind.Hand));
                Run("UPDATE aim_step SET aim_id=?,pos=?,name=?,kind=?,target=?,base=?,ref=?,habit_id=?,months=?,to_day=?,value=? WHERE id=?", whole, Num("pos"), Str("name"), Num("kind"), Num("target"), Num("base"), Str("ref"), Linked("habit", row.GetProperty("habit_id").GetString()), Num("months"), Num("to_day"), Num("value"), id);
                break;
        }
        Link(kind, uid, kind is "project" or "setting" ? 0 : id, "");
        return true;
    }

    /// <summary>Lo que cambió aquí desde la última vez, incluido lo borrado.</summary>
    public Dictionary<string, List<(string uid, string body, bool deleted)>> CloudPending()
    {
        var r = CloudTables.ToDictionary(t => t.Kind, _ => new List<(string, string, bool)>());
        Atomic(() =>
        {
            var local = CloudRows(true);
            Query("SELECT kind,uid,hash FROM cloud WHERE kind<>'image'", s =>
            {
                string kind = Text(s, 0), uid = Text(s, 1);
                if (!local[kind].TryGetValue(uid, out var body)) r[kind].Add((uid, Tombstone(kind, uid), true));
                else if (Hash(body) != Text(s, 2)) r[kind].Add((uid, body, false));
            });
        });
        return r;
    }

    /// <summary>La nube confirmó esas filas.</summary>
    public void CloudSent(string kind, IEnumerable<(string uid, string body, bool deleted)> rows) => Atomic(() =>
    {
        foreach (var (uid, body, deleted) in rows)
            if (deleted) Unlink(kind, uid);
            else Run("UPDATE cloud SET hash=? WHERE kind=? AND uid=?", Hash(body), kind, uid);
    });

    /// <summary>Fotos que usan el perfil y el feed.</summary>
    public HashSet<string> CloudImages()
    {
        var r = new HashSet<string>();
        Query("SELECT image FROM post WHERE image<>'' AND NOT (hidden=1 AND session_id=0) UNION SELECT album FROM post WHERE album<>'' AND NOT (hidden=1 AND session_id=0) UNION SELECT value FROM setting WHERE key IN ('photo','banner') AND value<>''", s => r.UnionWith(Text(s, 0).Split(',')));
        r.RemoveWhere(p => !IsPhoto(p));
        return r;
    }

    public HashSet<string> CloudImagesSent()
    {
        var r = new HashSet<string>();
        Query("SELECT uid FROM cloud WHERE kind='image'", s => r.Add(Text(s, 0)));
        return r;
    }

    public void CloudImageSent(string name, bool there)
    {
        if (there) Link("image", name, 0, "");
        else Unlink("image", name);
    }

    public void Unset(string key) => Run("DELETE FROM setting WHERE key=?", key);

    /// <summary>Olvida la cuenta. Los datos locales no se tocan.</summary>
    public void CloudForget() => Atomic(() =>
    {
        Run("DELETE FROM cloud");
        Run("DELETE FROM setting WHERE key LIKE 'cloud%'");
    });
}
