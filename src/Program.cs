using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using Microsoft.Win32;

namespace Rastro;

static unsafe class Program
{
    public const string Class = "RastroOculta";
    const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    const uint ShowReport = Native.WM_APP + 2;
    const nint MainTimer = 1, RecheckTimer = 2, PomodoroTimer = 3;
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
    static nint window, titleHook;
    static bool closing;
    static uint hookedThread, taskbarCreated;
    static int ticks;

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

        int d = Array.IndexOf(args, "--data");
        dir = Path.TrimEndingDirectorySeparator(Path.GetFullPath(d >= 0 && d + 1 < args.Length ? args[d + 1]
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Rastro")));
        bool own = d < 0 || !Directory.Exists(dir); // una carpeta ajena que ya existía conserva sus permisos
        Directory.CreateDirectory(dir);
        if (own) Lock();

        if (args.Contains("--report")) // proceso aparte: su memoria se libera al terminar
        {
            try
            {
                string file;
                using (var s = new Store(Path.Combine(dir, "rastro.db"))) file = Report.Write(s, dir, DateTime.Now);
                if (!args.Contains("--no-open")) Native.ShellExecuteW(0, "open", file, null, null, 1);
                return 0;
            }
            catch (Exception e) { Log(e); return 1; }
        }

        if (args.Contains("--sync")) return Once(() => new Cloud(dir, Log).Sync());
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
        using var single = new Mutex(true, @"Local\Rastro:" + id.Replace('\\', '/'), out bool first);
        if (!first) // ya está abierta: que muestre la ventana
        {
            nint other = Native.FindWindowW(Class, id);
            if (other != 0) Native.PostMessageW(other, ShowReport, 0, 0);
            return 0;
        }

        try
        {
            store = new Store(Path.Combine(dir, "rastro.db"));
            LoadConfig();
            tracker = new Tracker(store);
            store.CloseSessions();
            pomodoro.Use(store.Get("pomodoro"));
            store.Set("pomodoro_now", ""); // pudo quedar de un cierre inesperado
            session = new Session(store);
            pill = new Pill(session, pomodoro, Projects, Today, () => store.Tasks(session.Id), (c, a) => Act(c, a), Log);
            CreateWindow(id);
            tray = new Tray(window);
            tray.Show(Tip(), Paused);
            Native.WTSRegisterSessionNotification(window, 0);
            Native.SetWinEventHook(3, 3, 0, &OnWinEvent, 0, 0, 0); // EVENT_SYSTEM_FOREGROUND
            Native.SetTimer(window, MainTimer, 15_000, 0);
            Refresh();
            pill.SetCut(store.Cut(Now));
            if (args.Contains("--open")) Do(Command.Open);
        }
        catch (Exception e) { Log(e); return 1; }

        Native.MSG m;
        while (Native.GetMessageW(&m, 0, 0, 0) > 0) { Native.TranslateMessage(&m); Native.DispatchMessageW(&m); }
        store.Dispose();
        return 0;
    }

    /// <summary>Deja la carpeta de datos solo para este usuario (y Windows y los administradores), sin heredar otros permisos.</summary>
    static void Lock()
    {
        try
        {
            var folder = new DirectoryInfo(dir);
            if (folder.GetAccessControl().AreAccessRulesProtected) return;
            var rules = new DirectorySecurity();
            rules.SetAccessRuleProtection(true, false);
            foreach (var who in (SecurityIdentifier[])[WindowsIdentity.GetCurrent().User!, new(WellKnownSidType.LocalSystemSid, null), new(WellKnownSidType.BuiltinAdministratorsSid, null)])
                rules.AddAccessRule(new(who, FileSystemRights.FullControl, InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None, AccessControlType.Allow));
            folder.SetAccessControl(rules);
        }
        catch (Exception e) { Log(e); }
    }

    const string QuitEvent = @"Local\RastroCerrar";

    /// <summary>Hace algo con internet una vez, en un proceso aparte como el reporte. Se corta si Rastro se está cerrando: lo que falte se hace la próxima vez.</summary>
    static int Once(Action what)
    {
        using var quit = new EventWaitHandle(false, EventResetMode.ManualReset, QuitEvent);
        int code = 0;
        var work = new Thread(() =>
        {
            try { what(); }
            catch (CloudException e) when (e.Code == 503) { } // sin internet: se intenta de nuevo más tarde
            catch (Exception e) { Log(e); code = 1; }
            quit.Set();
        }) { IsBackground = true };
        work.Start();
        quit.WaitOne();
        return code;
    }

    /// <summary>Solo con cuenta: sin ella, Rastro no se conecta a nada.</summary>
    static void StartSync()
    {
        if (Cloud.On(store)) Native.ShellExecuteW(0, "open", Environment.ProcessPath!, $"--sync --data \"{dir}\"", null, 0);
    }

    /// <summary>Busca una versión nueva. Como la sincronización, solo si alguna vez se entró con una cuenta.</summary>
    static void StartUpdate()
    {
        if (Update.Installed && store.Get("cloud_user") != null) Native.ShellExecuteW(0, "open", Environment.ProcessPath!, $"--update --data \"{dir}\"", null, 0);
    }

    static string NewVersion => store.Get("update") is { } v && Update.Newer(v, Update.Current) ? v : "";

    /// <summary>Cierra con normalidad los procesos de esta misma copia de Rastro. Devuelve 1 si alguno sigue abierto.</summary>
    static int Quit()
    {
        static bool Same(Process p)
        {
            try { return p.Id != Environment.ProcessId && string.Equals(p.MainModule?.FileName, Environment.ProcessPath, StringComparison.OrdinalIgnoreCase); }
            catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException) { return false; } // de otro usuario, o ya cerrado
        }
        using var quit = new EventWaitHandle(false, EventResetMode.ManualReset, QuitEvent);
        quit.Set();
        var open = Process.GetProcessesByName("Rastro").Where(Same).ToList();
        foreach (var cls in (string[])[Host.Class, Class])
            for (nint h = 0; (h = Native.FindWindowExW(0, h, cls, null)) != 0;)
            {
                uint pid;
                Native.GetWindowThreadProcessId(h, &pid);
                int owner = (int)pid;
                if (open.Any(p => p.Id == owner)) Native.PostMessageW(h, Native.WM_CLOSE, 0, 0);
            }
        return open.All(p => p.WaitForExit(10_000)) ? 0 : 1;
    }

