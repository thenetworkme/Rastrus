using System.Runtime.InteropServices;

namespace Rastro;

/// <summary>Dibujo 2D con transparencia sobre Cairo y Pango. Ofrece lo mismo que la versión de Windows, para que la píldora sea la misma.</summary>
sealed unsafe partial class Canvas : IDisposable
{
    const string C = "libcairo.so.2", P = "libpango-1.0.so.0", PC = "libpangocairo-1.0.so.0";
    const StringMarshalling U = StringMarshalling.Utf8;

    [LibraryImport(C)] private static partial nint cairo_image_surface_create(int format, int w, int h);
    [LibraryImport(C, StringMarshalling = U)] private static partial nint cairo_image_surface_create_from_png(string file);
    [LibraryImport(C)] private static partial int cairo_image_surface_get_width(nint s);
    [LibraryImport(C)] private static partial int cairo_image_surface_get_stride(nint s);
    [LibraryImport(C)] private static partial byte* cairo_image_surface_get_data(nint s);
    [LibraryImport(C)] private static partial int cairo_surface_status(nint s);
    [LibraryImport(C)] private static partial void cairo_surface_flush(nint s);
    [LibraryImport(C)] private static partial nint cairo_surface_reference(nint s);
    [LibraryImport(C)] private static partial void cairo_surface_destroy(nint s);
    [LibraryImport(C)] private static partial nint cairo_create(nint s);
    [LibraryImport(C)] private static partial void cairo_destroy(nint c);
    [LibraryImport(C)] private static partial void cairo_save(nint c);
    [LibraryImport(C)] private static partial void cairo_restore(nint c);
    [LibraryImport(C)] private static partial void cairo_new_path(nint c);
    [LibraryImport(C)] private static partial void cairo_arc(nint c, double x, double y, double r, double a, double b);
    [LibraryImport(C)] private static partial void cairo_close_path(nint c);
    [LibraryImport(C)] private static partial void cairo_move_to(nint c, double x, double y);
    [LibraryImport(C)] private static partial void cairo_line_to(nint c, double x, double y);
    [LibraryImport(C)] private static partial void cairo_set_source_rgba(nint c, double r, double g, double b, double a);
    [LibraryImport(C)] private static partial void cairo_set_source_surface(nint c, nint s, double x, double y);
    [LibraryImport(C)] private static partial void cairo_set_line_width(nint c, double w);
    [LibraryImport(C)] private static partial void cairo_set_line_cap(nint c, int cap);
    [LibraryImport(C)] private static partial void cairo_set_line_join(nint c, int join);
    [LibraryImport(C)] private static partial void cairo_set_operator(nint c, int op);
    [LibraryImport(C)] private static partial void cairo_translate(nint c, double x, double y);
    [LibraryImport(C)] private static partial void cairo_scale(nint c, double x, double y);
    [LibraryImport(C)] private static partial void cairo_fill(nint c);
    [LibraryImport(C)] private static partial void cairo_fill_preserve(nint c);
    [LibraryImport(C)] private static partial void cairo_stroke(nint c);
    [LibraryImport(C)] private static partial void cairo_paint(nint c);
    [LibraryImport(C)] private static partial nint cairo_pattern_create_linear(double x0, double y0, double x1, double y1);
    [LibraryImport(C)] private static partial nint cairo_pattern_create_radial(double x0, double y0, double r0, double x1, double y1, double r1);
    [LibraryImport(C)] private static partial void cairo_pattern_add_color_stop_rgba(nint p, double at, double r, double g, double b, double a);
    [LibraryImport(C)] private static partial void cairo_pattern_destroy(nint p);
    [LibraryImport(C)] private static partial void cairo_set_source(nint c, nint p);
    [LibraryImport(C)] private static partial nint cairo_region_create_rectangles(Gtk.Rect* r, int n);
    [LibraryImport(C)] private static partial void cairo_region_destroy(nint r);
    [LibraryImport(C)] private static partial nint cairo_font_options_create();
    [LibraryImport(C)] private static partial void cairo_font_options_set_antialias(nint o, int v);
    [LibraryImport(C)] private static partial void cairo_font_options_set_hint_style(nint o, int v);
    [LibraryImport(C)] private static partial void cairo_font_options_set_hint_metrics(nint o, int v);
    [LibraryImport(PC)] private static partial nint pango_cairo_create_layout(nint c);
    [LibraryImport(PC)] private static partial void pango_cairo_show_layout(nint c, nint l);
    [LibraryImport(PC)] private static partial void pango_cairo_context_set_font_options(nint c, nint o);
    [LibraryImport(P)] private static partial nint pango_layout_get_context(nint l);
    [LibraryImport(P)] private static partial void pango_layout_context_changed(nint l);
    [LibraryImport(P, StringMarshalling = U)] private static partial void pango_layout_set_text(nint l, string s, int n);
    [LibraryImport(P)] private static partial void pango_layout_set_font_description(nint l, nint d);
    [LibraryImport(P)] private static partial void pango_layout_set_width(nint l, int w);
    [LibraryImport(P)] private static partial void pango_layout_set_ellipsize(nint l, int mode);
    [LibraryImport(P)] private static partial void pango_layout_set_alignment(nint l, int a);
    [LibraryImport(P)] private static partial void pango_layout_set_single_paragraph_mode(nint l, int on);
    [LibraryImport(P)] private static partial void pango_layout_get_size(nint l, int* w, int* h);
    [LibraryImport(P)] private static partial nint pango_font_description_new();
    [LibraryImport(P, StringMarshalling = U)] private static partial void pango_font_description_set_family(nint d, string s);
    [LibraryImport(P)] private static partial void pango_font_description_set_weight(nint d, int w);
    [LibraryImport(P)] private static partial void pango_font_description_set_absolute_size(nint d, double size);
    [LibraryImport("libfontconfig.so.1", StringMarshalling = U)] private static partial int FcConfigAppFontAddFile(nint config, string file);

