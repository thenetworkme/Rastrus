using System.Runtime.InteropServices;
using System.Text;

namespace Rastro;

/// <summary>Lo que se sabe de las otras ventanas. Usa su propia conexión con X11 y sigue el estándar EWMH, común a todos los escritorios.</summary>
static unsafe partial class X11
{
    const string X = "libX11.so.6";
    [LibraryImport(X)] private static partial nint XOpenDisplay(nint name);
    [LibraryImport(X)] private static partial nuint XDefaultRootWindow(nint d);
    [LibraryImport(X)] private static partial int XConnectionNumber(nint d);
    [LibraryImport(X, StringMarshalling = StringMarshalling.Utf8)] private static partial nuint XInternAtom(nint d, string name, int only);
    [LibraryImport(X)] private static partial int XGetWindowProperty(nint d, nuint w, nuint p, nint off, nint len, int del, nuint want, nuint* type, int* format, nuint* n, nuint* left, byte** data);
    [LibraryImport(X)] private static partial int XFree(void* p);
    [LibraryImport(X)] private static partial int XSelectInput(nint d, nuint w, nint mask);
    [LibraryImport(X)] private static partial int XPending(nint d);
    [LibraryImport(X)] private static partial int XEventsQueued(nint d, int mode);
    [LibraryImport(X)] private static partial int XNextEvent(nint d, Event* e);
    [LibraryImport(X)] private static partial int XSendEvent(nint d, nuint w, int propagate, nint mask, Event* e);
    [LibraryImport(X)] private static partial int XSetInputFocus(nint d, nuint w, int revert, nuint time);
    [LibraryImport(X)] private static partial int XGetInputFocus(nint d, nuint* w, int* revert);
    [LibraryImport(X)] private static partial int XFlush(nint d);
    [LibraryImport(X)] private static partial nint XSetErrorHandler(delegate* unmanaged<nint, nint, int> fn);
    [LibraryImport("libXss.so.1")] private static partial nint XScreenSaverAllocInfo();
    [LibraryImport("libXss.so.1")] private static partial int XScreenSaverQueryInfo(nint d, nuint w, Idle* info);

    [StructLayout(LayoutKind.Sequential)] struct Idle { public nuint window; public int state, kind; public nuint tilOrSince, idle, mask; }

    /// <summary>XEvent mide 192 bytes; aquí solo los campos que se usan de PropertyNotify y ClientMessage.</summary>
    [StructLayout(LayoutKind.Explicit, Size = 192)]
    struct Event
    {
        [FieldOffset(0)] public int type;
        [FieldOffset(32)] public nuint window;
        [FieldOffset(40)] public nuint atom;
        [FieldOffset(48)] public int format;
        [FieldOffset(56)] public fixed long data[5];
    }

    const nint PropertyChange = 1 << 22;

    static nint display;
    static nuint root, watched;
    static readonly Dictionary<string, nuint> atoms = [];
    static Action front = () => { }, title = () => { };
    static bool queued;

    static nuint Atom(string name) => atoms.TryGetValue(name, out var a) ? a : atoms[name] = XInternAtom(display, name, 0);

    /// <summary>front: cambió la ventana activa o su estado. title: cambió su título.</summary>
    public static void Start(Action onFront, Action onTitle)
    {
        (front, title) = (onFront, onTitle);
        display = XOpenDisplay(0);
        if (display == 0) throw new InvalidOperationException("No se pudo conectar con X11");
        XSetErrorHandler(&OnError); // una ventana puede cerrarse mientras se le pregunta; el error de fábrica cerraría Rastro
        root = XDefaultRootWindow(display);
        XSelectInput(display, root, PropertyChange);
        XFlush(display);
        Gtk.g_unix_fd_add(XConnectionNumber(display), 1 /* hay datos */, &OnData, 0);
    }

    [UnmanagedCallersOnly] static int OnError(nint d, nint e) => 0;

    [UnmanagedCallersOnly] static int OnData(int fd, int condition, nint _) { Drain(); return 1; }
    [UnmanagedCallersOnly] static int OnQueued(nint _) { queued = false; Drain(); return 0; }

