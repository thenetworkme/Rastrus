using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using Microsoft.Web.WebView2.Core;
using Microsoft.Win32;

namespace Rastro;

/// <summary>Ventana de Windows propia que muestra la página con WebView2 (incluido en Windows 11): marco, ícono y fondo Mica del sistema.</summary>
static unsafe partial class Host
{
    public const string Class = "RastroVentana";
    const uint Work = Native.WM_APP + 1;

    [StructLayout(LayoutKind.Sequential)] struct Placement { public uint length, flags, show; public Native.POINT min, max; public Native.RECT normal; }
    [StructLayout(LayoutKind.Sequential)] struct MinMax { public Native.POINT reserved, maxSize, maxPosition, minTrack, maxTrack; }

    [LibraryImport("user32")] private static partial int GetWindowPlacement(nint h, Placement* p);
    [LibraryImport("user32")] private static partial int SetWindowPlacement(nint h, Placement* p);
    [LibraryImport("user32")] private static partial int GetClientRect(nint h, Native.RECT* r);
    [LibraryImport("user32")] private static partial int SetWindowPos(nint h, nint after, int x, int y, int w, int hh, uint flags);
    [LibraryImport("user32")] private static partial uint GetDpiForSystem();
    [LibraryImport("user32")] private static partial int FillRect(nint dc, Native.RECT* r, nint brush);
    [LibraryImport("gdi32")] private static partial nint GetStockObject(int i);
    [LibraryImport("dwmapi")] private static partial int DwmSetWindowAttribute(nint h, uint attr, int* v, uint n);
    [LibraryImport("dwmapi")] private static partial int DwmExtendFrameIntoClientArea(nint h, Native.RECT* margins);

    [LibraryImport("ole32")] private static partial int CoCreateInstance(Guid* id, nint outer, uint where, Guid* face, nint* made);
    [LibraryImport("ole32")] private static partial void CoTaskMemFree(nint p);

    /// <summary>El diálogo de Windows para elegir una carpeta, o null si se canceló. Espera a que se cierre.</summary>
    public static string? PickFolder()
    {
        string? picked = null;
        Exception? error = null;
        var t = new Thread(() =>
        {
            try { picked = Pick(); }
            catch (Exception e) { error = e; }
        });
        t.SetApartmentState(ApartmentState.STA); // lo exige el diálogo; .NET prepara COM en este hilo
        t.Start();
        t.Join();
        return error == null ? picked : throw error;
    }

    static string? Pick()
    {
        Guid dialog = new("DC1C5A9C-E88A-4DDE-A5A1-60F82A20AEF7"), face = new("D57C7288-D4AD-4768-BE02-9D969532D960");
        nint d, item = 0, name;
        Marshal.ThrowExceptionForHR(CoCreateInstance(&dialog, 0, 1, &face, &d));
        try // los números son el lugar de cada función en IFileDialog y en IShellItem
        {
            Marshal.ThrowExceptionForHR(((delegate* unmanaged<nint, uint, int>)(*(nint**)d)[9])(d, 0x20 | 0x40)); // solo carpetas del disco
            fixed (char* title = "Elige la carpeta donde guardas tus proyectos") ((delegate* unmanaged<nint, char*, int>)(*(nint**)d)[17])(d, title);
            if (((delegate* unmanaged<nint, nint, int>)(*(nint**)d)[3])(d, window) != 0) return null; // cancelado
            Marshal.ThrowExceptionForHR(((delegate* unmanaged<nint, nint*, int>)(*(nint**)d)[20])(d, &item));
            Marshal.ThrowExceptionForHR(((delegate* unmanaged<nint, uint, nint*, int>)(*(nint**)item)[5])(item, 0x80058000 /* su ruta */, &name));
            string path = new((char*)name);
            CoTaskMemFree(name);
            return path;
        }
        finally
        {
            if (item != 0) Marshal.Release(item);
            Marshal.Release(d);
        }
    }

    static nint window;
    static Action<string> save = _ => { };

