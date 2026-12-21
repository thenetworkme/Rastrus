using System.Runtime.InteropServices;

namespace Rastro;

/// <summary>Píldora flotante, visible siempre; sin sesión es un botón para iniciarla. No toma el foco y solo se redibuja cuando algo cambia o avanza el segundo.</summary>
sealed unsafe class Pill
{
    public sealed record AppShare(long Id, string Name, string? Icon, double Share);

    const string Class = "RastroPildora";
    const uint Glass = 0xF2282929, Border = 0x24FFFFFF, Ink = 0xFFF7F7F5, Ink2 = 0xFFA6A7A3, Ink3 = 0xFF747571, Soft = 0x18FFFFFF, SoftHover = 0x30FFFFFF, Dark = 0xFF161717, Live = 0xFF58A6F7, Track = 0x22FFFFFF;
    const float Wide = 400, Short = 226, Idle = 158, High = 42, Margin = 8;
    const int HideAfter = 6_000, Clock = 1, Hide = 2, Slide = 3, MaxTasks = 5;

    static Pill self = null!;

    readonly Session session;
    readonly Func<string[]> projects;
    readonly Func<List<AppShare>> apps;
    readonly Func<List<TaskRow>> loadTasks;
    readonly Action<string, string> act;
    readonly Action<Exception> log;
    readonly nint hwnd;
    readonly Dictionary<long, nint> images = [];
    readonly List<(float x, float y, float w, float h, string cmd, string arg)> hits = [];
    List<AppShare> shares = [];
    List<TaskRow> tasks = [];
    string[] chips = [];
    string draft = "", field = ""; // lo que se está escribiendo y la orden que lo recibe
    bool typing;
    nint before; // ventana que tenía el foco antes de escribir
    (int x, int y)? place; // centro y borde superior de la pantalla, si se arrastró
    bool hidden; // escondida o escondiéndose
    float slide; // 0: a la vista, 1: fuera por arriba
    AppShare? current;
    int hover = -1;
    nint pressed = -1; // dónde se presionó el botón del mouse
    bool open, visible, tracking, covered = true; // oculta hasta saber qué hay al frente

    public Pill(Session session, Func<string[]> projects, Func<List<AppShare>> apps, Func<List<TaskRow>> tasks, Action<string, string> act, Action<Exception> log)
    {
        self = this;
        (this.session, this.projects, this.apps, loadTasks, this.act, this.log) = (session, projects, apps, tasks, act, log);
        nint inst = Native.GetModuleHandleW(0);
        fixed (char* cls = Class)
        {
            var c = new Native.WNDCLASSEX { cbSize = (uint)sizeof(Native.WNDCLASSEX), wndProc = &WndProc, instance = inst, className = cls, cursor = Native.LoadCursorW(0, 32649) };
            Native.RegisterClassExW(&c);
        }
        // LAYERED | TOPMOST | TOOLWINDOW | NOACTIVATE
        hwnd = Native.CreateWindowExW(0x80000 | 8 | 0x80 | 0x8000000, Class, "Rastro: sesión", 0x80000000, 0, 0, 0, 0, 0, 0, inst, 0);
    }

    float Scale => Native.GetDpiForWindow(hwnd) / 96f;

    public void SetApp(AppShare? app)
    {
        if (app?.Id == current?.Id) return;
        current = app;
        Update();
    }

    /// <summary>Con una app en pantalla completa la píldora estorba.</summary>
    public void SetCovered(bool value)
    {
        if (covered == value) return;
        covered = value;
        Update();
    }

    bool Mini => hidden && slide >= 1;

    /// <summary>Muestra la píldora; se vuelve a esconder tras un rato sin el mouse encima.</summary>
    public void Reveal()
    {
        hidden = false;
        Native.SetTimer(hwnd, Hide, HideAfter, 0);
        if (slide > 0) Native.SetTimer(hwnd, Slide, 15, 0);
        Update();
    }

    /// <summary>La píldora nunca toma el foco, salvo mientras se escribe una tarea o un proyecto.</summary>
    void Type(string command)
    {
        if (field != command) (field, draft) = (command, "");
        if (!typing)
        {
            typing = true;
            before = Native.GetForegroundWindow();
            Native.SetForegroundWindow(hwnd);
        }
        Update();
    }

