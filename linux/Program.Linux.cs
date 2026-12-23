using System.Runtime.InteropServices;

namespace Rastro;

static unsafe partial class Program
{
    const string Desktop = "rastro.desktop";

    static readonly Timers timers = new(id =>
    {
        if (id == MainTimer) OnTick();
        else if (id == RecheckTimer) { StopTimer(RecheckTimer); Refresh(); }
        else if (id == PomodoroTimer) SyncPomodoro();
        else if (id == AlarmTimer) Alarm();
    });
    static readonly List<IDisposable> signals = [];
    static nint sessionBus;
    static bool closing;

    static string DataDir => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolderOption.Create), "rastro");

    static void Prepare()
    {
        Gtk.g_setenv("GDK_SCALE", "1", 1); // la píldora se dibuja en píxeles reales y hace su propia cuenta de la escala
        Gtk.Init();
    }

    static void Start(string id)
    {
        X11.Start(Refresh, () => { if (!tracker.TitlePending) Timer(RecheckTimer, 100); });
        tray = new Tray(Do, () => (Paused, Autostart, session.Active, NewVersion));
        tray.Show(Tip(), Paused);
        Sys.Listen("Rastro", dir, text =>
        {
            if (text == "show") { Do(Command.Open); return 1; }
            if (text == "quit") { Exit(); return 1; }
            var parts = text.Split('|', 2);
            return parts[0].Length == 0 ? 0 : Act(parts[0], parts.Length > 1 ? parts[1] : "");
        });
        WatchSystem();
        foreach (var s in (PosixSignal[])[PosixSignal.SIGTERM, PosixSignal.SIGINT, PosixSignal.SIGHUP])
            signals.Add(PosixSignalRegistration.Create(s, c => { c.Cancel = true; Gtk.Invoke(() => { CutShort(); Exit(); }); }));
        if (Environment.GetEnvironmentVariable("XDG_SESSION_TYPE") == "wayland")
            Log(new PlatformNotSupportedException("Sesión Wayland: solo se ven las apps que usan X11. Para registrar todas, entra con una sesión X11."));
    }

    static void Loop() => Gtk.gtk_main();

    static void Exit()
    {
        if (closing) return;
        closing = true;
        tray.Remove();
        session.Stop(Now);
        tracker.Stop(Now);
        Gtk.gtk_main_quit();
    }

    /// <summary>El sistema cierra Rastro, no el usuario: la sesión se podrá seguir.</summary>
    static void CutShort() { if (session.Active) store.Set("cut", session.Id.ToString()); }

    static void Timer(int id, int ms) => timers.Set(id, ms);
    static void StopTimer(int id) => timers.Stop(id);
    static nint Front() => (nint)X11.Active();
    static void WatchTitle(nint h) => X11.Watch((nuint)h);
    static bool FullScreen(nint h) => WindowInfo.FullScreen(h);
    static long LastInput() => Now - X11.IdleTime();
    static void ShowOther(string id) => Sys.Send(dir, "show");

    // --- Actualizar ---

    static int installing;

    /// <summary>Instala en segundo plano y, si va bien, se vuelve a abrir con la versión nueva.</summary>
    static void Install(string file)
    {
        if (Interlocked.Exchange(ref installing, 1) != 0) return; // ya se está pidiendo la contraseña
        new Thread(() =>
        {
            try
            {
                if (Update.AppImage is { } own) Replace(own, file);
                else
                {
                    using var p = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("pkexec", [Sys.Self, "--install", dir]))!;
                    p.WaitForExit();
                    if (p.ExitCode is 126 or 127) return; // se canceló o la contraseña no valía
                    if (p.ExitCode != 0) throw new InvalidOperationException($"No se pudo instalar la versión nueva ({p.ExitCode})");
                }
                bool window = Sys.CloseWindow(dir);
                Sys.StartAfterExit(["--data", dir, .. window ? (string[])["--open"] : []]);
                Gtk.Invoke(() => { CutShort(); Exit(); });
            }
            catch (Exception e) { Log(e); }
            finally { installing = 0; }
        }) { IsBackground = true }.Start();
    }

    /// <summary>Pone la AppImage nueva en el sitio de la que se está usando, que sigue abierta hasta cerrarse.</summary>
    static void Replace(string own, string file)
    {
        own = File.ResolveLinkTarget(own, true)?.FullName ?? own;
        string next = own + ".nueva";
        try
        {
            File.Copy(file, next, true);
            File.SetUnixFileMode(next, File.GetUnixFileMode(own) | UnixFileMode.UserExecute);
            File.Move(next, own, true);
        }
        finally { File.Delete(next); }
    }

    /// <summary>La parte que corre como administrador, por pkexec. Copia lo descargado a una carpeta suya y solo instala si la firma vale.</summary>
    static int InstallAsRoot(string from)
    {
        if (!Environment.IsPrivilegedProcess || Update.Kind != "deb") return 2;
        var own = Directory.CreateTempSubdirectory("rastro-"); // solo la puede abrir quien la crea
        try
        {
            if (new Update(own.FullName).Take(from) is not { } next) return 3;
            var info = new System.Diagnostics.ProcessStartInfo("/usr/bin/apt-get", ["install", "-y", "-o", "DPkg::Lock::Timeout=60", next.file]);
            info.Environment["DEBIAN_FRONTEND"] = "noninteractive";
            using var p = System.Diagnostics.Process.Start(info)!;
            p.WaitForExit();
            return p.ExitCode == 0 ? 0 : 4;
        }
        catch (Exception e) { Console.Error.WriteLine(e.Message); return 5; }
        finally { own.Delete(true); }
    }

    /// <summary>Suena con el primer reproductor que haya; si no hay ninguno, el pitido del sistema.</summary>
    static void Ring(byte[] wav)
    {
        string file = Path.Combine(Sys.Runtime, "aviso.wav");
        File.WriteAllBytes(file, wav);
        foreach (string player in (string[])["/usr/bin/paplay", "/usr/bin/pw-play", "/usr/bin/aplay"])
            if (File.Exists(player) && Sys.Start(player, file)) return;
        if (File.Exists("/usr/bin/canberra-gtk-play")) Sys.Start("/usr/bin/canberra-gtk-play", "-f", file);
        else Gtk.gdk_display_beep(Gtk.gdk_display_get_default());
    }

    static void Notify(string title, string text)
    {
        if (File.Exists("/usr/bin/notify-send")) Sys.Start("/usr/bin/notify-send", "-a", "Rastro", "-i", "rastro", title, text);
    }

    /// <summary>Deja la carpeta de datos solo para este usuario.</summary>
    static void Lock()
    {
        try { File.SetUnixFileMode(dir, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log(e); }
    }

    /// <summary>Hace algo con internet una vez, en un proceso aparte.</summary>
    static int Once(Action what)
    {
        try { what(); return 0; }
        catch (CloudException e) when (e.Code == 503) { return 0; } // sin internet: se intenta de nuevo más tarde
        catch (Exception e) { Log(e); return 1; }
    }

    static int Quit() => Sys.QuitAll() ? 0 : 1;

    // --- Bloqueo, suspensión y apagado, por D-Bus ---

    static void WatchSystem()
    {
        nint e = 0;
        sessionBus = Gtk.g_bus_get_sync(2 /* sesión */, 0, &e);
        if (e != 0) { Gtk.g_error_free(e); e = 0; }
        if (sessionBus != 0)
        {
            Gtk.g_dbus_connection_set_exit_on_close(sessionBus, 0);
            // Cinnamon, GNOME, MATE y Xfce tienen cada uno su protector de pantalla, con el mismo aviso.
            foreach (var name in (string[])["org.cinnamon.ScreenSaver", "org.gnome.ScreenSaver", "org.mate.ScreenSaver", "org.xfce.ScreenSaver", "org.freedesktop.ScreenSaver"])
                Gtk.g_dbus_connection_signal_subscribe(sessionBus, null, name, "ActiveChanged", null, null, 0, &OnSignal, 1, 0);
        }
        nint system = Gtk.g_bus_get_sync(1, 0, &e);
        if (e != 0) Gtk.g_error_free(e);
        if (system == 0) return;
        Gtk.g_dbus_connection_set_exit_on_close(system, 0);
        Gtk.g_dbus_connection_signal_subscribe(system, "org.freedesktop.login1", "org.freedesktop.login1.Manager", "PrepareForSleep", null, null, 0, &OnSignal, 2, 0);
        Gtk.g_dbus_connection_signal_subscribe(system, "org.freedesktop.login1", "org.freedesktop.login1.Manager", "PrepareForShutdown", null, null, 0, &OnSignal, 3, 0);
    }

    [UnmanagedCallersOnly]
    static void OnSignal(nint bus, nint sender, nint path, nint iface, nint member, nint args, nint what)
    {
        if (closing) return;
        try
        {
            if (Gtk.Str(Gtk.g_variant_get_type_string(args)) != "(b)") return;
            nint first = Gtk.g_variant_get_child_value(args, 0);
            bool on = Gtk.g_variant_get_boolean(first) != 0;
            Gtk.g_variant_unref(first);
            if (what == 3)
            {
                if (!on) return;
                CutShort();
                session.Stop(Now);
                tracker.Stop(Now);
                return;
            }
            tracker.SetHold(what == 1 ? Hold.Locked : Hold.Asleep, on, Now);
            if (on) SyncSession();
            else Refresh();
        }
        catch (Exception e) { Log(e); }
    }

    /// <summary>Algo pide que la pantalla siga encendida, como un video. Lo sabe el gestor de sesión del escritorio.</summary>
    static bool KeepsDisplayOn()
    {
        if (sessionBus == 0) return false;
        nint e = 0, idle = Gtk.g_variant_new_uint32(8);
        nint r = Gtk.g_dbus_connection_call_sync(sessionBus, "org.gnome.SessionManager", "/org/gnome/SessionManager", "org.gnome.SessionManager", "IsInhibited", Gtk.g_variant_new_tuple(&idle, 1), 0, 1 /* sin iniciarlo */, 300, 0, &e);
        if (e != 0) Gtk.g_error_free(e);
        if (r == 0) return false;
        nint first = Gtk.g_variant_get_child_value(r, 0);
        bool on = Gtk.Str(Gtk.g_variant_get_type_string(first)) == "b" && Gtk.g_variant_get_boolean(first) != 0;
        Gtk.g_variant_unref(first);
        Gtk.g_variant_unref(r);
        return on;
    }

    // --- Iniciar con el sistema ---

    static string AutostartFile => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData, Environment.SpecialFolderOption.Create), "autostart", Desktop);

    static bool Autostart
    {
        get => File.Exists(AutostartFile) && File.ReadAllText(AutostartFile).Contains($"\nExec=\"{Sys.Self}\"\n");
        set
        {
            if (!value) { File.Delete(AutostartFile); return; }
            Directory.CreateDirectory(Path.GetDirectoryName(AutostartFile)!);
            File.WriteAllText(AutostartFile, $"[Desktop Entry]\nType=Application\nName=Rastro\nTryExec={Sys.Self}\nExec=\"{Sys.Self}\"\nIcon=rastro\nX-GNOME-Autostart-Delay=5\n");
        }
    }
}
