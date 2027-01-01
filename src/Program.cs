namespace Rastro;

enum Command { None, Open, Session, Report, Pause, Autostart, Folder, Exit, Update }

/// <summary>Lo común a todos los sistemas. Lo propio de cada uno está en Program.Windows.cs y en linux/Program.Linux.cs.</summary>
static partial class Program
{
    const int MainTimer = 1, RecheckTimer = 2, PomodoroTimer = 3, AlarmTimer = 4;
    public const int MaxTask = 120, MaxProject = 40;

    static string dir = "";
    static Store store = null!;
    static Tracker tracker = null!;
    static Tray tray = null!;
    static Session session = null!;
    static readonly Pomodoro pomodoro = new();
    static Pill? pill;
    static AppId? front;
    static Config config = null!;
    static DateTime configStamp;
    static int ticks;
    static readonly Distraction distraction = new();

    static string ConfigFile => Path.Combine(dir, "config.json");
    public static long Now => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

    [STAThread] // lo exige WebView2
    static int Main(string[] args)
    {
        // Los usa el instalador, antes de cambiar o quitar los archivos.
        if (args.Contains("--quit")) return Quit();
        if (args.Contains("--uninstall"))
        {
            if (Autostart) Autostart = false;
            return Quit();
        }

#if LINUX
        if (args is ["--install", var from]) return InstallAsRoot(from);
#endif

        int d = Array.IndexOf(args, "--data");
        dir = Path.TrimEndingDirectorySeparator(Path.GetFullPath(d >= 0 && d + 1 < args.Length ? args[d + 1]
            : DataDir));
        bool own = d < 0 || !Directory.Exists(dir); // una carpeta ajena que ya existía conserva sus permisos
        Directory.CreateDirectory(dir);
        if (own) Lock();

        if (args.Contains("--report")) // proceso aparte: su memoria se libera al terminar
        {
            try
            {
                string file;
                using (var s = new Store(Path.Combine(dir, "rastro.db"))) file = Report.Write(s, dir, DateTime.Now);
                if (!args.Contains("--no-open")) Sys.Open(file);
                return 0;
            }
            catch (Exception e) { Log(e); return 1; }
        }

        if (args.Contains("--sync")) return Once(() => new Cloud(dir, Log).Sync());
        if (args.Contains("--phone")) return Once(() => Phone.Alone(dir, new Phone().Sync));
        if (args.Contains("--update"))
            return Once(() =>
            {
                string ready = new Update(dir).Check();
                using var s = new Store(Path.Combine(dir, "rastro.db"));
                s.Set("update", ready);
            });

        if (args.Contains("--window"))
        {
            try { return AppWindow.Run(dir); }
            catch (Exception e) { Log(e); return 1; }
        }

        string id = dir.ToLowerInvariant();
        using var single = Sys.Single("Rastro", dir);
        if (single == null) { ShowOther(id); return 0; } // ya está abierta: que muestre la ventana

        try
        {
            Prepare();
            store = new Store(Path.Combine(dir, "rastro.db"));
            LoadConfig();
            tracker = new Tracker(store);
            store.CloseSessions();
            pomodoro.Use(store.Get("pomodoro"));
            store.Set("pomodoro_now", ""); // pudo quedar de un cierre inesperado
            session = new Session(store);
            sound.Saved = store.Get("sound") ?? "";
            pill = new Pill(session, pomodoro, Projects, Today, () => store.Tasks(session.Id), () => (store.MoneyOn(Money.Today), store.MoneySources(), store.Get("moneyhide") == "1"), (c, a) => Act(c, a), Log, sound);
            Start(id);
            Timer(MainTimer, 15_000);
            Refresh();
            SetRace();
            pill.SetCut(store.Cut(Now));
            if (args.Contains("--open")) Do(Command.Open);
        }
        catch (Exception e) { Log(e); return 1; }

        Loop();
        store.Dispose();
        return 0;
    }

    /// <summary>Solo con cuenta: sin ella, Rastro no se conecta a nada.</summary>
    static void StartSync()
    {
        if (Cloud.On(store)) Sys.Run($"--sync --data \"{dir}\"", false);
    }

    /// <summary>Busca una versión nueva. Como la sincronización, solo si alguna vez se entró con una cuenta.</summary>
    static void StartUpdate()
    {
        if (Update.Installed && store.Get("cloud_user") != null) Sys.Run($"--update --data \"{dir}\"", false);
    }