    void StopTyping()
    {
        if (!typing) return;
        typing = false;
        if (Native.GetForegroundWindow() == hwnd && before != 0) Native.SetForegroundWindow(before);
        Native.SetTimer(hwnd, Hide, HideAfter, 0);
        Update();
    }

    void Key(char k)
    {
        switch (k)
        {
            case '\r' when draft.Trim().Length > 0:
                string text = draft;
                draft = "";
                act(field, text); // las tareas siguen abiertas para anotar otra
                if (field != "taskadd") StopTyping();
                return;
            case '\r': StopTyping(); return;
            case '\x1b': draft = ""; StopTyping(); return;
            case '\b': if (draft.Length > 0) draft = draft[..^(draft.Length > 1 && char.IsLowSurrogate(draft[^1]) ? 2 : 1)]; break;
            case '\x7f': draft = ""; break; // Ctrl+Retroceso
            case '\x16': draft += Clipboard(); break; // Ctrl+V
            default: if (char.IsControl(k)) return; draft += k; break;
        }
        int max = field == "taskadd" ? Program.MaxTask : Program.MaxProject;
        if (draft.Length > max) draft = draft[..max];
        Update();
    }

    string Clipboard()
    {
        if (Native.OpenClipboard(hwnd) == 0) return "";
        try
        {
            nint data = Native.GetClipboardData(13 /* texto Unicode */), p = data == 0 ? 0 : Native.GlobalLock(data);
            if (p == 0) return "";
            string s = new((char*)p);
            Native.GlobalUnlock(data);
            return string.Concat(s.Take(Program.MaxTask).Select(c => char.IsControl(c) ? ' ' : c));
        }
        finally { Native.CloseClipboard(); }
    }

    void Conceal()
    {
        if (typing) return;
        Native.POINT m;
        Native.RECT r;
        Native.GetCursorPos(&m);
        Native.GetWindowRect(hwnd, &r);
        if (visible && m.x >= r.left && m.x < r.right && m.y >= r.top && m.y < r.bottom) return; // se vuelve a mirar en 6 s
        Native.KillTimer(hwnd, Hide);
        hidden = true;
        open = false;
        hover = -1;
        Native.SetTimer(hwnd, Slide, 15, 0);
        Update();
    }

    void Step()
    {
        slide = covered ? hidden ? 1 : 0 : Math.Clamp(slide + (hidden ? .1f : -.1f), 0, 1);
        if (slide == (hidden ? 1 : 0)) Native.KillTimer(hwnd, Slide);
        Update();
    }

    public void Refresh()
    {
        if (!session.Active) return;
        if (open) (shares, tasks) = (apps(), loadTasks());
        Update();
    }

    public void Update()
    {
        bool show = !covered;
        if (!session.Active) open = false;
        if (!open && typing) { StopTyping(); return; } // vuelve a llamar aquí
        if (show) Draw();
        if (show && !visible && !hidden) Native.SetTimer(hwnd, Hide, HideAfter, 0);
        if (show != visible) Native.ShowWindow(hwnd, (visible = show) ? 8 : 0); // mostrar sin activar
        // El temporizador solo existe mientras el reloj corre y se ve: cada segundo en la píldora, cada minuto en la barra.
        int every = Mini ? 60_000 : 1000;
        if (show && session.State == SessionState.Running) Native.SetTimer(hwnd, Clock, (uint)(every - session.Elapsed(Program.Now) % every + 5), 0);
        else Native.KillTimer(hwnd, Clock);
    }