    [LibraryImport("libpangoft2-1.0.so.0")] private static partial void pango_fc_font_map_config_changed(nint map);
    [LibraryImport(PC)] private static partial nint pango_cairo_font_map_get_default();

    static nint font, options;

    readonly int width, height;
    readonly nint surface, c;
    nint layout;

    static void Init()
    {
        if (font != 0) return;
        foreach (var f in (string[])["Regular", "Medium"]) FcConfigAppFontAddFile(0, Path.Combine(AppContext.BaseDirectory, "letra", $"DMSans-{f}.ttf"));
        pango_fc_font_map_config_changed(pango_cairo_font_map_get_default()); // GTK ya había leído las letras instaladas
        options = cairo_font_options_create();
        cairo_font_options_set_antialias(options, 2 /* gris: con color dejaría halos sobre lo transparente */);
        cairo_font_options_set_hint_style(options, 1);
        cairo_font_options_set_hint_metrics(options, 1);
        font = pango_font_description_new();
        pango_font_description_set_family(font, "DM Sans");
    }

    public Canvas(int w, int h)
    {
        Init();
        (width, height) = (w, h);
        surface = cairo_image_surface_create(0 /* ARGB32 */, w, h);
        c = cairo_create(surface);
    }

    /// <summary>Copia de otro dibujo, para seguir encima.</summary>
    public Canvas(Canvas from) : this(from.width, from.height)
    {
        cairo_set_source_surface(c, from.surface, 0, 0);
        cairo_paint(c);
    }

    void Color(uint v) => cairo_set_source_rgba(c, (v >> 16 & 255) / 255d, (v >> 8 & 255) / 255d, (v & 255) / 255d, (v >> 24) / 255d);

    public void Round(float x, float y, float w, float h, float r, uint fill, uint border = 0, float line = 1)
    {
        if (w <= 0 || h <= 0) return;
        double q = Math.Min(r, Math.Min(w, h) / 2), half = Math.PI / 2;
        cairo_new_path(c);
        cairo_arc(c, x + q, y + q, q, Math.PI, 3 * half);
        cairo_arc(c, x + w - q, y + q, q, 3 * half, 4 * half);
        cairo_arc(c, x + w - q, y + h - q, q, 0, half);
        cairo_arc(c, x + q, y + h - q, q, half, Math.PI);
        cairo_close_path(c);
        Color(fill);
        cairo_fill_preserve(c);
        if (border != 0)
        {
            Color(border);
            cairo_set_line_width(c, line);
            cairo_stroke(c);
        }
        cairo_new_path(c);
    }

    public void Line(uint color, float thick, params ReadOnlySpan<float> xy)
    {
        Color(color);
        cairo_set_line_width(c, thick);
        cairo_set_line_cap(c, 1);
        cairo_set_line_join(c, 1);
        cairo_new_path(c);
        for (int i = 0; i + 1 < xy.Length; i += 2)
            if (i == 0) cairo_move_to(c, xy[0], xy[1]);
            else cairo_line_to(c, xy[i], xy[i + 1]);
        cairo_stroke(c);
    }

