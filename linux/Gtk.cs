using System.Collections.Concurrent;
using System.Runtime.InteropServices;

namespace Rastro;

/// <summary>GTK 3, GLib, Cairo y Pango: vienen con Linux Mint y casi cualquier escritorio.</summary>
static unsafe partial class Gtk
{
    const string T = "libgtk-3.so.0", D = "libgdk-3.so.0", O = "libgobject-2.0.so.0", L = "libglib-2.0.so.0", I = "libgio-2.0.so.0", P = "libgdk_pixbuf-2.0.so.0";
    const StringMarshalling U = StringMarshalling.Utf8;

    [StructLayout(LayoutKind.Sequential)] public struct Rect { public int x, y, w, h; }

    // --- GLib ---
    [LibraryImport(L, StringMarshalling = U)] public static partial int g_setenv(string name, string value, int overwrite);
    [LibraryImport(L)] public static partial uint g_timeout_add(uint ms, delegate* unmanaged<nint, int> fn, nint data);
    [LibraryImport(L)] public static partial uint g_idle_add(delegate* unmanaged<nint, int> fn, nint data);
    [LibraryImport(L)] public static partial int g_source_remove(uint id);
    [LibraryImport(L)] public static partial uint g_unix_fd_add(int fd, int condition, delegate* unmanaged<int, int, nint, int> fn, nint data);
    [LibraryImport(L)] public static partial void g_free(nint p);
    [LibraryImport(L)] public static partial void g_error_free(nint e);
    [LibraryImport(L, StringMarshalling = U)] public static partial void g_set_prgname(string name);
    [LibraryImport(O)] public static partial void g_object_unref(nint o);
    [LibraryImport(O)] public static partial nint g_object_ref(nint o);
    [LibraryImport(P)] private static partial nint gdk_pixbuf_loader_new();
    [LibraryImport(P)] private static partial int gdk_pixbuf_loader_write(nint l, byte* data, nuint n, nint* error);
    [LibraryImport(P)] private static partial int gdk_pixbuf_loader_close(nint l, nint* error);
    [LibraryImport(P)] private static partial nint gdk_pixbuf_loader_get_pixbuf(nint l);
    [LibraryImport(O, StringMarshalling = U)] public static partial ulong g_signal_connect_data(nint o, string signal, void* fn, nint data, nint destroy, int flags);

    // --- D-Bus ---
    [LibraryImport(I)] public static partial nint g_bus_get_sync(int type, nint cancel, nint* error);
    [LibraryImport(I, StringMarshalling = U)] public static partial uint g_dbus_connection_signal_subscribe(nint bus, string? sender, string? iface, string? member, string? path, string? arg0, int flags, delegate* unmanaged<nint, nint, nint, nint, nint, nint, nint, void> fn, nint data, nint free);
    [LibraryImport(I, StringMarshalling = U)] public static partial nint g_dbus_connection_call_sync(nint bus, string name, string path, string iface, string method, nint args, nint reply, int flags, int ms, nint cancel, nint* error);
    [LibraryImport(I)] public static partial void g_dbus_connection_set_exit_on_close(nint bus, int on);
    [LibraryImport(L)] public static partial nint g_variant_new_uint32(uint v);
    [LibraryImport(L)] public static partial nint g_variant_new_tuple(nint* items, nuint n);
    [LibraryImport(L)] public static partial nint g_variant_get_child_value(nint v, nuint i);
    [LibraryImport(L)] public static partial int g_variant_get_boolean(nint v);
    [LibraryImport(L)] public static partial nint g_variant_get_type_string(nint v);
    [LibraryImport(L)] public static partial void g_variant_unref(nint v);

    // --- Abrir enlaces ---
    [LibraryImport(D)] private static partial nint gdk_display_get_app_launch_context(nint display);
    [LibraryImport(D)] private static partial void gdk_app_launch_context_set_timestamp(nint c, uint time);
    [LibraryImport(D)] private static partial uint gdk_x11_display_get_user_time(nint display);
    [LibraryImport(I, StringMarshalling = U)] private static partial void g_app_launch_context_unsetenv(nint c, string name);
    [LibraryImport(I, StringMarshalling = U)] private static partial int g_app_info_launch_default_for_uri(string uri, nint c, nint* error);