    static void Drain()
    {
        try
        {
            bool changed = false, named = false;
            Event e;
            while (XPending(display) > 0)
            {
                XNextEvent(display, &e);
                if (e.type != 28 /* PropertyNotify */) continue;
                if (e.window == root) changed |= e.atom == Atom("_NET_ACTIVE_WINDOW");
                else if (e.window != watched) continue;
                else if (e.atom == Atom("_NET_WM_STATE")) changed = true;
                else named |= e.atom == Atom("_NET_WM_NAME") || e.atom == Atom("WM_NAME");
            }
            if (changed) front();
            else if (named) title();
        }
        catch (Exception x) { Program.Log(x); }
    }

    /// <summary>Al preguntar algo pueden llegar avisos que ya no despiertan a GLib: se atienden en cuanto se pueda.</summary>
    static void Requeue()
    {
        if (queued || XEventsQueued(display, 0) == 0) return;
        queued = true;
        Gtk.g_idle_add(&OnQueued, 0);
    }

    static byte[] Property(nuint w, string name, out int format)
    {
        nuint type, n, left;
        int f;
        byte* data = null;
        format = 0;
        if (w == 0 || XGetWindowProperty(display, w, Atom(name), 0, 4096, 0, 0, &type, &f, &n, &left, &data) != 0 || data == null) { Requeue(); return []; }
        // Los valores de 32 bits llegan como "long", de 8 bytes.
        var r = new Span<byte>(data, (int)n * (f == 32 ? 8 : f / 8)).ToArray();
        XFree(data);
        format = f;
        Requeue();
        return r;
    }

    static nuint[] Longs(nuint w, string name) => Property(w, name, out int f) is var b && f == 32 ? MemoryMarshal.Cast<byte, nuint>(b).ToArray() : [];

    public static nuint Active() => Longs(root, "_NET_ACTIVE_WINDOW") is [var w, ..] ? w : 0;
    public static nuint[] Windows() => Longs(root, "_NET_CLIENT_LIST");
    public static bool Has(nuint w, string property, string value) => Longs(w, property).Contains(Atom(value));
    public static int Pid(nuint w) => Longs(w, "_NET_WM_PID") is [var p, ..] ? (int)p : 0;

    public static string Title(nuint w)
    {
        var b = Property(w, "_NET_WM_NAME", out _);
        return b.Length > 0 ? Encoding.UTF8.GetString(b) : Encoding.Latin1.GetString(Property(w, "WM_NAME", out _));
    }

    /// <summary>Nombre y clase de WM_CLASS.</summary>
    public static (string name, string cls) Class(nuint w)
    {
        var p = Encoding.UTF8.GetString(Property(w, "WM_CLASS", out _)).Split('\0');
        return (p[0], p.Length > 1 ? p[1] : "");
    }

    /// <summary>Avisa de los cambios de título de esta ventana, y deja de avisar de la anterior.</summary>
    public static void Watch(nuint w)
    {
        if (w == watched) return;
        if (watched != 0) XSelectInput(display, watched, 0);
        watched = w;
        if (w != 0) XSelectInput(display, w, PropertyChange);
        XFlush(display);
    }

    public static void Focus(nuint w)
    {
        XSetInputFocus(display, w, 2 /* al padre si desaparece */, 0);
        XFlush(display);
    }

    public static nuint Focused()
    {
        nuint w;
        int revert;
        XGetInputFocus(display, &w, &revert);
        Requeue();
        return w;
    }

    /// <summary>Pide al escritorio que active una ventana.</summary>
    public static void Activate(nuint w)
    {
        Event e = default;
        (e.type, e.window, e.atom, e.format) = (33 /* ClientMessage */, w, Atom("_NET_ACTIVE_WINDOW"), 32);
        e.data[0] = 2; // lo pide el usuario, como desde una barra de tareas
        XSendEvent(display, root, 0, 0x180000, &e);
        XFlush(display);
    }

    static nint idle;
    static bool noIdle;

    /// <summary>Milisegundos sin tocar el teclado ni el mouse.</summary>
    public static long IdleTime()
    {
        if (noIdle) return 0;
        try
        {
            if (idle == 0) idle = XScreenSaverAllocInfo();
            int ok = XScreenSaverQueryInfo(display, root, (Idle*)idle);
            Requeue();
            return ok == 0 ? 0 : (long)((Idle*)idle)->idle;
        }
        catch (DllNotFoundException e) { noIdle = true; Program.Log(e); return 0; } // sin libxss1 no se detectan las ausencias
    }
}