    static void Stop(nint pattern, double at, uint v) => cairo_pattern_add_color_stop_rgba(pattern, at, (v >> 16 & 255) / 255d, (v >> 8 & 255) / 255d, (v & 255) / 255d, (v >> 24) / 255d);

    void Trace(ReadOnlySpan<float> xy)
    {
        cairo_new_path(c);
        cairo_move_to(c, xy[0], xy[1]);
        for (int i = 2; i + 1 < xy.Length; i += 2) cairo_line_to(c, xy[i], xy[i + 1]);
    }

    /// <summary>Línea seguida que cambia de color de izquierda a derecha: en los bordes, al 22 % y al 78 %.</summary>
    public void Ribbon(ReadOnlySpan<float> xy, float thick, ReadOnlySpan<uint> colors)
    {
        nint p = cairo_pattern_create_linear(xy[0], 0, xy[^2], 0);
        Stop(p, 0, colors[0]);
        Stop(p, .22, colors[1]);
        Stop(p, .78, colors[2]);
        Stop(p, 1, colors[3]);
        Trace(xy);
        cairo_set_source(c, p);
        cairo_set_line_width(c, thick);
        cairo_set_line_join(c, 1);
        cairo_stroke(c);
        cairo_pattern_destroy(p);
    }

    /// <summary>Contorno cerrado, relleno.</summary>
    public void Blob(ReadOnlySpan<float> xy, uint fill, uint line, float thick)
    {
        Trace(xy);
        cairo_close_path(c);
        Color(fill);
        cairo_fill_preserve(c);
        Color(line);
        cairo_set_line_width(c, thick);
        cairo_set_line_join(c, 1);
        cairo_stroke(c);
    }

    /// <summary>Resplandor redondo que se apaga hacia fuera.</summary>
    public void Glow(float x, float y, float r, uint color)
    {
        nint p = cairo_pattern_create_radial(x, y, 0, x, y, r);
        Stop(p, 0, color);
        Stop(p, 1, color & 0xFFFFFF);
        cairo_new_path(c);
        cairo_arc(c, x, y, r, 0, Math.PI * 2);
        cairo_set_source(c, p);
        cairo_fill(c);
        cairo_pattern_destroy(p);
    }

    public void Triangle(uint color, float x1, float y1, float x2, float y2, float x3, float y3)
    {
        Color(color);
        cairo_new_path(c);
        cairo_move_to(c, x1, y1);
        cairo_line_to(c, x2, y2);
        cairo_line_to(c, x3, y3);
        cairo_close_path(c);
        cairo_fill(c);
    }

    void Lay(string s, float size, bool bold)
    {
        if (layout == 0)
        {
            layout = pango_cairo_create_layout(c);
            pango_cairo_context_set_font_options(pango_layout_get_context(layout), options);
            pango_layout_context_changed(layout);
            pango_layout_set_single_paragraph_mode(layout, 1);
        }
        pango_font_description_set_weight(font, bold ? 500 : 400);
        pango_font_description_set_absolute_size(font, size * 1024);
        pango_layout_set_font_description(layout, font);
        pango_layout_set_text(layout, s, -1);
    }

    /// <summary>align: 0 izquierda, 1 centro, 2 derecha. Centra en vertical y recorta con "…".</summary>
    public void Text(string s, float x, float y, float w, float h, float size, uint color, int align = 0, bool bold = false)
    {
        Lay(s, size, bold);
        pango_layout_set_width(layout, (int)(w * 1024));
        pango_layout_set_ellipsize(layout, 3);
        pango_layout_set_alignment(layout, align);
        int lw, lh;
        pango_layout_get_size(layout, &lw, &lh);
        Color(color);
        cairo_move_to(c, x, y + (h - lh / 1024f) / 2);
        pango_cairo_show_layout(c, layout);
        cairo_new_path(c);
    }

    public float Measure(string s, float size, bool bold = false)
    {
        Lay(s, size, bold);
        pango_layout_set_width(layout, -1);
        int w, h;
        pango_layout_get_size(layout, &w, &h);
        return w / 1024f;
    }

    /// <summary>Hora con dígitos de ancho fijo, para que no baile cada segundo.</summary>
    public float Digits(string s, float x, float y, float h, float size, uint color)
    {
        foreach (char ch in s)
        {
            float w = size * (ch == ':' ? .30f : .61f);
            Text(ch.ToString(), x - size, y, w + size * 2, h, size, color, 1, true);
            x += w;
        }
        return x;
    }

