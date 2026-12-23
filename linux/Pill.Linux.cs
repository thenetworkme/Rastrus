using System.Runtime.InteropServices;

namespace Rastro;

/// <summary>La ventana de la píldora en X11. Va sin gestor de ventanas (como un menú): encima de todo, en su sitio exacto y sin tomar el foco.</summary>
sealed unsafe partial class Pill
{
    const int Dwell = 100; // temporizador: el mouse se detuvo en la barra

    static Timers? timers;
    static nint input; // método de entrada: tildes, ñ y teclas muertas
    nuint before; // ventana activa antes de escribir
    (double x, double y)? pressed; // dónde se presionó el botón, en la pantalla
    (int x, int y)? grip; // al arrastrar: del mouse a la esquina de la ventana

    static nint Create()
    {
        timers = new Timers(id =>
        {
            if (id != Dwell) { self.OnTimer(id); return; }
            self.StopTimer(Dwell);
            if (self.hidden && self.MouseInside()) self.Reveal();
        });
        nint w = Gtk.gtk_window_new(1 /* POPUP */), visual = Gtk.gdk_screen_get_rgba_visual(Gtk.gdk_screen_get_default());
        Gtk.gtk_window_set_title(w, "Rastro: sesión");
        Gtk.gtk_window_set_type_hint(w, 10 /* NOTIFICATION: sin sombra del escritorio */);
        if (visual != 0) Gtk.gtk_widget_set_visual(w, visual);
        Gtk.gtk_widget_set_app_paintable(w, 1);
        Gtk.gtk_widget_add_events(w, 1 << 2 | 1 << 8 | 1 << 9 | 1 << 10 | 1 << 12 | 1 << 13 | 1 << 14 | 1 << 21 /* rueda */);
        void On(string signal, void* fn) => Gtk.g_signal_connect_data(w, signal, fn, 0, 0, 0);
        On("draw", (delegate* unmanaged<nint, nint, nint, int>)&OnDraw);
        On("motion-notify-event", (delegate* unmanaged<nint, nint, nint, int>)&OnMove);
        On("button-press-event", (delegate* unmanaged<nint, nint, nint, int>)&OnPress);
        On("button-release-event", (delegate* unmanaged<nint, nint, nint, int>)&OnRelease);
        On("scroll-event", (delegate* unmanaged<nint, nint, nint, int>)&OnScroll);
        On("leave-notify-event", (delegate* unmanaged<nint, nint, nint, int>)&OnLeave);
        On("key-press-event", (delegate* unmanaged<nint, nint, nint, int>)&OnKey);
        On("focus-out-event", (delegate* unmanaged<nint, nint, nint, int>)&OnBlur);
        Gtk.gtk_widget_realize(w);
        input = Gtk.gtk_im_multicontext_new();
        Gtk.gtk_im_context_set_client_window(input, Gtk.gtk_widget_get_window(w));
        Gtk.g_signal_connect_data(input, "commit", (delegate* unmanaged<nint, nint, nint, void>)&OnText, 0, 0, 0);
        return w;
    }

    /// <summary>Escala del escritorio, incluida la del tamaño de letra.</summary>
    float Scale => Gtk.GetInt(Gtk.gtk_settings_get_default(), "gtk-xft-dpi") is > 0 and var dpi ? Math.Clamp(dpi / 1024f / 96, 1, 4) : 1;

    void Timer(int id, int ms) => timers!.Set(id, ms);
    void StopTimer(int id) => timers!.Stop(id);

    void Show(bool on)
    {
        if (on) Gtk.gtk_widget_show(hwnd);
        else Gtk.gtk_widget_hide(hwnd);
    }

    nuint Window => Gtk.gdk_x11_window_get_xid(Gtk.gtk_widget_get_window(hwnd));

    void TakeFocus()
    {
        before = X11.Active();
        X11.Focus(Window);
        Gtk.gtk_im_context_focus_in(input);
    }

    void ReturnFocus()
    {
        Gtk.gtk_im_context_reset(input);
        Gtk.gtk_im_context_focus_out(input);
        if (before != 0 && X11.Focused() == Window) { X11.Focus(before); X11.Activate(before); }
        before = 0;
    }

    static (int x, int y) Mouse()
    {
        nint screen;
        int x, y;
        Gtk.gdk_device_get_position(Gtk.gdk_seat_get_pointer(Gtk.gdk_display_get_default_seat(Gtk.gdk_display_get_default())), &screen, &x, &y);
        return (x, y);
    }

    bool MouseInside()
    {
        var (x, y) = Mouse();
        var r = Canvas.Shown;
        return x >= r.x && x < r.x + r.w && y >= r.y && y < r.y + r.h;
    }

    string Clipboard()
    {
        nint atom;
        fixed (byte* name = "CLIPBOARD\0"u8) atom = Gtk.gdk_atom_intern_static_string(Keep(name, 10));
        nint text = Gtk.gtk_clipboard_wait_for_text(Gtk.gtk_clipboard_get(atom));
        if (text == 0) return "";
        string s = Gtk.Str(text);
        Gtk.g_free(text);
        return string.Concat(s.Take(Program.MaxTask).Select(c => char.IsControl(c) ? ' ' : c));
    }

    static byte* kept;