    static void CreateWindow(string name)
    {
        nint inst = Native.GetModuleHandleW(0);
        fixed (char* cls = Class)
        {
            var c = new Native.WNDCLASSEX { cbSize = (uint)sizeof(Native.WNDCLASSEX), wndProc = &WndProc, instance = inst, className = cls };
            Native.RegisterClassExW(&c);
        }
        taskbarCreated = Native.RegisterWindowMessageW("TaskbarCreated");
        window = Native.CreateWindowExW(0, Class, name, 0, 0, 0, 0, 0, 0, 0, inst, 0);
        if (window == 0) throw new InvalidOperationException("No se pudo crear la ventana oculta");
    }

    [UnmanagedCallersOnly]
    static nint WndProc(nint h, uint msg, nint w, nint l)
    {
        try
        {
            switch (msg)
            {
                case Native.WM_TIMER when w == MainTimer: OnTick(); return 0;
                case Native.WM_TIMER when w == RecheckTimer: Native.KillTimer(h, RecheckTimer); Refresh(); return 0;
                case Native.WM_TIMER when w == PomodoroTimer: SyncPomodoro(); return 0;
                case Native.WM_WTSSESSION_CHANGE:
                    if (w is 7 or 2 or 4) { tracker.SetHold(Hold.Locked, true, Now); SyncSession(); } // bloqueo o desconexión
                    else if (w == 8) { tracker.SetHold(Hold.Locked, false, Now); Refresh(); }
                    return 0;
                case Native.WM_POWERBROADCAST:
                    if (w == 4) tracker.SetHold(Hold.Asleep, true, Now);
                    else if (w is 7 or 18) tracker.SetHold(Hold.Asleep, false, Now);
                    SyncSession();
                    return 1;
                case Tray.Message:
                    if ((uint)l == Native.WM_LBUTTONUP) Do(Command.Open);
                    else if ((uint)l == Native.WM_RBUTTONUP) Do(tray.Menu(Paused, Autostart, session.Active, NewVersion));
                    return 0;
                case ShowReport: Do(Command.Open); return 0;
                case Native.WM_COPYDATA:
                    var data = (Native.COPYDATASTRUCT*)l;
                    if (data->data != 1 || data->size > 2000) return 0;
                    var parts = new string((char*)data->ptr, 0, (int)data->size / 2).Split('|', 2);
                    return Act(parts[0], parts.Length > 1 ? parts[1] : "");
                case 0x1A when tray is { } t && t.ThemeChanged(): t.Update(Tip(), Paused); return 0; // WM_SETTINGCHANGE
                case Native.WM_CLOSE: Native.DestroyWindow(h); return 0;
                case Native.WM_ENDSESSION when w != 0:
                    if (session.Active) store.Set("cut", session.Id.ToString()); // la cortó Windows al apagarse, no el usuario
                    session.Stop(Now); tracker.Stop(Now); return 0;
                case Native.WM_DESTROY:
                    closing = true;
                    Native.PostQuitMessage(0);
                    tray.Remove();
                    session.Stop(Now);
                    tracker.Stop(Now);
                    return 0;
            }
            if (msg == taskbarCreated && msg != 0) { tray.Show(Tip(), Paused); return 0; } // el Explorador se reinició
        }
        catch (Exception e) { Log(e); }
        return Native.DefWindowProcW(h, msg, w, l);
    }