    void Draw()
    {
        if (Mini) { DrawMini(); return; }
        if (!session.Active) { DrawIdle(); return; }
        long ms = session.Elapsed(Program.Now), sec = ms / 1000;
        float s = Scale;
        bool on = session.State == SessionState.Running;
        if (open) chips = projects();
        float w = open ? Wide : Short;

        // Las etiquetas de proyecto pueden ocupar varias filas: primero se calcula el alto.
        var rows = new List<(string name, float x, float y, float w)>();
        float chipsEnd = 0, newX = 0, newY = 0, newW = 0;
        bool naming = field == "projectnew" && (typing || draft.Length > 0);
        if (open)
        {
            using var probe = new Canvas(1, 1);
            float cx = 22, cy = 190;
            foreach (string p in chips)
            {
                float cw = Math.Min(Wide - 44, probe.Measure(Label(p), 14) + 28);
                if (cx + cw > Wide - 22) { cx = 22; cy += 41; }
                rows.Add((p, cx, cy, cw));
                cx += cw + 7;
            }
            newW = naming ? 200 : probe.Measure("+  Nuevo", 14) + 28;
            if (cx + newW > Wide - 22) { cx = 22; cy += 41; }
            (newX, newY) = (cx, cy);
            chipsEnd = cy + 34;
        }
        // Si no caben todas, primero se quitan las completadas.
        var listed = tasks.Count > MaxTasks ? [.. tasks.Where(t => t.Done == 0).Take(MaxTasks)] : tasks;
        int more = tasks.Count(t => t.Done == 0) - listed.Count(t => t.Done == 0);
        float list = chipsEnd + 46, input = list + listed.Count * 32 + 2, tasksEnd = input + 34;
        float h = open ? tasksEnd + 50 + Math.Max(1, shares.Count) * 38 + 14 : High;

        hits.Clear();
        using var c = new Canvas((int)MathF.Ceiling(w * s), (int)MathF.Ceiling(h * s));
        float x0 = (w - Short) / 2;
        void Hit(float x, float y, float hw, float hh, string cmd, string arg = "") => hits.Add((x, y, hw, hh, cmd, arg));
        bool Over() => hover == hits.Count - 1;
        void Text(string t, float x, float y, float tw, float size, uint color, int align = 0, bool bold = false) => c.Text(t, x * s, y * s, tw * s, 22 * s, size * s, color, align, bold);
        void Toggle(float x, float y, float d)
        {
            Hit(x, y, d, d, on ? "pause" : "resume");
            c.Round(x * s, y * s, d * s, d * s, d * s / 2, Over() ? SoftHover : Soft);
            float m = x + d / 2, n = y + d / 2, u = d / 30;
            if (on)
            {
                c.Line(Ink, 3 * u * s, (m - 3.2f * u) * s, (n - 4.5f * u) * s, (m - 3.2f * u) * s, (n + 4.5f * u) * s);
                c.Line(Ink, 3 * u * s, (m + 3.2f * u) * s, (n - 4.5f * u) * s, (m + 3.2f * u) * s, (n + 4.5f * u) * s);
            }
            else c.Triangle(Ink, (m - 4 * u) * s, (n - 6 * u) * s, (m - 4 * u) * s, (n + 6 * u) * s, (m + 6.5f * u) * s, n * s);
        }

        c.Round(x0 * s + .5f, .5f, Short * s - 1, High * s - 1, High * s / 2, Glass, Border);
        c.Round((x0 + 16) * s, 17 * s, 8 * s, 8 * s, 4 * s, on ? Live : Ink3);
        c.Digits($"{sec / 3600}:{sec / 60 % 60:00}:{sec % 60:00}", (x0 + 33) * s, 0, High * s, 15.5f * s, on ? Ink : Ink2);
        if (current != null) Icon(c, current, x0 + 116, 11, 20, s);
        Toggle(x0 + 150, 6, 30);
        Hit(x0 + 186, 6, 30, 30, "open");
        c.Round((x0 + 186) * s, 6 * s, 30 * s, 30 * s, 15 * s, Over() ? SoftHover : Soft);
        float k = open ? -1 : 1, ax = x0 + 201;
        c.Line(Ink, 1.8f * s, (ax - 5) * s, (21 - 2.5f * k) * s, ax * s, (21 + 2.5f * k) * s, (ax + 5) * s, (21 - 2.5f * k) * s);

        // Campo para escribir. Se mide con un carácter extra porque los espacios finales no cuentan.
        void Field(string command, float x, float y, float fw, float radius, string label, string hint)
        {
            bool active = typing && field == command;
            string t = field == command ? draft : "";
            Hit(x, y, fw, 34, "type", command);
            c.Round(x * s, y * s, fw * s, 34 * s, radius * s, active || Over() ? SoftHover : Soft, active ? Live : 0, 1.2f * s);
            if (!active && t.Length == 0) { Text(label, x + 12, y + 6, fw - 16, 14, Ink2); return; }
            float Width(string v) => (c.Measure(v + "|", 14.5f * s) - c.Measure("|", 14.5f * s)) / s;
            while (t.Length > 0 && Width(t) > fw - 28) t = t[1..]; // se ve el final
            if (t.Length == 0) Text(hint, x + 16, y + 6, fw - 20, 14, Ink3);
            else Text(t, x + 12, y + 6, fw - 14, 14.5f, Ink);
            float caret = x + 13 + Width(t);
            if (active) c.Line(Ink, 1.3f * s, caret * s, (y + 9) * s, caret * s, (y + 25) * s);
        }

        if (open)
        {
            c.Round(.5f, 50 * s, w * s - 1, (h - 50) * s - 1, 28 * s, Glass, Border);
            string since = $"a las {DateTimeOffset.FromUnixTimeMilliseconds(session.Started).LocalDateTime:H:mm}";
            Text(session.State switch { SessionState.Away => $"En pausa por ausencia. Empezó {since}", SessionState.Paused => $"En pausa. Empezó {since}", _ => $"Empezó {since}" }, 22, 68, 356, 14, Ink2);
            float end = c.Digits($"{sec / 3600}:{sec / 60 % 60:00}", 20 * s, 88 * s, 66 * s, 52 * s, Ink);
            c.Digits($"{sec % 60:00}", end + 7 * s, 98 * s, 66 * s, 20 * s, Ink2);
            Toggle(230, 101, 42);
            Hit(280, 101, 98, 42, "stop");
            c.Round(280 * s, 101 * s, 98 * s, 42 * s, 21 * s, Over() ? 0xFFDCDCD9 : Ink);
            Text("Terminar", 280, 111, 98, 15, Dark, 1, true);

            Text("Proyecto", 22, 160, 200, 14, Ink2);
            foreach (var (name, x, y, cw) in rows)
            {
                bool chosen = name == session.Project;
                Hit(x, y, cw, 34, "project", name);
                c.Round(x * s, y * s, cw * s, 34 * s, 17 * s, chosen ? Ink : Over() ? SoftHover : Soft);
                Text(Label(name), x + 8, y + 6, cw - 16, 14, chosen ? Dark : Ink2, 1);
            }

            Field("projectnew", newX, newY, newW, 17, "+  Nuevo", "Nombre y Enter");

            Text("Tareas", 22, chipsEnd + 16, 100, 14, Ink2);
            if (more > 0) Text($"y {more} más en la ventana", 178, chipsEnd + 16, 200, 14, Ink3, 2);
            float ty = list;
            foreach (var t in listed)
            {
                bool done = t.Done != 0;
                Hit(16, ty, Wide - 32, 32, done ? "taskundo" : "taskdone", t.Id.ToString());
                if (Over()) c.Round(16 * s, ty * s, (Wide - 32) * s, 32 * s, 10 * s, Soft);
                c.Round(23 * s, (ty + 7) * s, 18 * s, 18 * s, 9 * s, done ? Ink : 0, done ? Ink : Ink3, 1.5f * s);
                if (done) c.Line(Dark, 1.8f * s, 28 * s, (ty + 16.3f) * s, 31 * s, (ty + 19.3f) * s, 36.5f * s, (ty + 13) * s);
                Text(t.Text, 52, ty + 5, 322, 14.5f, done ? Ink3 : Ink);
                if (done) c.Line(Ink3, 1.2f * s, 52 * s, (ty + 16.5f) * s, (52 + Math.Min(322, c.Measure(t.Text, 14.5f * s) / s)) * s, (ty + 16.5f) * s);
                ty += 32;
            }
            Field("taskadd", 16, input, Wide - 32, 12, "+  Añadir tarea", "Escribe y pulsa Enter");

            Text("En esta sesión", 22, tasksEnd + 16, 200, 14, Ink2);
            float ry = tasksEnd + 48;
            if (shares.Count == 0) Text("Todavía no hay suficiente actividad.", 22, ry + 2, 356, 14, Ink3);
            foreach (var a in shares)
            {
                Icon(c, a, 22, ry + 1, 24, s);
                Text(a.Name, 57, ry + 2, 134, 14.5f, Ink);
                c.Round(200 * s, (ry + 10) * s, 124 * s, 6 * s, 3 * s, Track);
                c.Round(200 * s, (ry + 10) * s, (float)Math.Max(6, 124 * a.Share) * s, 6 * s, 3 * s, Ink);
                Text($"{a.Share * 100:0}%", 330, ry + 2, 48, 14, Ink2, 2);
                ry += 38;
            }
        }

        var (px, py) = Place();
        c.Present(hwnd, px - (int)(w * s / 2), Top(py, s));
    }

