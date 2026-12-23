using Microsoft.Win32;

namespace Rastro;

sealed unsafe class Tray(nint hwnd)
{
    public const uint Message = Native.WM_APP + 1;
    readonly nint icon = Native.LoadImageW(Native.GetModuleHandleW(0), 32512, 1, Native.GetSystemMetrics(49), Native.GetSystemMetrics(50), 0);

    readonly nint big = Native.LoadImageW(Native.GetModuleHandleW(0), 32512, 1, Native.GetSystemMetrics(11), Native.GetSystemMetrics(12), 0);

    readonly Dictionary<string, nint> icons = [];
    bool light = LightTaskbar();

    public void Show(string tip, bool paused) { if (Send(0, tip, paused) == 0) Send(1, tip, paused); }
    public void Update(string tip, bool paused) => Send(1, tip, paused);
    public void Remove() => Send(2, "", false);

    /// <summary>Devuelve true si la barra de tareas cambió entre clara y oscura.</summary>
    public bool ThemeChanged()
    {
        bool now = LightTaskbar();
        if (now == light) return false;
        light = now;
        return true;
    }

    static bool LightTaskbar()
    {
        using var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
        return k?.GetValue("SystemUsesLightTheme") is 1;
    }

    // Negro sobre barra clara, blanco sobre barra oscura y atenuado en pausa. Cada uno se carga la primera vez que se usa.
    nint Icon(bool paused)
    {
        if (light && !paused) return icon;
        string name = paused ? light ? "pausa.ico" : "pausa-blanco.ico" : "blanco.ico";
        if (icons.TryGetValue(name, out nint found)) return found;
        using var s = typeof(Tray).Assembly.GetManifestResourceStream(name)!;
        var ico = new byte[s.Length];
        s.ReadExactly(ico);
        int want = Native.GetSystemMetrics(49), count = BitConverter.ToUInt16(ico, 4), entry = 6;
        while (ico[entry] < want && entry + 16 < 6 + 16 * count) entry += 16; // de menor a mayor
        nint h;
        fixed (byte* p = ico)
            h = Native.CreateIconFromResourceEx(p + BitConverter.ToUInt32(ico, entry + 12), BitConverter.ToUInt32(ico, entry + 8), 1, 0x30000, want, want, 0);
        return icons[name] = h == 0 ? icon : h;
    }

    /// <summary>Notificación de Windows, sin su sonido: Rastro pone el suyo.</summary>
    public void Notify(string title, string text, bool paused)
    {
        var d = Data(paused);
        d.uFlags = 0x10; // solo la notificación; el ícono se queda como está
        d.dwInfoFlags = 0x4 | 0x10 | 0x20; // con el ícono de Rastro, sin sonido y en grande
        d.hBalloonIcon = big;
        title.AsSpan(0, Math.Min(title.Length, 63)).CopyTo(new Span<char>(d.szInfoTitle, 64));
        text.AsSpan(0, Math.Min(text.Length, 255)).CopyTo(new Span<char>(d.szInfo, 256));
        Native.Shell_NotifyIconW(1, &d);
    }

    Native.NOTIFYICONDATA Data(bool paused) => new() { cbSize = (uint)sizeof(Native.NOTIFYICONDATA), hWnd = hwnd, uID = 1, uFlags = 7, uCallbackMessage = Message, hIcon = Icon(paused) };

    int Send(uint op, string tip, bool paused)
    {
        var d = Data(paused);
        tip.AsSpan(0, Math.Min(tip.Length, 127)).CopyTo(new Span<char>(d.szTip, 128));
        return Native.Shell_NotifyIconW(op, &d);
    }

    public Command Menu(bool paused, bool autostart, bool session, string update)
    {
        nint m = Native.CreatePopupMenu();
        Native.AppendMenuW(m, 0, (nint)Command.Open, "Abrir Rastro");
        Native.AppendMenuW(m, 0, (nint)Command.Session, session ? "Terminar sesión" : "Iniciar sesión");
        if (update.Length > 0) Native.AppendMenuW(m, session ? 1u : 0, (nint)Command.Update, session ? $"Actualizar a {update} (al terminar la sesión)" : $"Actualizar a {update}");
        Native.AppendMenuW(m, 0x800, 0, null);
        Native.AppendMenuW(m, 0, (nint)Command.Report, "Reporte del mes");
        Native.AppendMenuW(m, 0, (nint)Command.Pause, paused ? "Reanudar registro" : "Pausar registro");
        Native.AppendMenuW(m, 0x800, 0, null);
        Native.AppendMenuW(m, autostart ? 8u : 0, (nint)Command.Autostart, "Iniciar con Windows");
        Native.AppendMenuW(m, 0, (nint)Command.Folder, "Abrir carpeta de datos");
        Native.AppendMenuW(m, 0x800, 0, null);
        Native.AppendMenuW(m, 0, (nint)Command.Exit, "Salir");
        Native.POINT p;
        Native.GetCursorPos(&p);
        Native.SetForegroundWindow(hwnd); // sin esto el menú no se cierra al hacer clic fuera
        int cmd = Native.TrackPopupMenu(m, 0x182 /* clic derecho, sin aviso, devolver comando */, p.x, p.y, 0, hwnd, 0);
        Native.DestroyMenu(m);
        return (Command)cmd;
    }
}
