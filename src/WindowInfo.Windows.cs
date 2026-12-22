using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Rastro;

static unsafe class WindowInfo
{
    static readonly Dictionary<string, AppId> byPath = [];
    static readonly AppId Desktop = new("(escritorio)", "Escritorio de Windows"), Protected = new("(protegida)", "App protegida");

    /// <summary>App y título (sin limpiar) de una ventana; app null si no hay nada que registrar.</summary>
    public static (AppId? app, string title) Resolve(nint hwnd)
    {
        if (hwnd == 0) return (null, "");
        string cls = ClassName(hwnd);
        if (IsShell(cls))
            return (Desktop, "");
        uint pid;
        Native.GetWindowThreadProcessId(hwnd, &pid);
        if (pid == 0 || pid == Environment.ProcessId) return (null, "");
        if (cls == "ApplicationFrameWindow")
        {
            // Apps de la Tienda: el proceso real es el de la ventana interior.
            nint core = Native.FindWindowExW(hwnd, 0, "Windows.UI.Core.CoreWindow", null);
            if (core == 0) return (null, "");
            Native.GetWindowThreadProcessId(core, &pid);
        }
        var app = FromPid(pid);
        if (app.Key is "searchhost" or "startmenuexperiencehost" or "shellexperiencehost") return (Desktop, ""); // Inicio, buscador, notificaciones
        return app.Key is "lockapp" or "logonui" ? (null, "") : (app, Text(hwnd));
    }

    static bool IsShell(string cls) => cls is "Progman" or "WorkerW" or "Shell_TrayWnd" or "Shell_SecondaryTrayWnd" or "XamlExplorerHostIslandWindow" or "NotifyIconOverflowWindow" or "TopLevelWindowForOverflowXamlIsland";
    public static bool IsApp(nint h) => !IsShell(ClassName(h));

    static HashSet<AppId> found = [];

    public static HashSet<AppId> OpenApps()
    {
        found = [];
        Native.EnumWindows(&OnWindow, 0);
        return found;
    }

    [UnmanagedCallersOnly]
    static int OnWindow(nint h, nint _)
    {
        try
        {
            if (Native.IsWindowVisible(h) == 0 || Native.GetWindow(h, 4 /* GW_OWNER */) != 0 || Native.GetWindowTextLengthW(h) == 0) return 1;
            if ((Native.GetWindowLongPtrW(h, -20) & 0x80 /* WS_EX_TOOLWINDOW */) != 0) return 1;
            string cls = ClassName(h);
            if (cls == "Windows.UI.Core.CoreWindow") return 1; // piezas de Windows (Inicio, buscador)
            uint cloaked = 0;
            Native.DwmGetWindowAttribute(h, 14, &cloaked, 4);
            // 1 = la propia app se oculta; 2 = Windows la oculta (otro escritorio virtual, o app de la Tienda suspendida)
            if ((cloaked & 1) != 0 || (cloaked != 0 && cls == "ApplicationFrameWindow")) return 1;
            var (app, _) = Resolve(h);
            if (app != null && app != Desktop) found.Add(app);
        }
        catch { } // una excepción no puede cruzar a Windows
        return 1;
    }

    static AppId FromPid(uint pid)
    {
        nint p = Native.OpenProcess(0x1000 /* QUERY_LIMITED_INFORMATION */, 0, pid);
        if (p == 0) return Protected;
        char* buf = stackalloc char[1024];
        uint n = 1024;
        int ok = Native.QueryFullProcessImageNameW(p, 0, buf, &n);
        Native.CloseHandle(p);
        if (ok == 0) return Protected;
        string path = new(buf, 0, (int)n);
        if (byPath.TryGetValue(path, out var app)) return app;
        string exe = Path.GetFileNameWithoutExtension(path), name = "";
        try { name = FileVersionInfo.GetVersionInfo(path).FileDescription?.Trim() ?? ""; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        return byPath[path] = new(exe.ToLowerInvariant(), name.Length > 0 ? name : exe, path);
    }

    static string Text(nint h)
    {
        char* s = stackalloc char[1024];
        return new(s, 0, Native.GetWindowTextW(h, s, 1024));
    }

    static string ClassName(nint h)
    {
        char* s = stackalloc char[256];
        return new(s, 0, Native.GetClassNameW(h, s, 256));
    }
}