    [UnmanagedCallersOnly]
    static void OnWinEvent(nint hook, uint ev, nint hwnd, int obj, int child, uint thread, uint time)
    {
        if (closing) return; // aún llegan avisos con la base de datos ya cerrada
        try
        {
            if (ev == 3) Refresh();
            else if (obj == 0 && child == 0 && !tracker.TitlePending && hwnd == Native.GetForegroundWindow())
                Native.SetTimer(window, RecheckTimer, 100, 0);
        }
        catch (Exception e) { Log(e); }
    }

    /// <summary>Lee la ventana al frente y se la pasa al Tracker.</summary>
    static void Refresh()
    {
        nint h = Native.GetForegroundWindow();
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
        if (tracker.TitlePending || retry) Native.SetTimer(window, RecheckTimer, 2000, 0);
    }

    static void WatchTitle(nint h)
    {
        uint pid = 0, thread = h == 0 ? 0 : Native.GetWindowThreadProcessId(h, &pid);
        if (thread == hookedThread) return;
        if (titleHook != 0) Native.UnhookWinEvent(titleHook);
        titleHook = thread == 0 ? 0 : Native.SetWinEventHook(0x800C, 0x800C, 0, &OnWinEvent, pid, thread, 0); // EVENT_OBJECT_NAMECHANGE
        hookedThread = thread;
    }

    static void OnTick()
    {
        uint flags = 0;
        bool display = Native.CallNtPowerInformation(16 /* SystemExecutionState */, 0, 0, &flags, 4) == 0 && (flags & 2 /* ES_DISPLAY_REQUIRED */) != 0;
        tracker.Tick(Now, LastInput(), display);
        Refresh();
        SyncPomodoro();
        pill?.Refresh();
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
            Native.MessageBeep(0x40); // el sonido de aviso de Windows
            pill?.Reveal();
            if (session.State == SessionState.Running) SyncSession(); // terminó el descanso, pero quizá no hay nadie
        }
        if (pomodoro.On && (pomodoro.Break || session.State == SessionState.Running))
            Native.SetTimer(window, PomodoroTimer, (uint)pomodoro.Left(session, Now) + 20, 0);
        else Native.KillTimer(window, PomodoroTimer);