    /// <summary>Barra mínima pegada al borde. Con sesión: punto de estado, ícono de la app y minutos. Sin sesión: una línea oscura.</summary>
    void DrawMini()
    {
        float s = Scale;
        hits.Clear();
        var (x, y) = Place();
        if (!session.Active)
        {
            const float W = 96, H = 7, Bar = 60;
            using var line = new Canvas((int)MathF.Ceiling(W * s), (int)MathF.Ceiling(H * s));
            line.Round(0, 0, W * s, H * s, 1, 0x01000000); // zona invisible que facilita apuntar
            line.Round((W - Bar) / 2 * s, -4 * s, Bar * s, 8.5f * s, 4 * s, 0xE6282929, 0x66FFFFFF);
            line.Present(hwnd, x - (int)(W * s / 2), y);
            return;
        }

        const float Tall = 17, Size = 11;
        bool on = session.State == SessionState.Running;
        string time = Minutes(session.Elapsed(Program.Now));
        float text;
        using (var probe = new Canvas(1, 1)) text = probe.Measure(time, Size * s, true) / s;
        float left = current != null ? 35 : 19, w = left + text + 10;
        using var c = new Canvas((int)MathF.Ceiling(w * s), (int)MathF.Ceiling(Tall * s));
        c.Round(.5f, -10 * s, w * s - 1, (Tall + 10) * s - 1, 7 * s, Glass, Border); // la parte de arriba queda fuera
        c.Round(9 * s, 5.5f * s, 5 * s, 5 * s, 2.5f * s, on ? Live : Ink3);
        if (current != null) Icon(c, current, 19, 2, 12, s);
        c.Text(time, left * s, 0, (text + 4) * s, 16 * s, Size * s, on ? Ink : Ink2, 0, true);
        c.Present(hwnd, x - (int)(w * s / 2), y);
    }