    /// <summary>Lo que sigue a un await vuelve al hilo de la ventana, como exige WebView2.</summary>
    sealed class Loop : SynchronizationContext
    {
        public static readonly ConcurrentQueue<(SendOrPostCallback, object?)> Queue = [];
        public override void Post(SendOrPostCallback d, object? state) { Queue.Enqueue((d, state)); Native.PostMessageW(window, Work, 0, 0); }
    }

    /// <summary>Muestra la ventana y espera a que se cierre. Lanza una excepción si WebView2 no está disponible.</summary>
    public static void Run(string url, string data, string? theme, string? place, Action<string> onPlace)
    {
        save = onPlace;
        nint inst = Native.GetModuleHandleW(0);
        fixed (char* cls = Class)
        {
            var c = new Native.WNDCLASSEX { cbSize = (uint)sizeof(Native.WNDCLASSEX), wndProc = &WndProc, instance = inst, className = cls, cursor = Native.LoadCursorW(0, 32512) };
            Native.RegisterClassExW(&c);
        }
        float s = GetDpiForSystem() / 96f;
        window = Native.CreateWindowExW(0, Class, "Rastro", 0xCF0000 /* ventana normal */, int.MinValue, 0, (int)(1120 * s), (int)(860 * s), 0, 0, inst, 0);
        if (window == 0) throw new InvalidOperationException("No se pudo crear la ventana");
        var all = new Native.RECT { left = -1, top = -1, right = -1, bottom = -1 };
        DwmExtendFrameIntoClientArea(window, &all);
        int mica = 2;
        DwmSetWindowAttribute(window, 38 /* SYSTEMBACKDROP_TYPE */, &mica, 4);
        SetTheme(theme is null ? SystemDark() : theme == "dark");
        SetIcons();

        SynchronizationContext.SetSynchronizationContext(new Loop());
        _ = WebPage.Start(window, url, data);
        Restore(place);

        Native.MSG m;
        while (Native.GetMessageW(&m, 0, 0, 0) > 0) { Native.TranslateMessage(&m); Native.DispatchMessageW(&m); }
        if (WebPage.Failure != null) throw WebPage.Failure;
    }

    static bool SystemDark()
    {
        using var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
        return k?.GetValue("AppsUseLightTheme") is 0;
    }

    /// <summary>Barra de título y fondo claros u oscuros. Se puede llamar desde cualquier hilo.</summary>
    public static void SetTheme(bool dark)
    {
        int on = dark ? 1 : 0;
        if (window != 0) DwmSetWindowAttribute(window, 20 /* USE_IMMERSIVE_DARK_MODE */, &on, 4);
    }

    static void SetIcons()
    {
        uint dpi = Native.GetDpiForWindow(window);
        foreach (var (kind, size) in new[] { (0, 16), (1, 24) }) // barra de título; barra de tareas, que en Windows 11 usa 24 px al 100 %
        {
            int px = (int)(size * dpi / 96);
            Native.SendMessageW(window, 0x80 /* WM_SETICON */, kind, Native.LoadImageW(Native.GetModuleHandleW(0), 32512, 1, px, px, 0x8000 /* compartido */));
        }
    }

    static void Restore(string? place)
    {
        var v = place?.Split(',').Select(t => int.TryParse(t, out int n) ? n : 0).ToArray();
        if (v is { Length: 5 } && v[2] - v[0] > 200 && v[3] - v[1] > 200)
        {
            // Windows la mueve a una pantalla visible si la suya ya no está.
            var p = new Placement { length = (uint)sizeof(Placement), show = v[4] != 0 ? 3u : 1, normal = new() { left = v[0], top = v[1], right = v[2], bottom = v[3] } };
            if (SetWindowPlacement(window, &p) != 0) return;
        }
        Native.ShowWindow(window, 1);
    }

    public static void Fit()
    {
        if (WebPage.View == null) return;
        Native.RECT r;
        GetClientRect(window, &r);
        WebPage.View.Bounds = new(0, 0, r.right, r.bottom);
    }

