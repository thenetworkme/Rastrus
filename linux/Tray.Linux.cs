using System.Runtime.InteropServices;

namespace Rastro;

/// <summary>Ícono junto al reloj: clic izquierdo abre Rastro y el derecho muestra el menú.
/// En Linux Mint usa su bandeja (XApp); en otros escritorios, la clásica de GTK.</summary>
sealed unsafe class Tray
{
    static Tray self = null!;
    readonly Action<Command> act;
    readonly Func<(bool paused, bool autostart, bool session, string update)> state;
    readonly nint icon, normal = Gtk.Asset("blanco.ico", 48), dim = Gtk.Asset("pausa-blanco.ico", 48);
    readonly bool mint;
    nint menu;

    public Tray(Action<Command> act, Func<(bool, bool, bool, string)> state)
    {
        (self, this.act, this.state) = (this, act, state);
        try
        {
            icon = Gtk.xapp_status_icon_new_with_name("rastro");
            mint = true;
            Gtk.g_signal_connect_data(icon, "button-press-event", (delegate* unmanaged<nint, int, int, uint, uint, int, nint, void>)&OnPress, 0, 0, 0);
            Gtk.g_signal_connect_data(icon, "activate", (delegate* unmanaged<nint, uint, uint, nint, void>)&OnActivate, 0, 0, 0);
            NewMenu();
            return;
        }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException) { }
        icon = Gtk.gtk_status_icon_new_from_pixbuf(normal);
        Gtk.gtk_status_icon_set_title(icon, "Rastro");
        Gtk.g_signal_connect_data(icon, "activate", (delegate* unmanaged<nint, nint, void>)&OnClick, 0, 0, 0);
        Gtk.g_signal_connect_data(icon, "popup-menu", (delegate* unmanaged<nint, uint, uint, nint, void>)&OnMenu, 0, 0, 0);
    }

    public void Show(string tip, bool paused)
    {
        Update(tip, paused);
        if (mint) Gtk.xapp_status_icon_set_visible(icon, 1);
        else Gtk.gtk_status_icon_set_visible(icon, 1);
    }

    public void Update(string tip, bool paused)
    {
        if (mint)
        {
            Gtk.xapp_status_icon_set_icon_name(icon, Png(paused));
            Gtk.xapp_status_icon_set_tooltip_text(icon, tip);
            return;
        }
        Gtk.gtk_status_icon_set_from_pixbuf(icon, paused ? dim : normal);
        Gtk.gtk_status_icon_set_tooltip_text(icon, tip);
    }

    public void Remove()
    {
        if (mint) Gtk.xapp_status_icon_set_visible(icon, 0);
        else Gtk.gtk_status_icon_set_visible(icon, 0);
    }

    /// <summary>La bandeja de Mint es otro proceso: necesita el ícono en un archivo.</summary>
    string Png(bool paused)
    {
        string file = Path.Combine(Sys.Runtime, paused ? "pausa.png" : "normal.png");
        nint e = 0;
        if (Gtk.gdk_pixbuf_savev(paused ? dim : normal, file, "png", 0, 0, &e) == 0 && e != 0) Gtk.g_error_free(e);
        return file;
    }

    [UnmanagedCallersOnly] static void OnClick(nint i, nint _) => Do(Command.Open);
    [UnmanagedCallersOnly] static void OnActivate(nint i, uint button, uint time, nint _) { if (button == 1) Do(Command.Open); }
    [UnmanagedCallersOnly] static void OnItem(nint item, nint command) => Do((Command)command);

    /// <summary>XApp abre el menú al soltar el botón derecho: al pulsarlo se pone al día.</summary>
    [UnmanagedCallersOnly]
    static void OnPress(nint i, int x, int y, uint button, uint time, int panel, nint _)
    {
        try { if (button == 3) self.NewMenu(); }
        catch (Exception e) { Program.Log(e); }
    }

    static void Do(Command c)
    {
        try { self.act(c); }
        catch (Exception e) { Program.Log(e); }
    }

    void NewMenu()
    {
        var (paused, autostart, session, update) = state();
        nint old = menu, m = menu = Gtk.g_object_ref_sink(Gtk.gtk_menu_new());
        void Add(nint item, Command c = Command.None)
        {
            Gtk.gtk_menu_shell_append(m, item);
            if (c != Command.None) Gtk.g_signal_connect_data(item, "activate", (delegate* unmanaged<nint, nint, void>)&OnItem, (nint)c, 0, 0);
        }
        Add(Gtk.gtk_menu_item_new_with_label("Abrir Rastro"), Command.Open);
        Add(Gtk.gtk_menu_item_new_with_label(session ? "Terminar sesión" : "Iniciar sesión"), Command.Session);
        if (update.Length > 0)
        {
            nint item = Gtk.gtk_menu_item_new_with_label(session ? $"Actualizar a {update} (al terminar la sesión)" : $"Actualizar a {update}");
            Gtk.gtk_widget_set_sensitive(item, session ? 0 : 1);
            Add(item, Command.Update);
        }
        Add(Gtk.gtk_separator_menu_item_new());
        Add(Gtk.gtk_menu_item_new_with_label("Reporte del mes"), Command.Report);
        Add(Gtk.gtk_menu_item_new_with_label(paused ? "Reanudar registro" : "Pausar registro"), Command.Pause);
        Add(Gtk.gtk_separator_menu_item_new());
        nint check = Gtk.gtk_check_menu_item_new_with_label("Iniciar con el sistema");
        Gtk.gtk_check_menu_item_set_active(check, autostart ? 1 : 0); // antes de conectar, para que no cuente como un clic
        Add(check, Command.Autostart);
        Add(Gtk.gtk_menu_item_new_with_label("Abrir carpeta de datos"), Command.Folder);
        Add(Gtk.gtk_separator_menu_item_new());
        Add(Gtk.gtk_menu_item_new_with_label("Salir"), Command.Exit);
        Gtk.gtk_widget_show_all(m);
        if (mint) Gtk.xapp_status_icon_set_secondary_menu(icon, m);
        if (old == 0) return;
        Gtk.gtk_widget_destroy(old);
        Gtk.g_object_unref(old);
    }

    [UnmanagedCallersOnly]
    static void OnMenu(nint icon, uint button, uint time, nint _)
    {
        try
        {
            self.NewMenu();
            Gtk.gtk_menu_popup(self.menu, 0, 0, &Place, icon, button, time);
        }
        catch (Exception e) { Program.Log(e); }
    }

    [UnmanagedCallersOnly] static void Place(nint m, int* x, int* y, int* push, nint icon) => Gtk.gtk_status_icon_position_menu(m, x, y, push, icon);
}