    static string NewVersion => store.Get("update") is { } v && Update.Newer(v, Update.Current) ? v : "";

    /// <summary>Lee la ventana al frente y se la pasa al Tracker.</summary>
    static void Refresh()
    {
        nint h = Front();
        WatchTitle(h);
        var (app, raw) = WindowInfo.Resolve(h);
        bool retry = app == null && h != 0 && tracker.Holding == Hold.None; // en apps de la Tienda la ventana interior puede tardar
        string title = "";
        if (app != null)
        {
            if (config.Excludes(app)) app = null;
            else title = config.Title(app, raw);
        }
        tracker.Focus(app, title, Now, LastInput());
        SyncSession();
        pill?.SetCovered(FullScreen(h));
        if (pill != null && session.Active)
        {
            if (app != front && app != null) pill.SetApp(Share(store.IdOf(app), app.Name, app.Path, 0));
            front = app;
        }
        bool counts = session.State == SessionState.Running && !pomodoro.Break;
        pill?.SetDistracted(distraction.See(counts ? session.Id : 0, counts && app != null && store.Kinds()[store.IdOf(app)] == AppKind.Distraction, Now));
        if (tracker.TitlePending || retry) Timer(RecheckTimer, 2000);
    }

    static void OnTick()
    {
        tracker.Tick(Now, LastInput(), KeepsDisplayOn());
        Refresh();
        SyncPomodoro();
        SyncRecap();
        SyncAims();
        pill?.Refresh();
        if (ticks % 40 == 0 || race?.Current(DateTime.Now) == false) SetRace(); // otra semana, o llegaron sesiones de otro PC
        if (ticks % 1440 == 8) StartUpdate(); // a los 2 min de abrir y cada 6 h
        if (++ticks % 4 != 0) return;

        if (File.GetLastWriteTimeUtc(ConfigFile) != configStamp) { LoadConfig(); tray.Update(Tip(), Paused); }
        tracker.Checkpoint(Now);
        session.Checkpoint(Now);
        if (ticks % 60 == 4) StartSync(); // al minuto de abrir y cada 15
        if (ticks % 40 == 0) GC.Collect(); // cada 10 min: .NET dejaría acumular varios MB antes de limpiar
        if (!session.Active) pill?.SetCut(store.Cut(Now)); // la oferta caduca
        if (tracker.Holding == Hold.None)
        {
            var n = DateTime.Now;
            store.AddOpenMinute(n.Year * 10000 + n.Month * 100 + n.Day, WindowInfo.OpenApps().Where(a => !config.Excludes(a)).DistinctBy(a => a.Key));
        }
    }

    static string toast = ""; // de qué fue la última notificación: al pulsar la del día se abre la repetición
    static long recapUntil;

    /// <summary>A la hora elegida avisa, una vez al día, de que ya se puede ver cómo fue. El de la píldora se quita solo a los 10 min.</summary>
    static void SyncRecap()
    {
        if (recapUntil != 0 && Now > recapUntil) HideRecap();
        var now = DateTime.Now;
        (long inside, long used) today = default;
        if (!Recap.Due(store.Get("recap"), store.Get("recapday"), now, session.Active || tracker.Idle || tracker.Holding is not (Hold.None or Hold.Paused), () => today = Totals(now.Date)) || Cloud.Needed(store)) return;
        string text = Recap.Say(today.inside, today.used);
        store.Set("recapday", Recap.Key(now));
        recapUntil = Now + 10 * 60_000;
        Notify("Tu día está listo", $"{text}. Míralo en 15 segundos.");
        toast = "recap";
        pill?.SetRecap(text);
    }

    /// <summary>Los domingos, a la hora del aviso del día y después de él, recuerda revisar las metas. No dice cuáles son.</summary>
    static void SyncAims()
    {
        var now = DateTime.Now;
        if (recapUntil != 0 || !Aims.NoticeDue(store.Get("recap"), store.Get("aimday"), now, session.Active || tracker.Idle || tracker.Holding is not (Hold.None or Hold.Paused))) return;
        if (!store.AimRows().Exists(a => Aims.ReviewDue(a, now)) || Cloud.Needed(store)) return;
        store.Set("aimday", Recap.Key(now));
        Notify("Revisa tus metas", "Un minuto para ver cómo fue la semana.");
        toast = "aims";
    }

    static void HideRecap()
    {
        recapUntil = 0;
        pill?.SetRecap(null);
    }