    public static nint LoadImage(string file)
    {
        nint s = cairo_image_surface_create_from_png(file);
        if (cairo_surface_status(s) == 0) return s;
        cairo_surface_destroy(s);
        return 0;
    }

    public void Image(nint img, float x, float y, float size)
    {
        double k = size / Math.Max(1, cairo_image_surface_get_width(img));
        cairo_save(c);
        cairo_translate(c, x, y);
        cairo_scale(c, k, k);
        cairo_set_source_surface(c, img, 0, 0);
        cairo_paint(c);
        cairo_restore(c);
    }

    // --- Lo que se ve en la ventana de la píldora ---

    static nint shown;
    static bool effects = true; // el escritorio sabe mostrar transparencias
    public static (int x, int y, int w, int h) Shown { get; private set; }

    /// <summary>Pone el dibujo en la ventana. Lo transparente deja pasar los clics a lo que haya detrás.</summary>
    public void Present(nint window, int x, int y)
    {
        cairo_surface_flush(surface);
        if (shown != 0) cairo_surface_destroy(shown);
        shown = cairo_surface_reference(surface);
        var before = Shown;
        Shown = (x, y, width, height);
        if (before != Shown)
        {
            Gtk.gtk_widget_set_size_request(window, width, height);
            Gtk.gdk_window_move_resize(Gtk.gtk_widget_get_window(window), x, y, width, height);
            Gtk.gtk_window_move(window, x, y);
        }
        bool now = Gtk.gdk_screen_is_composited(Gtk.gdk_screen_get_default()) != 0;
        if (before.w != width || before.h != height || now != effects) { effects = now; Shape(window); }
        Gtk.gtk_widget_queue_draw(window);
        Gtk.gdk_window_raise(Gtk.gtk_widget_get_window(window));
    }

    public static void Move(nint window, int x, int y)
    {
        Shown = (x, y, Shown.w, Shown.h);
        Gtk.gtk_window_move(window, x, y);
    }

    void Shape(nint window)
    {
        uint* p = (uint*)cairo_image_surface_get_data(surface);
        int stride = cairo_image_surface_get_stride(surface) / 4;
        var rows = new List<Gtk.Rect>();
        for (int y = 0; y < height; y++, p += stride)
        {
            int a = 0, b = width;
            while (a < b && p[a] >> 24 == 0) a++;
            while (b > a && p[b - 1] >> 24 == 0) b--;
            if (a == b) continue;
            if (rows.Count > 0 && rows[^1] is var last && last.x == a && last.w == b - a && last.y + last.h == y) rows[^1] = last with { h = last.h + 1 };
            else rows.Add(new() { x = a, y = y, w = b - a, h = 1 });
        }
        fixed (Gtk.Rect* r = CollectionsMarshal.AsSpan(rows))
        {
            nint region = cairo_region_create_rectangles(r, rows.Count);
            Gtk.gtk_widget_input_shape_combine_region(window, region);
            Gtk.gtk_widget_shape_combine_region(window, effects ? 0 : region); // sin transparencias, se recorta la silueta
            cairo_region_destroy(region);
        }
    }

    public static void Paint(nint cairo)
    {
        if (shown == 0) return;
        cairo_set_operator(cairo, 1 /* SOURCE: también lo transparente */);
        cairo_set_source_surface(cairo, shown, 0, 0);
        cairo_paint(cairo);
    }

    /// <summary>Guarda en PNG el ícono de una app, a partir de su archivo .desktop. Devuelve false si no tiene.</summary>
    public static bool SaveIcon(string desktop, string png)
    {
        if (WindowInfo.IconFile(desktop, Theme()) is not { } file) return false;
        nint image = Gtk.Pixbuf(file, 64);
        if (image == 0) return false;
        string temp = $"{png}.{Environment.ProcessId}";
        nint e = 0;
        int ok = Gtk.gdk_pixbuf_savev(image, temp, "png", 0, 0, &e);
        if (e != 0) Gtk.g_error_free(e);
        Gtk.g_object_unref(image);
        if (ok != 0) File.Move(temp, png, true);
        return ok != 0;
    }

    static string? theme;
    static string? Theme()
    {
        if (theme != null) return theme;
        nint name = 0, settings = Gtk.gtk_settings_get_default();
        if (settings != 0) name = Gtk.GetString(settings, "gtk-icon-theme-name");
        if (name == 0) return null;
        theme = Gtk.Str(name);
        Gtk.g_free(name);
        return theme;
    }

    public void Dispose()
    {
        if (layout != 0) Gtk.g_object_unref(layout);
        cairo_destroy(c);
        cairo_surface_destroy(surface);
    }
}
