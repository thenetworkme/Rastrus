using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;

namespace Rastro;

/// <summary>Ventana principal. Corre en un proceso aparte que sirve la página solo a esta PC y termina cuando se cierra.</summary>
static class AppWindow
{
    static readonly object gate = new();
    static string dir = "", token = "", host = "";
    static Store store = null!;
    static Cloud cloud = null!;
    static readonly AutoResetEvent syncNow = new(false), readNow = new(false);
    static CancellationTokenSource? entering;
    static volatile string link = ""; // para entrar, mientras se espera al navegador
    static int viewers;
    static long lastSeen;

    public static int Run(string data)
    {
        dir = data;
        using var single = Sys.Single("RastroVentana", data);
        if (single == null) { Sys.ShowWindow(data); return 0; }

        store = new Store(Path.Combine(dir, "rastro.db"));
        cloud = new Cloud(dir, Program.Log);
        try { Purge(); }
        catch (IOException e) { Program.Log(e); }
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        token = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(16));
        host = $"127.0.0.1:{((IPEndPoint)listener.LocalEndpoint).Port}";
        string url = $"http://{host}/{token}/";
        _ = Task.Run(async () =>
        {
            while (true)
            {
                var c = await listener.AcceptTcpClientAsync();
                _ = Task.Run(() => Serve(c));
            }
        });
        new Thread(ReadLocal) { IsBackground = true, Priority = ThreadPriority.BelowNormal }.Start();
        new Thread(SyncCloud) { IsBackground = true, Priority = ThreadPriority.BelowNormal }.Start();

