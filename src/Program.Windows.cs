using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using Microsoft.Win32;

namespace Rastro;

static unsafe partial class Program
{
    public const string Class = "RastroOculta";
    const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    const uint ShowReport = Native.WM_APP + 2;

    static nint window, titleHook;
    static bool closing;
    static uint hookedThread, taskbarCreated;

    static string DataDir => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Rastro");

    static void Prepare() { }

    static void Start(string id)
    {
        CreateWindow(id);
        tray = new Tray(window);
        tray.Show(Tip(), Paused);
        Native.WTSRegisterSessionNotification(window, 0);
        Native.SetWinEventHook(3, 3, 0, &OnWinEvent, 0, 0, 0); // EVENT_SYSTEM_FOREGROUND
    }

    static void Loop()
    {
        Native.MSG m;
        while (Native.GetMessageW(&m, 0, 0, 0) > 0) { Native.TranslateMessage(&m); Native.DispatchMessageW(&m); }
    }

    static void Exit() => Native.DestroyWindow(window);
    static void Timer(int id, int ms) => Native.SetTimer(window, id, (uint)ms, 0);
    static void StopTimer(int id) => Native.KillTimer(window, id);
    static nint Front() => Native.GetForegroundWindow();

    static nint ringing;

    /// <summary>Suena sin esperar a que termine. Si no se puede, el sonido de aviso de Windows.</summary>
    static void Ring(byte[] wav)
    {
        Native.PlaySoundW(0, 0, 0); // suelta el anterior antes de liberar su memoria
        Marshal.FreeHGlobal(ringing);
        ringing = Marshal.AllocHGlobal(wav.Length); // Windows lo lee mientras suena
        Marshal.Copy(wav, 0, ringing, wav.Length);
        if (Native.PlaySoundW(ringing, 0, 0x7 /* en memoria, sin esperar y sin otro de repuesto */) == 0) Native.MessageBeep(0x40);
    }

    static void Notify(string title, string text) => tray.Notify(title, text, Paused);

    static void ShowOther(string id)
    {
        nint other = Native.FindWindowW(Class, id);
        if (other != 0) Native.PostMessageW(other, ShowReport, 0, 0);
    }

    /// <summary>El instalador cierra Rastro, se copia encima y lo vuelve a abrir.</summary>
    static void Install(string file) => Native.ShellExecuteW(0, "open", file, "/VERYSILENT /SUPPRESSMSGBOXES /NORESTART /ACTUALIZAR=1", null, 1);

    /// <summary>Algo pide que la pantalla siga encendida, como un video.</summary>
    static bool KeepsDisplayOn()
    {
        uint flags = 0;
        return Native.CallNtPowerInformation(16 /* SystemExecutionState */, 0, 0, &flags, 4) == 0 && (flags & 2 /* ES_DISPLAY_REQUIRED */) != 0;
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
        using var done = new ManualResetEvent(false); // propio: con el de cerrar, el primero en terminar cortaría a los demás
        int code = 0;
        var work = new Thread(() =>
        {
            try { what(); }
            catch (CloudException e) when (e.Code == 503) { } // sin internet: se intenta de nuevo más tarde
            catch (Exception e) { Log(e); code = 1; }
            done.Set();
        }) { IsBackground = true };
        work.Start();
        WaitHandle.WaitAny([quit, done]);
        return code;
    }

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
                case Native.WM_TIMER when w == RecheckTimer: StopTimer(RecheckTimer); Refresh(); return 0;
                case Native.WM_TIMER when w == PomodoroTimer: SyncPomodoro(); return 0;
                case Native.WM_TIMER when w == AlarmTimer: Alarm(); return 0;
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
                    else if ((uint)l == 0x405 /* NIN_BALLOONUSERCLICK: pulsó la notificación */ && toast is "recap" or "aims") Act(toast, "");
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
                Timer(RecheckTimer, 100);
        }
        catch (Exception e) { Log(e); }
    }

    static void WatchTitle(nint h)
    {
        uint pid = 0, thread = h == 0 ? 0 : Native.GetWindowThreadProcessId(h, &pid);
        if (thread == hookedThread) return;
        if (titleHook != 0) Native.UnhookWinEvent(titleHook);
        titleHook = thread == 0 ? 0 : Native.SetWinEventHook(0x800C, 0x800C, 0, &OnWinEvent, pid, thread, 0); // EVENT_OBJECT_NAMECHANGE
        hookedThread = thread;
    }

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
}
