using System.Runtime.InteropServices;

namespace Rastro;

/// <summary>Ventana normal de GTK que muestra la página con WebKitGTK.</summary>
static unsafe partial class Host
{
    const string W = "libwebkit2gtk-4.1.so.0";
    const StringMarshalling U = StringMarshalling.Utf8;
    [LibraryImport(W)] private static partial nint webkit_web_context_new_ephemeral();
    [LibraryImport(W)] private static partial nint webkit_web_view_new_with_context(nint c);
    [LibraryImport(W, StringMarshalling = U)] private static partial void webkit_web_view_load_uri(nint v, string uri);
    [LibraryImport(W)] private static partial void webkit_web_view_reload(nint v);
    [LibraryImport(W)] private static partial void webkit_web_view_set_background_color(nint v, Rgba* c);
    [LibraryImport(W)] private static partial nint webkit_navigation_policy_decision_get_navigation_action(nint d);
    [LibraryImport(W)] private static partial nint webkit_navigation_action_get_request(nint a);
    [LibraryImport(W)] private static partial int webkit_navigation_action_is_user_gesture(nint a);
    [LibraryImport(W)] private static partial nint webkit_uri_request_get_uri(nint r);
    [LibraryImport(W)] private static partial void webkit_policy_decision_ignore(nint d);
    [LibraryImport(W)] private static partial void webkit_policy_decision_use(nint d);

    [StructLayout(LayoutKind.Sequential)] struct Rgba { public double r, g, b, a; }

    static nint window, view;
    static string page = "";
    static Action<string> save = _ => { };
    static (int x, int y, int w, int h) normal;

    /// <summary>Muestra la ventana y espera a que se cierre. Lanza una excepción si falta WebKitGTK.</summary>
    public static void Run(string url, string data, string? theme, string? place, Action<string> onPlace)
    {
        (page, save) = (url, onPlace);
        Gtk.Init();
        view = webkit_web_view_new_with_context(webkit_web_context_new_ephemeral()); // no deja nada en el disco
        window = Gtk.gtk_window_new(0);
        Gtk.gtk_window_set_title(window, "Rastro");
        Gtk.gtk_window_set_icon(window, Gtk.Asset("rastro.ico", 128));
        Gtk.gtk_widget_set_size_request(window, 440, 480);
        Paint(theme is null ? Gtk.GetBool(Gtk.gtk_settings_get_default(), "gtk-application-prefer-dark-theme") || Dark() : theme == "dark");
        Gtk.gtk_container_add(window, view);

        Gtk.g_signal_connect_data(view, "context-menu", (delegate* unmanaged<nint, nint, nint, nint, nint, int>)&OnMenu, 0, 0, 0);
        Gtk.g_signal_connect_data(view, "decide-policy", (delegate* unmanaged<nint, nint, int, nint, int>)&OnPolicy, 0, 0, 0);
        Gtk.g_signal_connect_data(view, "web-process-terminated", (delegate* unmanaged<nint, int, nint, void>)&OnCrash, 0, 0, 0);
        Gtk.g_signal_connect_data(window, "configure-event", (delegate* unmanaged<nint, nint, nint, int>)&OnPlace, 0, 0, 0);
        Gtk.g_signal_connect_data(window, "delete-event", (delegate* unmanaged<nint, nint, nint, int>)&OnClose, 0, 0, 0);
        Gtk.g_signal_connect_data(window, "destroy", (delegate* unmanaged<nint, nint, void>)&OnDestroy, 0, 0, 0);

        var v = place?.Split(',').Select(t => int.TryParse(t, out int n) ? n : 0).ToArray();
        bool known = v is { Length: 5 } && v[2] - v[0] > 200 && v[3] - v[1] > 200;
        Gtk.gtk_window_set_default_size(window, known ? v![2] - v[0] : 1120, known ? v![3] - v[1] : 860);
        if (known) Gtk.gtk_window_move(window, v![0], v[1]); // el gestor de ventanas la devuelve a la vista si queda fuera
        if (known && v![4] != 0) Gtk.gtk_window_maximize(window);

        Sys.Listen("RastroVentana", Path.GetDirectoryName(data)!, text =>
        {
            if (text == "show") Gtk.gtk_window_present_with_time(window, Gtk.gdk_x11_get_server_time(Gtk.gtk_widget_get_window(window)));
            else if (text == "quit") Close();
            return 1;
        });
        webkit_web_view_load_uri(view, url);
        Gtk.gtk_widget_show_all(window);
        Gtk.gtk_widget_grab_focus(view);
        Gtk.gtk_main();
    }