    // --- Ventanas ---
    [LibraryImport(T)] public static partial int gtk_init_check(nint argc, nint argv);
    [LibraryImport(T)] public static partial void gtk_main();
    [LibraryImport(T)] public static partial void gtk_main_quit();
    [LibraryImport(T)] public static partial nint gtk_window_new(int type);
    [LibraryImport(T, StringMarshalling = U)] public static partial void gtk_window_set_title(nint w, string s);
    [LibraryImport(T)] public static partial void gtk_window_set_default_size(nint w, int x, int y);
    [LibraryImport(T)] public static partial void gtk_window_move(nint w, int x, int y);
    [LibraryImport(T)] public static partial void gtk_window_maximize(nint w);
    [LibraryImport(T)] public static partial int gtk_window_is_maximized(nint w);
    [LibraryImport(T)] public static partial void gtk_window_get_position(nint w, int* x, int* y);
    [LibraryImport(T)] public static partial void gtk_window_get_size(nint w, int* x, int* y);
    [LibraryImport(T)] public static partial void gtk_window_present_with_time(nint w, uint time);
    [LibraryImport(T)] public static partial void gtk_window_set_icon(nint w, nint pixbuf);
    [LibraryImport(T)] public static partial void gtk_window_set_type_hint(nint w, int hint);
    [LibraryImport(T)] public static partial void gtk_widget_set_size_request(nint w, int x, int y);
    [LibraryImport(T)] public static partial void gtk_widget_set_app_paintable(nint w, int on);
    [LibraryImport(T)] public static partial void gtk_widget_set_visual(nint w, nint visual);
    [LibraryImport(T)] public static partial void gtk_widget_add_events(nint w, int mask);
    [LibraryImport(T)] public static partial void gtk_widget_realize(nint w);
    [LibraryImport(T)] public static partial void gtk_widget_show(nint w);
    [LibraryImport(T)] public static partial void gtk_widget_show_all(nint w);
    [LibraryImport(T)] public static partial void gtk_widget_hide(nint w);
    [LibraryImport(T)] public static partial void gtk_widget_destroy(nint w);
    [LibraryImport(T)] public static partial void gtk_widget_queue_draw(nint w);
    [LibraryImport(T)] public static partial void gtk_widget_grab_focus(nint w);
    [LibraryImport(T)] public static partial nint gtk_widget_get_window(nint w);
    [LibraryImport(T)] public static partial void gtk_widget_input_shape_combine_region(nint w, nint region);
    [LibraryImport(T)] public static partial void gtk_widget_shape_combine_region(nint w, nint region);
    [LibraryImport(D)] public static partial int gdk_screen_is_composited(nint screen);
    [LibraryImport(T)] public static partial void gtk_widget_set_sensitive(nint w, int on);
    [LibraryImport(T)] public static partial void gtk_container_add(nint w, nint child);
    [LibraryImport(T)] public static partial nint gtk_settings_get_default();
    [LibraryImport(T, StringMarshalling = U)] public static partial nint gtk_file_chooser_native_new(string title, nint parent, int action, string accept, string cancel);
    [LibraryImport(T)] public static partial int gtk_native_dialog_run(nint d);
    [LibraryImport(T)] public static partial nint gtk_file_chooser_get_filename(nint d);
    [LibraryImport(T, StringMarshalling = U)] public static partial int gtk_file_chooser_set_current_folder(nint d, string path);
    [LibraryImport(O, StringMarshalling = U)] public static partial void g_object_set_property(nint o, string name, Value* v);
    [LibraryImport(O, StringMarshalling = U)] public static partial void g_object_get_property(nint o, string name, Value* v);
    [LibraryImport(O)] public static partial Value* g_value_init(Value* v, nuint type);
    [LibraryImport(O)] public static partial void g_value_set_boolean(Value* v, int on);
    [LibraryImport(O)] public static partial int g_value_get_boolean(Value* v);
    [LibraryImport(O)] public static partial int g_value_get_int(Value* v);
    [LibraryImport(O)] public static partial nint g_value_dup_string(Value* v);
    [LibraryImport(O)] public static partial void g_value_unset(Value* v);
    [StructLayout(LayoutKind.Sequential)] public struct Value { public nuint type; public long a, b; }