    static (long inside, long used) Totals(DateTime day)
    {
        tracker.Checkpoint(Now);
        long from = new DateTimeOffset(day).ToUnixTimeMilliseconds(), used = 0;
        store.EachSegment(from, (_, s, e) => used += e - Math.Max(s, from));
        return (store.Sessions(from).Sum(s => s.Parts.Sum(p => Math.Max(0, p.end - Math.Max(p.start, from)))), used);
    }

    static readonly Sound sound = new(Log);
    static Race? race;

    /// <summary>Contra qué semana se corre. Solo hay que calcularlo cuando cambian las sesiones guardadas.</summary>
    static void SetRace() => pill?.SetRace(race = Race.Build(store.Sessions(0), session.Id, DateTime.Now));

    /// <summary>La sesión se detiene sola cuando no estás y sigue cuando vuelves.</summary>
    static void SyncSession()
    {
        var before = session.State;
        if (before == SessionState.Ended) return;
        if (tracker.Holding != Hold.None) session.Away(Now);
        else if (tracker.Idle) session.Away(tracker.IdleFrom);
        else session.Back(Now);
        session.Tick(Now);
        if (session.State == before) return;
        SyncPomodoro();
        pill?.Update();
    }

    /// <summary>Pasa del trabajo al descanso y al revés, y se vuelve a llamar justo cuando termine la fase.</summary>
    static void SyncPomodoro()
    {
        if (pomodoro.Tick(session, Now))
        {
            var (title, text) = pomodoro.Notice(Now);
            rings = 0;
            Alarm();
            Notify(title, text);
            toast = "";
            pill?.SetNotice(true);
            if (session.State == SessionState.Running) SyncSession(); // terminó el descanso, pero quizá no hay nadie
        }
        if (pomodoro.On && (pomodoro.Break || session.State == SessionState.Running))
            Timer(PomodoroTimer, (int)pomodoro.Left(session, Now) + 20);
        else StopTimer(PomodoroTimer);

        // La ventana es otro proceso: se le deja la fase y lo que falta, solo cuando cambia algo que ella no puede contar.
        bool counting = pomodoro.Break || session.State == SessionState.Running;
        string phase = pomodoro.On ? $"{(pomodoro.Break ? 1 : 0)},{pomodoro.Round},{(counting ? 1 : 0)},{pomodoro.Length}" : "";
        if (phase == shared) return;
        shared = phase;
        store.Set("pomodoro_now", pomodoro.On ? $"{phase},{pomodoro.Left(session, Now)},{Now}" : "");
        SyncPhone();
    }

    static long breakEnd; // cuándo acaba el descanso en curso; 0 si no lo hay

    /// <summary>Pide el aviso del teléfono para el descanso que empieza, o lo cancela si se lo saltaron. Lo hace un proceso aparte.</summary>
    static void SyncPhone()
    {
        long end = pomodoro.Break ? Now + pomodoro.Left(session, Now) : 0, before = breakEnd;
        if (Math.Abs(end - before) < 1_000) return;
        breakEnd = end;
        if (!Phone.On(store)) return;
        bool finished = end == 0 && Now >= before - 500;
        if (finished && Phone.Planned(store, before)) return; // ntfy ya lo entrega
        if (!finished) store.Set("phone_want", end == 0 ? "" : $"{end},{pomodoro.Length / 60_000}");
        Sys.Run($"--phone --data \"{dir}\"", false);
    }

    static int rings;

    /// <summary>Repite la campana hasta 3 veces, por si no se oyó, mientras el aviso de la píldora siga sin atender.
    /// El de volver al trabajo se quita solo cuando ya estás de vuelta; el del descanso se queda hasta que lo toques.</summary>
    static void Alarm()
    {
        if (!pomodoro.On) { Quiet(); return; }
        if (rings++ < 3) Ring(Chime.Wav(pomodoro.Break));
        else if (pomodoro.Break) { StopTimer(AlarmTimer); return; }
        else if (session.State == SessionState.Running) { Quiet(); return; }
        Timer(AlarmTimer, 10_000);
    }

    static void Quiet()
    {
        StopTimer(AlarmTimer);
        pill?.SetNotice(false);
    }

    static string shared = "";