    /// <summary>El diálogo del escritorio para elegir una carpeta, o null si se canceló. Espera a que se cierre.</summary>
    public static string? PickFolder()
    {
        if (window == 0) return null; // la página está abierta en el navegador
        var done = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        Gtk.Invoke(() =>
        {
            try
            {
                nint d = Gtk.gtk_file_chooser_native_new("Elige la carpeta donde guardas tus proyectos", window, 2 /* carpeta */, "Elegir", "Cancelar"), name = 0;
                Gtk.gtk_file_chooser_set_current_folder(d, Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)); // en «Recientes» no se puede elegir
                if (Gtk.gtk_native_dialog_run(d) == -3) name = Gtk.gtk_file_chooser_get_filename(d);
                string? path = name == 0 ? null : Gtk.Str(name);
                Gtk.g_free(name);
                Gtk.g_object_unref(d);
                done.SetResult(path);
            }
            catch (Exception e) { done.SetException(e); }
        });
        return done.Task.GetAwaiter().GetResult();
    }

    static bool Dark()
    {
        nint name = Gtk.GetString(Gtk.gtk_settings_get_default(), "gtk-theme-name");
        string s = Gtk.Str(name);
        Gtk.g_free(name);
        return s.Contains("dark", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Barra de título y fondo claros u oscuros. Se puede llamar desde cualquier hilo.</summary>
    public static void SetTheme(bool dark) => Gtk.Invoke(() => { if (window != 0) Paint(dark); });

    static void Paint(bool dark)
    {
        Gtk.Set(Gtk.gtk_settings_get_default(), "gtk-application-prefer-dark-theme", dark);
        double v = dark ? 0x16 / 255d : 0xF4 / 255d;
        var c = new Rgba { r = v, g = v, b = v, a = 1 }; // el de la página, para que no parpadee al abrir
        webkit_web_view_set_background_color(view, &c);
    }

    static void Close()
    {
        if (window == 0) return;
        bool max = Gtk.gtk_window_is_maximized(window) != 0;
        if (normal.w > 0) save($"{normal.x},{normal.y},{normal.x + normal.w},{normal.y + normal.h},{(max ? 1 : 0)}");
        nint w = window;
        window = 0;
        Gtk.gtk_widget_destroy(w);
    }

    [UnmanagedCallersOnly] static int OnMenu(nint v, nint menu, nint e, nint hit, nint _) => 1; // sin menú de navegador
    [UnmanagedCallersOnly] static void OnCrash(nint v, int why, nint _) => webkit_web_view_reload(v);
    [UnmanagedCallersOnly] static void OnDestroy(nint w, nint _) => Gtk.gtk_main_quit();

    [UnmanagedCallersOnly]
    static int OnClose(nint w, nint e, nint _)
    {
        try { Close(); }
        catch (Exception x) { Program.Log(x); }
        return 1; // ya se destruyó
    }

    [UnmanagedCallersOnly]
    static int OnPlace(nint w, nint e, nint _)
    {
        if (Gtk.gtk_window_is_maximized(w) != 0) return 0;
        int x, y, ww, h;
        Gtk.gtk_window_get_position(w, &x, &y);
        Gtk.gtk_window_get_size(w, &ww, &h);
        normal = (x, y, ww, h);
        return 0;
    }

    /// <summary>Solo se muestra la propia página. Los enlaces del perfil se abren en el navegador.</summary>
    [UnmanagedCallersOnly]
    static int OnPolicy(nint v, nint decision, int type, nint _)
    {
        try
        {
            if (type > 1) return 0; // la respuesta del servidor
            nint action = webkit_navigation_policy_decision_get_navigation_action(decision);
            string uri = Gtk.Str(webkit_uri_request_get_uri(webkit_navigation_action_get_request(action)));
            if (type == 0 && uri == page) { webkit_policy_decision_use(decision); return 1; }
            if (type == 1 && webkit_navigation_action_is_user_gesture(action) != 0 && Uri.TryCreate(uri, UriKind.Absolute, out var link) && link.Scheme == "https") Sys.Open(link.AbsoluteUri);
        }
        catch (Exception e) { Program.Log(e); }
        webkit_policy_decision_ignore(decision);
        return 1;
    }
}