    [LibraryImport(D)] public static partial void gdk_window_move_resize(nint w, int x, int y, int ww, int h);
    [LibraryImport(D)] public static partial void gdk_window_raise(nint w);
    [LibraryImport(D)] public static partial nint gdk_screen_get_default();
    [LibraryImport(D)] public static partial nint gdk_screen_get_rgba_visual(nint s);
    [LibraryImport(D)] public static partial nint gdk_display_get_default();
    [LibraryImport(D)] public static partial void gdk_display_beep(nint d);
    [LibraryImport(D)] public static partial nint gdk_display_get_primary_monitor(nint d);
    [LibraryImport(D)] public static partial nint gdk_display_get_monitor(nint d, int i);
    [LibraryImport(D)] public static partial nint gdk_display_get_monitor_at_point(nint d, int x, int y);
    [LibraryImport(D)] public static partial void gdk_monitor_get_workarea(nint m, Rect* r);
    [LibraryImport(D)] public static partial nint gdk_display_get_default_seat(nint d);
    [LibraryImport(D)] public static partial nint gdk_seat_get_pointer(nint s);
    [LibraryImport(D)] public static partial void gdk_device_get_position(nint dev, nint* screen, int* x, int* y);
    [LibraryImport(D)] public static partial int gdk_event_get_coords(nint e, double* x, double* y);
    [LibraryImport(D)] public static partial int gdk_event_get_root_coords(nint e, double* x, double* y);
    [LibraryImport(D)] public static partial int gdk_event_get_button(nint e, uint* b);
    [LibraryImport(D)] public static partial int gdk_event_get_scroll_direction(nint e, int* d);
    [LibraryImport(D)] public static partial int gdk_event_get_state(nint e, uint* s);
    [LibraryImport(D)] public static partial int gdk_event_get_keyval(nint e, uint* k);
    [LibraryImport(D)] public static partial nuint gdk_x11_window_get_xid(nint w);
    [LibraryImport(D)] public static partial uint gdk_x11_get_server_time(nint w);
    [LibraryImport(D)] public static partial nint gdk_atom_intern_static_string(byte* s);
    [LibraryImport(T)] public static partial nint gtk_clipboard_get(nint atom);
    [LibraryImport(T)] public static partial nint gtk_clipboard_wait_for_text(nint c);
    [LibraryImport(T)] public static partial nint gtk_im_multicontext_new();
    [LibraryImport(T)] public static partial void gtk_im_context_set_client_window(nint c, nint w);
    [LibraryImport(T)] public static partial void gtk_im_context_focus_in(nint c);
    [LibraryImport(T)] public static partial void gtk_im_context_focus_out(nint c);
    [LibraryImport(T)] public static partial void gtk_im_context_reset(nint c);
    [LibraryImport(T)] public static partial int gtk_im_context_filter_keypress(nint c, nint e);