    static string Minutes(long ms)
    {
        long m = ms / 60_000;
        return m < 60 ? $"{m} min" : $"{m / 60} h {m % 60:00}";
    }

    int Top(int edge, float s) => edge + (int)((Margin - slide * slide * (High + Margin)) * s);

    void DrawIdle()
    {
        float s = Scale;
        hits.Clear();
        hits.Add((0, 0, Idle, High, "start", ""));
        using var c = new Canvas((int)MathF.Ceiling(Idle * s), (int)MathF.Ceiling(High * s));
        c.Round(.5f, .5f, Idle * s - 1, High * s - 1, High * s / 2, Glass, Border);
        c.Round(6 * s, 6 * s, 30 * s, 30 * s, 15 * s, hover == 0 ? SoftHover : Soft);
        c.Triangle(Ink, 17 * s, 15 * s, 17 * s, 27 * s, 27.5f * s, 21 * s);
        c.Text("Iniciar sesión", 45 * s, 10 * s, 108 * s, 22 * s, 14.5f * s, hover == 0 ? Ink : Ink2);
        var (x, y) = Place();
        c.Present(hwnd, x - (int)(Idle * s / 2), Top(y, s));
    }

    static string Label(string project) => project.Length == 0 ? "Sin proyecto" : project;

    void Icon(Canvas c, AppShare a, float x, float y, float size, float s)
    {
        if (!images.TryGetValue(a.Id, out nint img)) images[a.Id] = img = a.Icon == null ? 0 : Canvas.LoadImage(a.Icon);
        if (img != 0) { c.Image(img, x * s, y * s, size * s); return; }
        c.Round(x * s, y * s, size * s, size * s, size * s * .28f, SoftHover);
        c.Text(a.Name[..1].ToUpperInvariant(), x * s, y * s, size * s, size * s, size * .55f * s, Ink, 1, true);
    }