    [UnmanagedCallersOnly]
    static nint WndProc(nint h, uint msg, nint w, nint l)
    {
        try
        {
            switch (msg)
            {
                case Work:
                    while (Loop.Queue.TryDequeue(out var job)) job.Item1(job.Item2);
                    return 0;
                case 0x14: // WM_ERASEBKGND: el negro queda transparente y ahí se ve Mica
                    Native.RECT r;
                    GetClientRect(h, &r);
                    FillRect(w, &r, GetStockObject(4));
                    return 1;
                case 5: // WM_SIZE
                    if (WebPage.View != null) WebPage.View.IsVisible = w != 1; // minimizada no gasta en dibujar
                    if (w != 1) Fit();
                    return 0;
                case 3: WebPage.View?.NotifyParentWindowPositionChanged(); return 0; // WM_MOVE
                case 7: WebPage.View?.MoveFocus(CoreWebView2MoveFocusReason.Programmatic); return 0; // WM_SETFOCUS
                case 0x24: // WM_GETMINMAXINFO
                    uint dpi = Native.GetDpiForWindow(h);
                    ((MinMax*)l)->minTrack = new() { x = (int)(440 * dpi / 96), y = (int)(480 * dpi / 96) };
                    return 0;
                case 0x2E0: // WM_DPICHANGED
                    var to = (Native.RECT*)l;
                    SetWindowPos(h, 0, to->left, to->top, to->right - to->left, to->bottom - to->top, 0x14);
                    SetIcons();
                    return 0;
                case Native.WM_DESTROY:
                    var p = new Placement { length = (uint)sizeof(Placement) };
                    if (WebPage.Failure == null && GetWindowPlacement(h, &p) != 0) save($"{p.normal.left},{p.normal.top},{p.normal.right},{p.normal.bottom},{(p.show == 3 || (p.flags & 2) != 0 ? 1 : 0)}");
                    WebPage.View?.Close();
                    WebPage.View = null;
                    window = 0;
                    Native.PostQuitMessage(0);
                    return 0;
            }
        }
        catch (Exception e) { Program.Log(e); }
        return Native.DefWindowProcW(h, msg, w, l);
    }
}

static class WebPage
{
    public static CoreWebView2Controller? View;
    public static Exception? Failure;

    public static async Task Start(nint window, string url, string data)
    {
        try
        {
            // Sin salida a internet: solo se resuelve la dirección local, y los fallos no se envían a Microsoft.
            var options = new CoreWebView2EnvironmentOptions("--host-resolver-rules=\"MAP * ~NOTFOUND , EXCLUDE 127.0.0.1\" --disable-background-networking --disable-component-update") { IsCustomCrashReportingEnabled = true };
            var environment = await CoreWebView2Environment.CreateAsync(null, data, options);
            var made = await environment.CreateCoreWebView2ControllerAsync(window);
            View = made;
            made.DefaultBackgroundColor = System.Drawing.Color.Transparent; // deja ver el fondo Mica
            Host.Fit();
            var web = made.CoreWebView2;
            var o = web.Settings;
            o.AreDefaultContextMenusEnabled = o.AreBrowserAcceleratorKeysEnabled = o.AreDevToolsEnabled = o.IsStatusBarEnabled = false;
            o.IsZoomControlEnabled = o.IsPinchZoomEnabled = o.IsSwipeNavigationEnabled = o.IsGeneralAutofillEnabled = o.IsPasswordAutosaveEnabled = o.IsReputationCheckingRequired = false;
            web.NewWindowRequested += (_, e) => // los enlaces del perfil se abren en el navegador
            {
                e.Handled = true;
                if (e.IsUserInitiated && Uri.TryCreate(e.Uri, UriKind.Absolute, out var link) && link.Scheme == "https") Native.ShellExecuteW(0, "open", link.AbsoluteUri, null, null, 1);
            };
            web.NavigationStarting += (_, e) => e.Cancel = e.Uri != url;
            web.ProcessFailed += (_, e) =>
            {
                if (e.ProcessFailedKind == CoreWebView2ProcessFailedKind.BrowserProcessExited) Native.DestroyWindow(window);
                else if (e.ProcessFailedKind == CoreWebView2ProcessFailedKind.RenderProcessExited) web.Reload();
            };
            web.Navigate(url);
            made.MoveFocus(CoreWebView2MoveFocusReason.Programmatic);
        }
        catch (Exception e)
        {
            Failure = e;
            Native.DestroyWindow(window);
        }
    }
}