    // --- Bandeja y menú. GtkStatusIcon está anticuado, pero es lo que entienden la bandeja de Cinnamon, MATE y Xfce sin instalar nada ---
    [LibraryImport(T)] public static partial nint gtk_status_icon_new_from_pixbuf(nint p);
    [LibraryImport(T)] public static partial void gtk_status_icon_set_from_pixbuf(nint i, nint p);
    [LibraryImport(T, StringMarshalling = U)] public static partial void gtk_status_icon_set_tooltip_text(nint i, string s);
    [LibraryImport(T, StringMarshalling = U)] public static partial void gtk_status_icon_set_title(nint i, string s);
    [LibraryImport(T)] public static partial void gtk_status_icon_set_visible(nint i, int on);
    [LibraryImport(T)] public static partial nint gtk_menu_new();
    [LibraryImport(T, StringMarshalling = U)] public static partial nint gtk_menu_item_new_with_label(string s);
    [LibraryImport(T, StringMarshalling = U)] public static partial nint gtk_check_menu_item_new_with_label(string s);
    [LibraryImport(T)] public static partial void gtk_check_menu_item_set_active(nint i, int on);
    [LibraryImport(T)] public static partial nint gtk_separator_menu_item_new();
    [LibraryImport(T)] public static partial void gtk_menu_shell_append(nint m, nint item);
    [LibraryImport(T)] public static partial void gtk_menu_popup(nint m, nint shell, nint item, delegate* unmanaged<nint, int*, int*, int*, nint, void> place, nint data, uint button, uint time);
    [LibraryImport(T)] public static partial void gtk_status_icon_position_menu(nint m, int* x, int* y, int* push, nint icon);

    // --- Imágenes ---
    [LibraryImport(P, StringMarshalling = U)] public static partial nint gdk_pixbuf_new_from_file_at_size(string file, int w, int h, nint* error);
    [LibraryImport(P, StringMarshalling = U)] public static partial int gdk_pixbuf_savev(nint p, string file, string type, nint keys, nint values, nint* error);

    // --- La bandeja propia de Linux Mint. Si no está libxapp se usa GtkStatusIcon ---
    const string A = "libxapp.so.1";
    [LibraryImport(A, StringMarshalling = U)] public static partial nint xapp_status_icon_new_with_name(string name);
    [LibraryImport(A, StringMarshalling = U)] public static partial void xapp_status_icon_set_icon_name(nint i, string file);
    [LibraryImport(A, StringMarshalling = U)] public static partial void xapp_status_icon_set_tooltip_text(nint i, string s);
    [LibraryImport(A)] public static partial void xapp_status_icon_set_visible(nint i, int on);
    [LibraryImport(A)] public static partial void xapp_status_icon_set_secondary_menu(nint i, nint menu);
    [LibraryImport(O)] public static partial nint g_object_ref_sink(nint o);

    public static string Str(nint p) => Marshal.PtrToStringUTF8(p) ?? "";

    public static nint Pixbuf(string file, int size)
    {
        nint e = 0, p = gdk_pixbuf_new_from_file_at_size(file, size, size, &e);
        if (e != 0) g_error_free(e);
        return p;
    }