    /// <summary>Orden de la píldora, el menú o la ventana. 1: hecho; 2: sesión demasiado corta, descartada; 3: ya hay un proyecto con ese nombre.</summary>
    static int Act(string command, string arg)
    {
        int result = 1;
        Quiet(); // cualquier orden da por visto el aviso
        HideRecap();
        switch (command)
        {
            case "ok": break;
            case "recap":
                store.Set("recapshow", store.Get("recapday") ?? "");
                Do(Command.Open);
                break;
            case "aims":
                store.Set("aimshow", "1");
                Do(Command.Open);
                break;
            case "start":
                if (session.Active) break;
                if (Cloud.Needed(store)) { Do(Command.Open); return 1; } // la ventana pide la cuenta
                if (Paused) { tracker.SetHold(Hold.Paused, false, Now); tray.Update(Tip(), Paused); }
                Refresh();
                if ((arg = OneLine(arg, MaxProject)).Length > 0) arg = store.AddProject(arg, Now).name;
                session.Start(arg, Now);
                if (store.Get("pomodoro_on") == "1") pomodoro.Start(session, Now);
                front = null;
                Refresh();
                break;
            case "cutgo": // sigue la sesión que se cortó
                if (session.Active) break;
                if (Cloud.Needed(store)) { Do(Command.Open); return 1; }
                if (store.Cut(Now) is not { } cut) return 0;
                if (Paused) { tracker.SetHold(Hold.Paused, false, Now); tray.Update(Tip(), Paused); }
                Refresh();
                session.Continue(cut, Now);
                if (store.Get("pomodoro_on") == "1") pomodoro.Start(session, Now);
                front = null;
                Refresh();
                break;
            case "cutno": store.Set("cut", ""); break;
            case "update":
                if (session.Active || new Update(dir).Ready() is not { } next) return 0;
                Install(next.file);
                break;
            case "stop":
                tracker.Checkpoint(Now);
                if (session.Active)
                    if (session.Stop(Now)) StartSync();
                    else result = 2;
                break;
            case "pause": session.Pause(Now); break;
            case "resume": session.Resume(Now); break;
            case "pomodoro": // sin sesión, la inicia
                if (pomodoro.On) { pomodoro.Stop(session, Now); break; }
                if (!session.Active) Act("start", arg);
                pomodoro.Start(session, Now);
                break;
            case "pomodoroset": // encendido|trabajo,descanso,largo: desde la ventana. Vale para la sesión en curso y las siguientes
                var set = arg.Split('|', 2);
                if (set.Length < 2 || Pomodoro.Times(set[1]) == null) return 0;
                store.Set("pomodoro_on", set[0] == "1" ? "1" : "0");
                store.Set("pomodoro", set[1]);
                pomodoro.Use(set[1]);
                if (set[0] != "1") pomodoro.Stop(session, Now);
                else if (!pomodoro.On) pomodoro.Start(session, Now);
                break;
            case "sound": store.Set("sound", arg); break; // desde la píldora: lo elegido
            case "window": Do(Command.Open); break;
            case "project": session.SetProject(arg); break;
            case "assign": // sesión|proyecto: cambia el proyecto de una sesión, en curso o pasada
                var to = arg.Split('|', 2);
                if (to.Length < 2 || !long.TryParse(to[0], out long target)) return 0;
                if ((arg = OneLine(to[1], MaxProject)).Length > 0) arg = store.AddProject(arg, Now).name;
                if (session.Active && session.Id == target) session.SetProject(arg);
                else store.SetProject(target, arg);
                break;
            case "moneyadd": // día|céntimos|origen|nota
                if (Money.Read(arg) is not { } entry) return 0;
                store.AddMoney(entry, Now);
                break;
            case "taskadd":
                string[] line = arg.Split('\n', 2); // proyecto y texto
                if ((arg = OneLine(line[^1], MaxTask)).Length == 0) return 0;
                store.AddTask(arg, line.Length > 1 && OneLine(line[0], MaxProject) is { Length: > 0 } of ? store.AddProject(of, Now).name : "");
                break;
            case "taskproject":
                var move = arg.Split('|', 2);
                if (move.Length < 2 || !long.TryParse(move[0], out long moved)) return 0;
                store.SetTaskProject(moved, OneLine(move[1], MaxProject) is { Length: > 0 } name ? store.AddProject(name, Now).name : "");
                break;
            case "taskdone" when long.TryParse(arg, out long id): store.FinishTask(id, Now, session.Id); break;
            case "taskundo" when long.TryParse(arg, out long id): store.ReopenTask(id); break;
            case "taskdel" when long.TryParse(arg, out long id): store.DeleteTask(id); break;
            case "projectnew": // desde la píldora: crea o encuentra el proyecto y lo pone en la sesión
                if ((arg = OneLine(arg, MaxProject)).Length == 0) return 0;
                session.SetProject(store.AddProject(arg, Now).name);
                break;
            case "projectadd":
                if ((arg = OneLine(arg, MaxProject)).Length == 0) return 0;
                if (!store.AddProject(arg, Now).added) result = 3;
                break;
            case "projectname":
                var parts = arg.Split('|', 2);
                if (parts.Length < 2 || !long.TryParse(parts[0], out long project) || (arg = OneLine(parts[1], MaxProject)).Length == 0) return 0;
                if (store.RenameProject(project, arg) is not { } old) result = 3;
                else if (session.Active && session.Project == old) session.SetProject(arg);
                break;
            case "projectdel" when long.TryParse(arg, out long id): store.RemoveProject(id); break;
            default: return 0;
        }
        if (session.Active && store.Get("cut") is { Length: > 0 }) store.Set("cut", "");
        pill?.SetCut(session.Active ? null : store.Cut(Now));
        SyncPomodoro();
        if (command is "start" or "stop" or "cutgo") SetRace();
        if (command is "start" or "stop" or "cutgo") pill?.Reveal();
        else if (command.StartsWith("task") || command == "moneyadd") pill?.Refresh();
        else pill?.Update();
        return result;
    }