    /// <summary>GDK no copia el nombre: tiene que seguir en su sitio.</summary>
    static byte* Keep(byte* s, int n)
    {
        if (kept != null) return kept;
        kept = (byte*)NativeMemory.Alloc((nuint)n);
        NativeMemory.Copy(s, kept, (nuint)n);
        return kept;
    }

    (int x, int y) Place()
    {
        if (place is { } p) return p;
        nint d = Gtk.gdk_display_get_default(), m = Gtk.gdk_display_get_primary_monitor(d);
        return Top(m != 0 ? m : Gtk.gdk_display_get_monitor(d, 0));
    }

    static (int x, int y) Top(nint monitor)
    {
        Gtk.Rect r;
        Gtk.gdk_monitor_get_workarea(monitor, &r);
        return (r.x + r.w / 2, r.y);
    }

    static int Try(Action<Pill> what)
    {
        try { what(self); }
        catch (Exception e) { self?.log(e); }
        return 1;
    }

    static int At(nint e)
    {
        double x, y;
        Gtk.gdk_event_get_coords(e, &x, &y);
        float s = self.Scale;
        return self.Find((float)x / s, (float)y / s);
    }

    static (double x, double y) Root(nint e)
    {
        double x, y;
        Gtk.gdk_event_get_root_coords(e, &x, &y);
        return (x, y);
    }

    [UnmanagedCallersOnly] static int OnDraw(nint w, nint cairo, nint _) { Canvas.Paint(cairo); return 1; }

    [UnmanagedCallersOnly]
    static int OnMove(nint w, nint e, nint _) => Try(p =>
    {
        var (x, y) = Root(e);
        if (p.grip is { } g)
        {
            Canvas.Move(w, (int)x - g.x, (int)y - g.y);
            return;
        }
        if (p.pull != null) { p.PullTo(Height(e)); return; }
        if (p.pressed is { } from && Math.Abs(x - from.x) + Math.Abs(y - from.y) > 5)
        {
            p.pressed = null; // se arrastra desde cualquier punto; un clic quieto pulsa el botón
            p.grip = ((int)from.x - Canvas.Shown.x, (int)from.y - Canvas.Shown.y);
            return;
        }
        if (p.hidden) { p.Timer(Dwell, 120); return; }
        p.Hover(At(e));
    });

    [UnmanagedCallersOnly]
    static int OnPress(nint w, nint e, nint _) => Try(p =>
    {
        uint b;
        if (Gtk.gdk_event_get_button(e, &b) != 0 && b == 1)
        {
            p.pressed = Root(e);
            if (!p.hidden) p.Pull(At(e), Height(e));
        }
    });

    [UnmanagedCallersOnly]
    static int OnScroll(nint w, nint e, nint _) => Try(p =>
    {
        int d;
        if (!p.hidden && Gtk.gdk_event_get_scroll_direction(e, &d) != 0 && d < 2) p.Wheel(At(e), d == 0 ? 1 : -1);
    });

    static float Height(nint e)
    {
        double x, y;
        Gtk.gdk_event_get_coords(e, &x, &y);
        return (float)y / self.Scale;
    }

    [UnmanagedCallersOnly]
    static int OnRelease(nint w, nint e, nint _) => Try(p =>
    {
        uint b;
        if (Gtk.gdk_event_get_button(e, &b) == 0 || b != 1) return;
        if (p.pull != null && p.Drop()) { p.pressed = null; return; }
        if (p.grip != null)
        {
            p.grip = null;
            var r = Canvas.Shown;
            var (_, top) = Top(Gtk.gdk_display_get_monitor_at_point(Gtk.gdk_display_get_default(), r.x + r.w / 2, r.y + r.h / 2));
            p.place = (r.x + r.w / 2, top); // siempre vuelve al borde superior
            p.Update();
            return;
        }
        bool still = p.pressed != null;
        p.pressed = null;
        if (p.hidden) { p.Reveal(); return; }
        int i = still ? At(e) : -1;
        if (i >= 0) p.Click(i);
    });

    [UnmanagedCallersOnly]
    static int OnLeave(nint w, nint e, nint _) => Try(p =>
    {
        p.StopTimer(Dwell);
        if (p.hidden || p.grip != null) return;
        p.Timer(Hide, HideAfter); // los 6 s cuentan desde que sale el mouse
        p.Hover(-1);
    });

    [UnmanagedCallersOnly]
    static int OnKey(nint w, nint e, nint _) => Try(p =>
    {
        if (!p.typing) return;
        uint key, state;
        Gtk.gdk_event_get_keyval(e, &key);
        Gtk.gdk_event_get_state(e, &state);
        bool control = (state & 4) != 0;
        char k = key switch { 0xFF0D or 0xFF8D => '\r', 0xFF1B => '\x1b', 0xFF08 => control ? '\x7f' : '\b', 'v' or 'V' when control => '\x16', _ => '\0' };
        if (k != 0) p.Key(k);
        else if (!control) Gtk.gtk_im_context_filter_keypress(input, e); // responde con OnText
    });

    [UnmanagedCallersOnly]
    static void OnText(nint context, nint text, nint _) => Try(p => { if (p.typing) foreach (char c in Gtk.Str(text)) p.Key(c); });

    [UnmanagedCallersOnly] static int OnBlur(nint w, nint e, nint _) => Try(p => p.StopTyping()) & 0; // se fue a otra ventana; lo escrito queda
}