    /// <summary>Ícono de Rastro. GTK no abre los .ico con PNG dentro: se saca el PNG del tamaño más cercano.</summary>
    public static nint Asset(string name, int size)
    {
        var ico = File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "iconos", name));
        var (at, length) = Enumerable.Range(0, BitConverter.ToUInt16(ico, 4)).Select(i => 6 + 16 * i)
            .OrderBy(e => Math.Abs((ico[e] == 0 ? 256 : ico[e]) - size)).Select(e => (BitConverter.ToInt32(ico, e + 12), BitConverter.ToInt32(ico, e + 8))).First();
        nint loader = gdk_pixbuf_loader_new(), e = 0, p = 0;
        fixed (byte* data = &ico[at])
            if (gdk_pixbuf_loader_write(loader, data, (nuint)length, &e) != 0 && gdk_pixbuf_loader_close(loader, &e) != 0) p = g_object_ref(gdk_pixbuf_loader_get_pixbuf(loader));
            else gdk_pixbuf_loader_close(loader, null);
        if (e != 0) g_error_free(e);
        g_object_unref(loader);
        return p;
    }

    public static void Set(nint o, string property, bool on)
    {
        Value v = default;
        g_value_init(&v, 5 << 2 /* G_TYPE_BOOLEAN */);
        g_value_set_boolean(&v, on ? 1 : 0);
        g_object_set_property(o, property, &v);
    }

    public static int GetInt(nint o, string property)
    {
        Value v = default;
        g_value_init(&v, 6 << 2 /* G_TYPE_INT */);
        g_object_get_property(o, property, &v);
        return g_value_get_int(&v);
    }

    /// <summary>Copia que hay que soltar con g_free, o 0.</summary>
    public static nint GetString(nint o, string property)
    {
        Value v = default;
        g_value_init(&v, 16 << 2 /* G_TYPE_STRING */);
        g_object_get_property(o, property, &v);
        nint copy = g_value_dup_string(&v);
        g_value_unset(&v);
        return copy;
    }

    public static bool GetBool(nint o, string property)
    {
        Value v = default;
        g_value_init(&v, 5 << 2);
        g_object_get_property(o, property, &v);
        return g_value_get_boolean(&v) != 0;
    }

    /// <summary>Empieza a usar la pantalla. En Wayland se entra por XWayland.</summary>
    public static void Init()
    {
        g_setenv("GDK_BACKEND", "x11", 1);
        g_set_prgname("rastro"); // con esto el escritorio relaciona las ventanas con rastro.desktop
        if (gtk_init_check(0, 0) == 0) throw new InvalidOperationException("Rastro necesita un escritorio con X11");
    }

    /// <summary>Abre una dirección con el navegador predeterminado, como haría el escritorio: con el momento del último clic, para que
    /// el gestor de ventanas lo deje pasar al frente. Se llama fuera del hilo de la ventana. Devuelve si se pudo.</summary>
    public static bool Launch(string url)
    {
        int taken = 0; // quien llega antes: el hilo de la ventana o la espera. Así no se abre dos veces
        var done = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        Invoke(() =>
        {
            if (Interlocked.Exchange(ref taken, 1) != 0) return;
            nint display = gdk_display_get_default(), c = display == 0 ? 0 : gdk_display_get_app_launch_context(display), error = 0;
            if (c != 0)
            {
                gdk_app_launch_context_set_timestamp(c, gdk_x11_display_get_user_time(display));
                foreach (string mine in (string[])["GDK_BACKEND", "GDK_SCALE"]) g_app_launch_context_unsetenv(c, mine); // son solo para Rastro
            }
            bool ok = g_app_info_launch_default_for_uri(url, c, &error) != 0;
            if (error != 0) g_error_free(error);
            if (c != 0) g_object_unref(c);
            done.SetResult(ok);
        });
        if (!done.Task.Wait(3000) && Interlocked.Exchange(ref taken, 1) == 0) return false; // no hay ventana que atienda
        return done.Task.Wait(10_000) && done.Task.Result;
    }

    static readonly ConcurrentQueue<Action> jobs = [];

    /// <summary>Hace algo en el hilo de la ventana, desde cualquier otro.</summary>
    public static void Invoke(Action job)
    {
        jobs.Enqueue(job);
        g_idle_add(&Work, 0);
    }

    [UnmanagedCallersOnly]
    static int Work(nint _)
    {
        while (jobs.TryDequeue(out var job))
            try { job(); }
            catch (Exception e) { Program.Log(e); }
        return 0;
    }
}

/// <summary>Temporizadores con número, como los de Windows: se repiten hasta que se paran, y ponerlo otra vez lo reinicia.</summary>
sealed unsafe class Timers(Action<int> fire)
{
    static readonly Dictionary<nint, (Timers owner, int id)> all = [];
    static nint next;
    readonly Dictionary<int, (uint source, nint key)> mine = [];

    public void Set(int id, int ms)
    {
        Stop(id);
        nint key = ++next;
        all[key] = (this, id);
        mine[id] = (Gtk.g_timeout_add((uint)Math.Max(1, ms), &Tick, key), key);
    }

    public void Stop(int id)
    {
        if (!mine.Remove(id, out var t)) return;
        all.Remove(t.key);
        Gtk.g_source_remove(t.source);
    }

    [UnmanagedCallersOnly]
    static int Tick(nint key)
    {
        if (!all.TryGetValue(key, out var t)) return 0;
        try { t.owner.Fire(t.id); }
        catch (Exception e) { Program.Log(e); }
        return all.ContainsKey(key) ? 1 : 0; // si se paró o se reinició, GLib ya no tiene esta
    }

    void Fire(int id) => fire(id);
}