    static string OneLine(string s, int max) => Store.OneLine(s, max);

    static string[] Projects()
    {
        var list = store.RecentProjects(8);
        return session.Project.Length == 0 || list.Contains(session.Project) ? [.. list, ""] : [.. list, session.Project, ""];
    }

    /// <summary>Las apps más usadas hoy y qué parte del tiempo en la PC fue en sesión.</summary>
    static (double, List<Pill.AppShare>) Today()
    {
        tracker.Checkpoint(Now);
        session.Checkpoint(Now);
        long from = new DateTimeOffset(DateTime.Today).ToUnixTimeMilliseconds();
        var used = new Dictionary<long, long>();
        store.EachSegment(from, (app, s, e) => used[app] = used.GetValueOrDefault(app) + e - Math.Max(s, from));
        long inside = store.Sessions(from).Sum(s => s.Parts.Sum(p => Math.Max(0, p.end - Math.Max(p.start, from)))), total = Math.Max(1, Math.Max(inside, used.Values.Sum()));
        var names = store.Apps().ToDictionary(a => a.id, a => a.name);
        var kinds = store.Kinds();
        return ((double)inside / total, [.. used.Where(u => u.Value >= 60_000).OrderByDescending(u => u.Value).Take(3).Select(u => Share(u.Key, names[u.Key], store.AppPath(u.Key), (double)u.Value / total, u.Value) with { Kind = kinds[u.Key] })]);
    }

    static Pill.AppShare Share(long id, string name, string path, double share, long ms = 0) => new(id, name, Icons.File(dir, id, path), share, ms);

    static void LoadConfig()
    {
        config = Config.Load(ConfigFile);
        configStamp = File.GetLastWriteTimeUtc(ConfigFile);
    }

    static bool Paused => tracker.Holding.HasFlag(Hold.Paused);
    static string Tip() => Paused ? "Rastro: en pausa"
        : config.Broken ? "Rastro: config.json tiene un error; no se guardan títulos" : "Rastro: registrando";

    static void Do(Command c)
    {
        switch (c)
        {
            case Command.Open:
                tracker.Checkpoint(Now);
                session.Checkpoint(Now);
                Sys.Run($"--window --data \"{dir}\"");
                break;
            case Command.Update: Act("update", ""); break;
            case Command.Session: Act(session.Active ? "stop" : "start", ""); break;
            case Command.Report:
                tracker.Checkpoint(Now);
                Sys.Run($"--report --data \"{dir}\"");
                break;
            case Command.Pause:
                tracker.SetHold(Hold.Paused, !Paused, Now);
                tray.Update(Tip(), Paused);
                SyncSession();
                break;
            case Command.Autostart: Autostart = !Autostart; break;
            case Command.Folder: Sys.Open(dir); break;
            case Command.Exit: Exit(); break;
        }
    }

    public static void Log(Exception e)
    {
        try
        {
            string f = Path.Combine(dir, "errores.log");
            if (File.Exists(f) && new FileInfo(f).Length > 200_000) File.Delete(f);
            File.AppendAllText(f, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {e}\n");
        }
        catch { }
    }
}