        if (Environment.GetEnvironmentVariable("RASTRO_URL") is { Length: > 0 } file) File.WriteAllText(file, url); // pruebas
        else
            try
            {
                string? theme, place;
                lock (gate) (theme, place) = (store.Get("theme"), store.Get("window"));
                Host.Run(url, Path.Combine(dir, "ventana"), theme, place, p => { lock (gate) store.Set("window", p); });
                return 0;
            }
            catch (Exception e) // sin WebView2: la misma página en el navegador
            {
                Program.Log(e);
                Sys.Open(url);
            }
        Interlocked.Exchange(ref lastSeen, Environment.TickCount64 + 30_000); // margen para que abra el navegador
        while (Volatile.Read(ref viewers) > 0 || Environment.TickCount64 - Interlocked.Read(ref lastSeen) < 5000) Thread.Sleep(1000);
        return 0;
    }

    /// <summary>Con la ventana abierta, busca tokens y commits nuevos cada minuto. Usa su propia conexión: así la página se entera de los cambios.</summary>
    static void ReadLocal()
    {
        while (true)
        {
            try
            {
                using var own = new Store(Path.Combine(dir, "rastro.db"));
                Commits.Update(own, Program.Log);
                ClaudeUsage.Update(own, ClaudeUsage.Root);
                AgentUsage.Update(own, AgentUsage.Codex);
                string limits = AgentUsage.Limits(AgentUsage.Codex, AgentUsage.ClaudeLimitsFile);
                if (limits != own.Get("limits")) own.Set("limits", limits);
            }
            catch (Exception e) { Program.Log(e); }
            readNow.WaitOne(60_000);
        }
    }

    /// <summary>Con la ventana abierta, sincroniza al abrir, cada 5 minutos y cuando se le pide. Sin cuenta no hace nada.</summary>
    static void SyncCloud()
    {
        while (true)
        {
            try { cloud.Sync(); }
            catch (CloudException e) when (e.Code == 503) { } // sin internet: lo dice el diálogo
            catch (Exception e) { Program.Log(e); }
            syncNow.WaitOne(TimeSpan.FromMinutes(5));
        }
    }

    /// <summary>Órdenes de la cuenta. Hablan con internet, así que no retienen la base de la ventana.</summary>
    static int Account(string path)
    {
        try
        {
            switch (path)
            {
                case "cloud/enter": // espera a que el usuario termine en el navegador
                    var mine = new CancellationTokenSource();
                    Interlocked.Exchange(ref entering, mine)?.Cancel();
                    try { cloud.SignIn(url => { link = url; Sys.Open(url); }, mine.Token); }
                    finally { if (Volatile.Read(ref entering) is var now && (now == null || now == mine)) link = ""; }
                    syncNow.Set();
                    return 200;
                case "cloud/open": // el navegador no se abrió
                    if (link.Length == 0) return 400;
                    Sys.Open(link);
                    return 200;
                case "cloud/cancel":
                    link = "";
                    Interlocked.Exchange(ref entering, null)?.Cancel();
                    return 200;
                case "cloud/sync": cloud.Sync(); return 200;
                case "cloud/exit": cloud.SignOut(); return 200;
                case "cloud/exitall": cloud.SignOutEverywhere(); return 200;
                case "cloud/delete": cloud.DeleteAccount(); return 200;
            }
            return 400;
        }
        catch (CloudException e)
        {
            if (e.Code is 502 or 503) Program.Log(e);
            return e.Code;
        }
        catch (TimeoutException) { return 503; }
    }

    static async Task Serve(TcpClient client)
    {
        using (client)
            try
            {
                client.ReceiveTimeout = client.SendTimeout = 10_000;
                using var s = client.GetStream();
                var buf = new byte[16 * 1024];
                int n = 0, head;
                while ((head = buf.AsSpan(0, n).IndexOf("\r\n\r\n"u8)) < 0)
                {
                    if (n == buf.Length) return;
                    int r = await s.ReadAsync(buf.AsMemory(n));
                    if (r == 0) return;
                    n += r;
                }
                var lines = Encoding.ASCII.GetString(buf, 0, head).Split("\r\n");
                var first = lines[0].Split(' ');
                string Header(string name) => lines.Skip(1).FirstOrDefault(l => l.StartsWith(name + ":", StringComparison.OrdinalIgnoreCase))?[(name.Length + 1)..].Trim() ?? "";
                // Solo la propia página: host exacto (evita que otra web llegue aquí) y clave secreta en la ruta.
                if (first.Length < 2 || Header("Host") != host || !first[1].StartsWith($"/{token}/", StringComparison.Ordinal)) { await Reply(s, 404, "text/plain", []); return; }
                string path = first[1][(token.Length + 2)..];

                if (first[0] == "POST" && path.StartsWith("photo/"))
                {
                    if (!IsPhoto(path[6..]) || !int.TryParse(Header("Content-Length"), out int size) || size is < 4 or > MaxPhoto) { await Reply(s, 400, "text/plain", []); return; }
                    var photo = new byte[size];
                    int got = Math.Min(n - head - 4, size);
                    buf.AsSpan(head + 4, got).CopyTo(photo);
                    await s.ReadExactlyAsync(photo.AsMemory(got));
                    if (photo[0] != 0xFF || photo[1] != 0xD8) { await Reply(s, 400, "text/plain", []); return; } // la página siempre envía JPEG
                    Directory.CreateDirectory(Path.Combine(dir, "fotos"));
                    await File.WriteAllBytesAsync(PhotoFile(path[6..]), photo);
                    await Reply(s, 200, "text/plain", []);
                }
                else if (first[0] == "POST")
                {
                    if (!int.TryParse(Header("Content-Length"), out int size) || size < 0 || head + 4 + size > buf.Length) { await Reply(s, 400, "text/plain", []); return; }
                    while (n < head + 4 + size)
                    {
                        int r = await s.ReadAsync(buf.AsMemory(n));
                        if (r == 0) return;
                        n += r;
                    }
                    string body = Encoding.UTF8.GetString(buf, head + 4, size);
                    int code = path.StartsWith("cloud/") ? Account(path) : path.StartsWith("repo") ? Repos(path, body) : path.StartsWith("phone") ? Telephone(path) : Command(path, body);
                    await Reply(s, code, "text/plain", []);
                }
                else if (path == "") await Reply(s, 200, "text/html; charset=utf-8", Page());
                else if (path == "cloud/link") await Reply(s, 200, "text/plain; charset=utf-8", Encoding.UTF8.GetBytes(link));
                else if (path == "data") await Reply(s, 200, "application/json", Data());
                else if (path == "events") await Events(s);
                else if (path.StartsWith("day/") && DateTime.TryParseExact(path[4..], "yyyy-MM-dd", null, System.Globalization.DateTimeStyles.None, out var day)) await Reply(s, 200, "application/json", DayData(day));
                else if (path.StartsWith("icon/") && long.TryParse(path[5..], out long app))
                {
                    string? png;
                    lock (gate) png = Icons.File(dir, app, store.AppPath(app));
                    await Reply(s, png == null ? 404 : 200, "image/png", png == null ? [] : await File.ReadAllBytesAsync(png), "max-age=86400");
                }
                else if (path.StartsWith("photo/") && IsPhoto(path[6..]) && File.Exists(PhotoFile(path[6..]))) await Reply(s, 200, "image/jpeg", await File.ReadAllBytesAsync(PhotoFile(path[6..])), "max-age=86400");
                else await Reply(s, 404, "text/plain", []);
            }
            catch (Exception e) when (e is IOException or SocketException or ObjectDisposedException) { } // el navegador cerró la conexión
            catch (Exception e) { Program.Log(e); }
    }

    /// <summary>La página no puede cargar ni enviar nada fuera de esta dirección local.</summary>
    const string Policy = "default-src 'none'; script-src 'unsafe-inline'; style-src 'unsafe-inline'; img-src 'self' data: blob:; font-src data:; connect-src 'self'; form-action 'none'; base-uri 'none'; frame-ancestors 'none'";

    static async Task Reply(NetworkStream s, int code, string type, byte[] body, string cache = "no-store")
    {
        await s.WriteAsync(Encoding.ASCII.GetBytes($"HTTP/1.1 {code} X\r\nContent-Type: {type}\r\nContent-Length: {body.Length}\r\nCache-Control: {cache}\r\nX-Content-Type-Options: nosniff\r\nContent-Security-Policy: {Policy}\r\nReferrer-Policy: no-referrer\r\nConnection: close\r\n\r\n"));
        await s.WriteAsync(body);
    }

    /// <summary>Mantiene abierta la página: avisa cuando cambian los datos y permite saber cuándo se cerró.</summary>
    static async Task Events(NetworkStream s)
    {
        Interlocked.Increment(ref viewers);
        try
        {
            await s.WriteAsync("HTTP/1.1 200 X\r\nContent-Type: text/event-stream\r\nCache-Control: no-store\r\nConnection: close\r\n\r\n"u8.ToArray());
            long version = -1;
            while (true)
            {
                long v;
                lock (gate) v = store.Version();
                await s.WriteAsync(v != version && version != -1 ? "data: x\n\n"u8.ToArray() : ":\n\n"u8.ToArray());
                version = v;
                await Task.Delay(1000);
            }
        }
        finally
        {
            Interlocked.Exchange(ref lastSeen, Environment.TickCount64);
            Interlocked.Decrement(ref viewers);
        }
    }

    static int Command(string path, string body)
    {
        lock (gate) if (Cloud.Needed(store)) return 403;
        switch (path)
        {
            case "goal" when int.TryParse(body, out int g) && g is >= 1 and <= 100:
                lock (gate) store.Set("goal", body);
                return 200;
            case "theme" when body is "dark" or "light":
                lock (gate) store.Set("theme", body);
                Host.SetTheme(body == "dark");
                return 200;
            case "card" when body is "orbit" or "relief" or "stamp":
            case "cardseen" when DateOnly.TryParseExact(body, "yyyy-MM-dd", out _):
                lock (gate) store.Set(path, body);
                return 200;
            case "recap" when Recap.Valid(body):
            case "recapseen" when DateOnly.TryParseExact(body, "yyyy-MM-dd", out _):
            case "recapshow" or "aimshow" when body.Length == 0:
                lock (gate) store.Set(path, body);
                return 200;
            // Lo que no toca la sesión en curso se guarda directamente.
            case "postadd" when body.Length <= MaxPost + MaxNames && body.Split('|', 2) is [var photo, var post] && (photo.Length == 0 || Store.ArePhotos(photo)) && (photo.Length > 0 || post.Trim().Length > 0):
                lock (gate) store.AddPost(Program.Now, post.Trim(), photo);
                return 200;
            case "posttext" or "postimage" or "postlike" or "posthide" or "comment" when body.Length <= MaxPost + MaxNames && body.Split('|', 2) is [var target, var value]:
                lock (gate) return ChangePost(path, target, value.Trim());
            case "commentdel" when long.TryParse(body, out long comment):
                lock (gate) if (store.Post(comment) is { Parent: not 0 }) store.DeletePost(comment);
                return 200;
            case "moneyadd" when Money.Read(body) is { } entry:
                lock (gate) store.AddMoney(entry, Program.Now);
                return 200;
            case "moneydel" when long.TryParse(body, out long spent):
                lock (gate) store.DeleteMoney(spent);
                return 200;
            case "habitadd" when Habits.Read(body) is { } fresh:
                lock (gate) store.AddHabit(fresh, Program.Now);
                return 200;
            case "habitedit" when body.Split('\n', 2) is [var of, var rest] && long.TryParse(of, out long edited) && Habits.Read(rest) is { } changed:
                lock (gate) store.SetHabit(edited, changed);
                return 200;
            case "habitmark" when Habits.ReadMark(body, DateTime.Now) is { } mark:
                lock (gate) store.MarkHabit(mark.id, mark.day, mark.on);
                return 200;
            case "habitcount" when Habits.ReadCount(body, DateTime.Now) is { } made:
                lock (gate) store.CountHabit(made.id, made.day, made.count, made.add);
                return 200;
            case "habitarchive" when body.Split('|') is [var of, "0" or "1"] && long.TryParse(of, out long kept):
                lock (gate) store.SetHabitArchived(kept, body.EndsWith('1'));
                return 200;
            case "habitdel" when long.TryParse(body, out long gone): // solo los archivados
                lock (gate) if (store.HabitRows().Exists(h => h.Id == gone && h.Archived)) store.DeleteHabit(gone);
                return 200;
            case "aimadd" when Aims.Read(body) is { } aim:
                lock (gate) store.AddAim(aim.aim, aim.steps, Program.Now);
                return 200;
            case "aimedit" when body.Split('\n', 2) is [var of, var rest] && long.TryParse(of, out long redone) && Aims.Read(rest) is { } aim:
                lock (gate) store.SetAim(redone, aim.aim, aim.steps);
                return 200;
            case "aimvalue" when Aims.ReadValue(body) is { } noted:
                lock (gate) store.SetStepValue(noted.id, noted.value, noted.add);
                return 200;
            case "aimstate" when body.Split('|') is [var of, "0" or "1" or "2"] && long.TryParse(of, out long moved):
                lock (gate) return store.SetAimState(moved, (AimState)(body[^1] - '0')) ? 200 : 409;
            case "aimreview" when body.Split('|') is [var of, "0" or "1" or "2" or "3"] && long.TryParse(of, out long viewed):
                lock (gate) store.SetAimReviewed(viewed, Habits.Key(DateTime.Now), body[^1] - '0');
                return 200;
            case "aimseen" when body.Split('|') is [var of, var n] && long.TryParse(of, out long cheered) && int.TryParse(n, out int steps) && steps is >= 0 and <= Aims.MaxSteps:
                lock (gate) store.SetAimSeen(cheered, steps);
                return 200;
            case "aimdel" when long.TryParse(body, out long dropped): // las activas no
                lock (gate) if (store.AimRows().Exists(a => a.Id == dropped && a.State != AimState.Active)) store.DeleteAim(dropped);
                return 200;
            case "moneyhide" when body is "0" or "1":
                lock (gate) store.Set(path, body);
                return 200;
            case "profile" when body.Split('\n') is { Length: 6 } fields && fields.All(x => x.Length <= 160) && fields[0].Trim().Length is > 0 and <= 40:
                lock (gate)
                    foreach (var (key, value) in ((string[])["name", "bio", "instagram", "linkedin", "github", "web"]).Zip(fields)) store.Set(key, value.Trim());
                return 200;
            case "photo" or "banner" when body.Length == 0 || IsPhoto(body):
                lock (gate)
                {
                    DeletePhoto(store.Get(path) ?? "");
                    store.Set(path, body);
                }
                return 200;
            case "appkind" when body.Split('|') is [var a, var k] && long.TryParse(a, out long app) && int.TryParse(k, out int kind) && kind is >= 0 and <= 2:
                lock (gate) store.SetKind(app, (AppKind)kind);
                return 200;
            case "projectgoal" when body.Split('|') is [var p, var h] && long.TryParse(p, out long project) && int.TryParse(h, out int hours) && hours is >= 0 and <= 100:
                lock (gate) store.SetGoal(project, hours);
                return 200;
            case "start" or "pomodoroset" or "assign" or "taskproject" or "taskadd" or "taskdone" or "taskundo" or "taskdel" or "projectadd" or "projectname" or "projectdel" when body.Length > 400: return 400;
            case "start" or "stop" or "pause" or "resume" or "pomodoroset" or "cutgo" or "cutno" or "update" or "taskadd" or "taskdone" or "taskundo" or "taskdel" or "taskproject" or "assign" or "projectadd" or "projectname" or "projectdel":
                int sent = Sys.Send(dir, path + "|" + body);
                if (path == "stop") readNow.Set(); // sus commits, sin esperar al minuto
                return sent switch { 1 => 200, 2 => 202, 3 => 409, _ => 503 };
        }
        return 400;
    }

    /// <summary>Avisos en el teléfono. Hablan con ntfy, así que no retienen la base de la ventana.</summary>
    static int Telephone(string path)
    {
        string topic;
        lock (gate)
        {
            if (Cloud.Needed(store)) return 403;
            if (path == "phoneon")
            {
                if (store.Get("phone_topic") is not { Length: > 0 }) store.Set("phone_topic", Phone.NewTopic());
                store.Set("phone_on", "1");
                return 200;
            }
            topic = store.Get("phone_topic") ?? "";
            if (path == "phoneoff") store.Set("phone_on", "0");
        }
        try
        {
            if (path == "phoneoff") _ = Task.Run(() =>
            {
                try { Phone.Alone(dir, new Phone().Sync); } // cancela lo que estuviera programado
                catch (Exception e) { Program.Log(e); }
            });
            else if (path == "phonetest" && topic.Length > 0) new Phone().Test(topic);
            else return 400;
            return 200;
        }
        catch (CloudException e)
        {
            if (e.Code != 503) Program.Log(e);
            return e.Code;
        }
    }

    /// <summary>Las carpetas de las que se leen los commits. 202: no eligió ninguna; 409: no tiene repositorios.</summary>
    static int Repos(string path, string body)
    {
        lock (gate) if (Cloud.Needed(store)) return 403;
        switch (path)
        {
            case "repoadd": // sin carpeta, la elige en el diálogo del sistema
                string? folder = body.Length > 0 ? body : Host.PickFolder();
                if (folder == null) return 202;
                if (!Path.IsPathFullyQualified(folder)) return 400;
                using (var own = new Store(Path.Combine(dir, "rastro.db")))
                {
                    if (!Commits.Add(own, folder)) return 409;
                    Commits.Update(own, Program.Log);
                }
                return 200;
            case "repodel":
                using (var own = new Store(Path.Combine(dir, "rastro.db"))) Commits.Remove(own, body);
                return 200;
            case "repono": // no los quiere
                lock (gate) if (store.Get("repos") == null) store.Set("repos", "");
                return 200;
        }
        return 400;
    }

    // --- Feed: las fotos se guardan reducidas en la carpeta "fotos" ---

    const int MaxPost = 4000, MaxPhoto = 8 << 20, MaxNames = 40 * Store.MaxPhotos;

    static bool IsPhoto(string name) => Store.IsPhoto(name);
    static string PhotoFile(string name) => Path.Combine(dir, "fotos", name + ".jpg");
    static void DeletePhoto(string name) { if (IsPhoto(name)) File.Delete(PhotoFile(name)); }

    /// <summary>target: "s" y el número de una sesión, o "p" y el de una publicación libre.</summary>
    static int ChangePost(string what, string target, string value)
    {
        if (target.Length < 2 || !long.TryParse(target[1..], out long id)) return 400;
        if (target[0] == 's') id = store.SessionPost(id, Program.Now);
        if (store.Post(id) is not { Parent: 0 } post) return 400;
        switch (what)
        {
            case "posttext":
                if (value.Length == 0 && post is { Session: 0, Photos: [] }) return 400; // quedaría vacía
                store.SetPostText(id, value);
                break;
            case "postimage" when value.Length == 0 ? post.Session != 0 || post.Text.Length > 0 : Store.ArePhotos(value):
                store.SetPostImage(id, value);
                foreach (string gone in post.Photos.Except(value.Split(','))) DeletePhoto(gone);
                break;
            case "postlike": store.SetPostLiked(id, value == "1"); break;
            case "posthide": store.SetPostHidden(id, value == "1"); break;
            case "comment" when value.Length > 0: store.AddPost(Program.Now, value, parent: id); break;
            default: return 400;
        }
        return 200;
    }

    /// <summary>Las publicaciones borradas se conservan mientras la ventana está abierta, para poder deshacer.</summary>
    static void Purge()
    {
        foreach (var p in store.Posts().Where(p => p is { Hidden: true, Session: 0 }))
        {
            foreach (string photo in p.Photos) DeletePhoto(photo);
            store.DeletePost(p.Id);
        }
    }

    static byte[] Page()
    {
        static string Logo(string name)
        {
            using var l = typeof(AppWindow).Assembly.GetManifestResourceStream(name + ".svg")!;
            var svg = new byte[l.Length];
            l.ReadExactly(svg);
            return $"{name}:\"data:image/svg+xml;base64,{Convert.ToBase64String(svg)}\"";
        }
        using var s = typeof(AppWindow).Assembly.GetManifestResourceStream("ventana.html")!;
        var b = new byte[s.Length];
        s.ReadExactly(b);
        using var f = typeof(AppWindow).Assembly.GetManifestResourceStream("DMSans.woff2")!;
        var font = new byte[f.Length];
        f.ReadExactly(font);
        return Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(b).Replace("/*FONT*/", $"@font-face{{font-family:\"DM Sans\";font-weight:400 600;src:url(data:font/woff2;base64,{Convert.ToBase64String(font)}) format(\"woff2\")}}").Replace("{LOGOS}", $"{{ {Logo("claude")}, {Logo("codex")} }}").Replace("{VERSION}", typeof(AppWindow).Assembly.GetName().Version!.ToString(3)));
    }

    static byte[] DayData(DateTime day)
    {
        lock (gate) return Summary.Day(store, day);
    }

    static byte[] Data()
    {
        lock (gate) return Summary.Build(store, DateTime.Now);
    }
}