        // La ventana es otro proceso: se le deja la fase y lo que falta, solo cuando cambia algo que ella no puede contar.
        bool counting = pomodoro.Break || session.State == SessionState.Running;
        string phase = pomodoro.On ? $"{(pomodoro.Break ? 1 : 0)},{pomodoro.Round},{(counting ? 1 : 0)},{pomodoro.Length}" : "";
        if (phase == shared) return;
        shared = phase;
        store.Set("pomodoro_now", pomodoro.On ? $"{phase},{pomodoro.Left(session, Now)},{Now}" : "");
    }

    static string shared = "";

    /// <summary>Orden de la píldora, el menú o la ventana. 1: hecho; 2: sesión demasiado corta, descartada; 3: ya hay un proyecto con ese nombre.</summary>
    static int Act(string command, string arg)
    {
        int result = 1;
        switch (command)
        {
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
                // El instalador cierra Rastro, se copia encima y lo vuelve a abrir.
                Native.ShellExecuteW(0, "open", next.file, "/VERYSILENT /SUPPRESSMSGBOXES /NORESTART /ACTUALIZAR=1", null, 1);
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
            case "window": Do(Command.Open); break;
            case "project": session.SetProject(arg); break;
            case "assign": // sesión|proyecto: cambia el proyecto de una sesión, en curso o pasada
                var to = arg.Split('|', 2);
                if (to.Length < 2 || !long.TryParse(to[0], out long target)) return 0;
                if ((arg = OneLine(to[1], MaxProject)).Length > 0) arg = store.AddProject(arg, Now).name;
                if (session.Active && session.Id == target) session.SetProject(arg);
                else store.SetProject(target, arg);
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
        if (command is "start" or "stop" or "cutgo") pill?.Reveal();
        else if (command.StartsWith("task")) pill?.Refresh();
        else pill?.Update();
        return result;
    }

    static string OneLine(string s, int max)
    {
        s = string.Join(' ', s.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        return s.Length > max ? s[..max].TrimEnd() : s;
    }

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

    static bool FullScreen(nint h)
    {
        if (h == 0) return false;
        Native.RECT r;
        var m = new Native.MONITORINFO { cbSize = (uint)sizeof(Native.MONITORINFO) };
        if (Native.GetWindowRect(h, &r) == 0 || Native.GetMonitorInfoW(Native.MonitorFromWindow(h, 2), &m) == 0) return false;
        // Con la barra de tareas oculta, una ventana maximizada mide igual que una a pantalla completa; el marco las distingue.
        long style = Native.GetWindowLongPtrW(h, -16);
        if ((style & 0xC00000) == 0xC00000 || (style & 0x40000) != 0) return false;
        // El escritorio también ocupa toda la pantalla.
        return r.left <= m.monitor.left && r.top <= m.monitor.top && r.right >= m.monitor.right && r.bottom >= m.monitor.bottom && WindowInfo.IsApp(h);
    }

    static long LastInput()
    {
        var i = new Native.LASTINPUTINFO { cbSize = 8 };
        return Native.GetLastInputInfo(&i) == 0 ? Now : Now - (Native.GetTickCount() - i.dwTime);
    }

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
                Native.ShellExecuteW(0, "open", Environment.ProcessPath!, $"--window --data \"{dir}\"", null, 1);
                break;
            case Command.Update: Act("update", ""); break;
            case Command.Session: Act(session.Active ? "stop" : "start", ""); break;
            case Command.Report:
                tracker.Checkpoint(Now);
                Native.ShellExecuteW(0, "open", Environment.ProcessPath!, $"--report --data \"{dir}\"", null, 1);
                break;
            case Command.Pause:
                tracker.SetHold(Hold.Paused, !Paused, Now);
                tray.Update(Tip(), Paused);
                SyncSession();
                break;
            case Command.Autostart: Autostart = !Autostart; break;
            case Command.Folder: Native.ShellExecuteW(0, "open", dir, null, null, 1); break;
            case Command.Exit: Native.DestroyWindow(window); break;
        }
    }

    static bool Autostart
    {
        get
        {
            using var k = Registry.CurrentUser.OpenSubKey(RunKey);
            return k?.GetValue("Rastro") is string s && s == $"\"{Environment.ProcessPath}\"";
        }
        set
        {
            using var k = Registry.CurrentUser.CreateSubKey(RunKey);
            if (value) k.SetValue("Rastro", $"\"{Environment.ProcessPath}\"");
            else k.DeleteValue("Rastro", false);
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