    (int x, int y) Place()
    {
        if (place is { } p) return p;
        Native.RECT r;
        Native.SystemParametersInfoW(0x30 /* área de trabajo */, 0, &r, 0);
        return ((r.left + r.right) / 2, r.top);
    }

    int Find(nint l)
    {
        float s = Scale, x = (short)(l & 0xFFFF) / s, y = (short)(l >> 16 & 0xFFFF) / s;
        return hits.FindIndex(b => x >= b.x && x < b.x + b.w && y >= b.y && y < b.y + b.h);
    }

    void Hover(int i)
    {
        if (i == hover) return;
        hover = i;
        Update();
    }

    [UnmanagedCallersOnly]
    static nint WndProc(nint h, uint msg, nint w, nint l)
    {
        try
        {
            var p = self;
            switch (msg)
            {
                case Native.WM_TIMER:
                    if (w == Hide) p.Conceal();
                    else if (w == Slide) p.Step();
                    else p.Update();
                    return 0;
                case 0x2A1 when p.hidden: p.Reveal(); return 0; // WM_MOUSEHOVER: el mouse se detuvo en la barra, no solo pasó
                case 0x21: return 3; // WM_MOUSEACTIVATE: no tomar el foco
                case 0x200: // WM_MOUSEMOVE
                    if (!p.tracking)
                    {
                        var t = new Native.TRACKMOUSEEVENT { cbSize = (uint)sizeof(Native.TRACKMOUSEEVENT), flags = 3 /* salir y detenerse */, hwnd = h, hover = 120 };
                        p.tracking = Native.TrackMouseEvent(&t) != 0;
                    }
                    if ((w & 1) != 0 && p.pressed != -1 && Math.Abs((short)l - (short)p.pressed) + Math.Abs((short)(l >> 16) - (short)(p.pressed >> 16)) > 5)
                    {
                        p.pressed = -1; // se arrastra desde cualquier punto; un clic quieto pulsa el botón
                        Native.ReleaseCapture();
                        Native.SendMessageW(h, 0xA1, 2, 0);
                        return 0;
                    }
                    if (p.hidden) return 0;
                    p.Hover(p.Find(l));
                    return 0;
                case 0x2A3:
                    p.tracking = false;
                    if (p.hidden) return 0;
                    Native.SetTimer(h, Hide, HideAfter, 0); // los 6 s cuentan desde que sale el mouse
                    p.Hover(-1);
                    return 0; // WM_MOUSELEAVE
                case 0x201: p.pressed = l; return 0; // WM_LBUTTONDOWN
                case 0x102 when p.typing: p.Key((char)w); return 0; // WM_CHAR
                case 6 when (w & 0xFFFF) == 0: p.StopTyping(); return 0; // WM_ACTIVATE: se fue a otra ventana; lo escrito queda
                case 0x232: // WM_EXITSIZEMOVE
                    Native.RECT r;
                    Native.GetWindowRect(h, &r);
                    var mi = new Native.MONITORINFO { cbSize = (uint)sizeof(Native.MONITORINFO) };
                    Native.GetMonitorInfoW(Native.MonitorFromWindow(h, 2), &mi);
                    p.place = ((r.left + r.right) / 2, mi.work.top); // siempre vuelve al borde superior
                    p.Update();
                    return 0;
                case 0x7E or 0x2E0: // cambió la pantalla o su escala
                    if (msg == 0x7E) p.place = null;
                    p.Update();
                    return 0;
                case Native.WM_LBUTTONUP:
                    if (p.hidden) { p.pressed = -1; p.Reveal(); return 0; }
                    int i = p.pressed == -1 ? -1 : p.Find(l);
                    p.pressed = -1;
                    if (i < 0) return 0;
                    var (_, _, _, _, cmd, arg) = p.hits[i];
                    if (cmd == "open") { p.open = !p.open; p.hover = -1; p.Refresh(); }
                    else if (cmd == "type") p.Type(arg);
                    else p.act(cmd, arg);
                    return 0;
            }
        }
        catch (Exception e) { self?.log(e); }
        return Native.DefWindowProcW(h, msg, w, l);
    }
}
