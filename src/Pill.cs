using System.Runtime.InteropServices;

namespace Rastro;

/// <summary>Píldora flotante, visible siempre; sin sesión es un botón para iniciarla. No toma el foco y solo se redibuja cuando algo cambia o avanza el segundo.</summary>
sealed unsafe class Pill
{
    public sealed record AppShare(long Id, string Name, string? Icon, double Share, long Ms = 0)
    {
        public AppKind Kind { get; init; }
    }

    const string Class = "RastroPildora";
    const uint Glass = 0xF2282929, Panel = 0xF82A2B2B, Card = 0xFF1B1C1C, Border = 0x24FFFFFF, Ink = 0xFFF7F7F5, Ink2 = 0xFFA6A7A3, Ink3 = 0xFF747571, Soft = 0x18FFFFFF, SoftHover = 0x30FFFFFF, Dark = 0xFF161717, Live = 0xFF58A6F7, Track = 0x22FFFFFF, Green = 0xFF3DD17A, Red = 0xFFE5484D;
    const float Wide = 400, Short = 226, Idle = 196, High = 42, Margin = 8;
    const int HideAfter = 6_000, Clock = 1, Hide = 2, Slide = 3, MaxTasks = 5;
    const int SessionTab = 0, TasksTab = 1;
    const string All = "\n"; // filtro "Todas"; no puede ser el nombre de un proyecto

    static Pill self = null!;

    readonly Session session;
    readonly Pomodoro pomodoro;
    readonly Func<string[]> projects;
    readonly Func<(double focus, List<AppShare> apps)> today;
    readonly Func<List<TaskRow>> loadTasks;
    readonly Action<string, string> act;
    readonly Action<Exception> log;
    readonly nint hwnd;
    readonly Dictionary<long, nint> images = [];
    readonly List<(float x, float y, float w, float h, string cmd, string arg)> hits = [];
    double focus; // parte del tiempo de hoy que fue en sesión
    int tab;
    string? filter; // proyecto cuyas tareas se ven; null: todas
    bool choosing, showDone, pinned; // proyectos y completadas desplegados; fijada: no se esconde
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

    public Pill(Session session, Pomodoro pomodoro, Func<string[]> projects, Func<(double, List<AppShare>)> today, Func<List<TaskRow>> tasks, Action<string, string> act, Action<Exception> log)
    {
        self = this;
        (this.session, this.pomodoro, this.projects, this.today, loadTasks, this.act, this.log) = (session, pomodoro, projects, today, tasks, act, log);
        nint inst = Native.GetModuleHandleW(0);
        fixed (char* cls = Class)
        {
            var c = new Native.WNDCLASSEX { cbSize = (uint)sizeof(Native.WNDCLASSEX), wndProc = &WndProc, instance = inst, className = cls, cursor = Native.LoadCursorW(0, 32649) };
            Native.RegisterClassExW(&c);
        }
        // LAYERED | TOPMOST | TOOLWINDOW | NOACTIVATE
        hwnd = Native.CreateWindowExW(0x80000 | 8 | 0x80 | 0x8000000, Class, "Rastro: sesión", 0x80000000, 0, 0, 0, 0, 0, 0, inst, 0);
    }

    SessionRow? cut; // sesión que se cortó y se puede seguir

    public void SetCut(SessionRow? value)
    {
        if (value?.Id == cut?.Id) return;
        cut = value;
        hover = -1;
        if (cut != null) Reveal();
        else Update();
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
                // Las tareas siguen abiertas para anotar otra. Una tarea va al proyecto que se está viendo o al de la sesión.
                act(field, field == "taskadd" ? (tab == TasksTab && filter != null ? filter : session.Project) + "\n" + text : text);
                if (field != "taskadd") { choosing = false; StopTyping(); }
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
        if (typing || pinned) return;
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
        if (open) ((focus, shares), tasks) = (today(), loadTasks());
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
        long now = Program.Now;
        if (show && Counting) Native.SetTimer(hwnd, Clock, (uint)((pomodoro.On ? pomodoro.Left(session, now) % every : every - session.Elapsed(now) % every) + 5), 0);
        else Native.KillTimer(hwnd, Clock);
    }

    /// <summary>El reloj que se ve avanza: hay trabajo en marcha o un descanso de pomodoro.</summary>
    bool Counting => session.State == SessionState.Running || pomodoro.Break;
    uint Dot => pomodoro.Break ? Green : session.State == SessionState.Running ? Live : Ink3;

    /// <summary>Lo que falta, hacia arriba: 25:00 al empezar y 0:01 en el último segundo.</summary>
    static string Countdown(long ms) => $"{(ms + 999) / 60_000}:{(ms + 999) / 1000 % 60:00}";

    void Draw()
    {
        if (Mini) { DrawMini(); return; }
        if (!session.Active) { DrawIdle(); return; }
        long now = Program.Now, ms = session.Elapsed(now), sec = ms / 1000, left = pomodoro.On ? pomodoro.Left(session, now) : 0;
        float s = Scale;
        bool on = session.State == SessionState.Running;
        const float Left = 12, Inner = Wide - 24, Pad = 28, Gap = 10; // tarjetas: borde, ancho, margen del texto
        const float Input = 34, Row = 32;
        float tabs = pomodoro.On ? 218 : 172, top0 = tabs + 56; // el pomodoro añade una fila con sus bloques

        // Primero se calcula el alto: las etiquetas de proyecto y las tareas ocupan varias filas.
        bool naming = field == "projectnew" && (typing || draft.Length > 0);
        var rows = new List<(string? name, float x, float y, float w)>();
        float chipsHigh = 0, newX = 0, newY = 0, newW = 0;
        if (open && tab == TasksTab)
        {
            string[] with = [.. tasks.Where(t => t.Done == 0 && t.Project.Length > 0).Select(t => t.Project).Distinct()];
            if (filter is { Length: > 0 } && !with.Contains(filter) && !(typing || draft.Length > 0)) filter = null; // ya no le queda ninguna
            using var probe = new Canvas(1, 1);
            float cx = Left, cy = 0;
            foreach (string? p in (string?[])[null, "", .. with])
            {
                float cw = Math.Min(180, probe.Measure(p == null ? "Todas" : Label(p), 13.5f) + 26);
                if (cx + cw > Wide - Left) { cx = Left; cy += 38; }
                if (cy > 38) break; // dos filas como máximo
                rows.Add((p, cx, cy, cw));
                cx += cw + 6;
            }
            chipsHigh = rows[^1].y + 32 + Gap;
        }
        if (open && tab == SessionTab && choosing)
        {
            chips = projects();
            using var probe = new Canvas(1, 1);
            float cx = Pad, cy = 0;
            foreach (string p in chips)
            {
                float cw = Math.Min(Wide - Pad * 2, probe.Measure(Label(p), 14) + 28);
                if (cx + cw > Wide - Pad) { cx = Pad; cy += 41; }
                rows.Add((p, cx, cy, cw));
                cx += cw + 7;
            }
            newW = naming ? 200 : probe.Measure("+  Nuevo", 14) + 28;
            if (cx + newW > Wide - Pad) { cx = Pad; cy += 41; }
            (newX, newY) = (cx, cy);
            chipsHigh = cy + Input + 16;
        }
        var shown = tasks.Where(t => t.Done == 0 && (filter == null || t.Project == filter)).ToList();
        var listed = shown.Take(MaxTasks).ToList();
        var done = tasks.Where(t => t.Done != 0).OrderBy(t => t.Done).ToList();
        int pending = tasks.Count(t => t.Done == 0), more = shown.Count - listed.Count, reached = Array.FindLastIndex(Progress.Steps, x => ms >= x.minutes * 60_000L);
        if (done.Count == 0) showDone = false;
        float High2(TaskRow t) => filter == null && t.Project.Length > 0 ? 48 : Row; // con el proyecto debajo
        string? next = tasks.Find(t => t.Done == 0)?.Text;
        float useHigh = 70 + Math.Max(1, shares.Count) * 30 + 8, taskHigh = (next == null ? 44 : 70) + 8 + Input + 6, projectHigh = 60 + chipsHigh, pomodoroHigh = 60;
        float listHigh = 8 + (listed.Count == 0 ? 36 : listed.Sum(High2)) + 4 + Input + 8 + (more > 0 ? 28 : 0);
        float stepHigh = 4 + 50 * ((reached >= 0 ? 1 : 0) + (reached + 1 < Progress.Steps.Length ? 1 : 0)), doneHigh = 44 + (showDone ? done.TakeLast(MaxTasks).Sum(High2) + 8 : 0);
        float h = !open ? High : top0 + 12 + (tab == TasksTab ? chipsHigh + listHigh + stepHigh + doneHigh + Gap * 2 : useHigh + taskHigh + projectHigh + pomodoroHigh + Gap * 3);
        float w = open ? Wide : Short;

        hits.Clear();
        using var c = new Canvas((int)MathF.Ceiling(w * s), (int)MathF.Ceiling(h * s));
        float x0 = (w - Short) / 2;
        void Hit(float x, float y, float hw, float hh, string cmd, string arg = "") => hits.Add((x, y, hw, hh, cmd, arg));
        bool Over() => hover == hits.Count - 1;
        void Text(string t, float x, float y, float tw, float size, uint color, int align = 0, bool bold = false) => c.Text(t, x * s, y * s, tw * s, 22 * s, size * s, color, align, bold);
        void Box(float x, float y, float bw, float bh, float r, uint fill, uint border = 0) => c.Round(x * s, y * s, bw * s, bh * s, r * s, fill, border);
        void Stroke(uint color, float thick, params ReadOnlySpan<float> xy)
        {
            Span<float> to = stackalloc float[xy.Length];
            for (int i = 0; i < to.Length; i++) to[i] = xy[i] * s;
            c.Line(color, thick * s, to);
        }
        void Chevron(float x, float y, bool down)
        {
            if (down) Stroke(Ink2, 1.7f, x - 4.5f, y - 2.2f, x, y + 2.3f, x + 4.5f, y - 2.2f);
            else Stroke(Ink2, 1.7f, x - 2.2f, y - 4.5f, x + 2.3f, y, x - 2.2f, y + 4.5f);
        }
        void Toggle(float x, float y, float d)
        {
            Hit(x, y, d, d, on ? "pause" : "resume");
            Box(x, y, d, d, d / 2, Over() ? SoftHover : Soft);
            float m = x + d / 2, n = y + d / 2, u = d / 30;
            if (on)
            {
                Stroke(Ink, 3 * u, m - 3.2f * u, n - 4.5f * u, m - 3.2f * u, n + 4.5f * u);
                Stroke(Ink, 3 * u, m + 3.2f * u, n - 4.5f * u, m + 3.2f * u, n + 4.5f * u);
            }
            else c.Triangle(Ink, (m - 4 * u) * s, (n - 6 * u) * s, (m - 4 * u) * s, (n + 6 * u) * s, (m + 6.5f * u) * s, n * s);
        }

        float TaskLine(TaskRow t, float y)
        {
            const float Tx = Pad + 30, Tw = Wide - Pad - Tx;
            bool did = t.Done != 0;
            float high = High2(t);
            Hit(Left + 6, y, Inner - 12, high, did ? "taskundo" : "taskdone", t.Id.ToString());
            if (Over()) Box(Left + 6, y, Inner - 12, high, 10, Soft);
            c.Round(Pad * s, (y + 7) * s, 18 * s, 18 * s, 9 * s, did ? Ink : 0, did ? Ink : Ink3, 1.5f * s);
            if (did) Stroke(Dark, 1.8f, Pad + 5, y + 16.3f, Pad + 8, y + 19.3f, Pad + 13.5f, y + 13);
            Text(t.Text, Tx, y + 5, Tw, 14.5f, did ? Ink3 : Ink);
            if (did) Stroke(Ink3, 1.2f, Tx, y + 16.5f, Tx + Math.Min(Tw, c.Measure(t.Text, 14.5f * s) / s), y + 16.5f);
            if (high > Row) Text(t.Project, Tx, y + 23, Tw, 12.5f, Ink3);
            return high;
        }

        c.Round(x0 * s + .5f, .5f, Short * s - 1, High * s - 1, High * s / 2, Glass, Border);
        Box(x0 + 16, 17, 8, 8, 4, Dot);
        c.Digits(pomodoro.On ? Countdown(left) : $"{sec / 3600}:{sec / 60 % 60:00}:{sec % 60:00}", (x0 + 33) * s, 0, High * s, 15.5f * s, Counting ? Ink : Ink2);
        if (current != null) Icon(c, current, x0 + 116, 11, 20, s);
        Toggle(x0 + 150, 6, 30);
        Hit(x0 + 186, 6, 30, 30, "open");
        Box(x0 + 186, 6, 30, 30, 15, Over() ? SoftHover : Soft);
        float k = open ? -1 : 1, ax = x0 + 201;
        Stroke(Ink, 1.8f, ax - 5, 21 - 2.5f * k, ax, 21 + 2.5f * k, ax + 5, 21 - 2.5f * k);

        // Campo para escribir. Se mide con un carácter extra porque los espacios finales no cuentan.
        void Field(string command, float x, float y, float fw, float radius, string label, string hint, bool bare = false)
        {
            bool active = typing && field == command;
            string t = field == command ? draft : "";
            Hit(x, y, fw, Input, "type", command);
            c.Round(x * s, y * s, fw * s, Input * s, radius * s, active || Over() ? bare ? Soft : SoftHover : bare ? 0 : Soft, active ? Live : 0, 1.2f * s);
            if (!active && t.Length == 0)
            {
                if (!bare) { Text(label, x + 12, y + 6, fw - 16, 14, Ink2); return; }
                Stroke(Ink2, 1.6f, x + 12, y + 17, x + 22, y + 17);
                Stroke(Ink2, 1.6f, x + 17, y + 12, x + 17, y + 22);
                Text(label, x + 36, y + 6, fw - 44, 14.5f, Over() ? Ink2 : Ink3);
                return;
            }
            float Width(string v) => (c.Measure(v + "|", 14.5f * s) - c.Measure("|", 14.5f * s)) / s;
            while (t.Length > 0 && Width(t) > fw - 28) t = t[1..]; // se ve el final
            if (t.Length == 0) Text(hint, x + 16, y + 6, fw - 20, 14, Ink3);
            else Text(t, x + 12, y + 6, fw - 14, 14.5f, Ink);
            float caret = x + 13 + Width(t);
            if (active) Stroke(Ink, 1.3f, caret, y + 9, caret, y + 25);
        }

        // Fase y bloque arriba; debajo del reloj, los completados, la hora del cambio y una barra por bloque.
        void PomodoroHead()
        {
            uint color = pomodoro.Break ? Green : Live;
            string phase = !pomodoro.Break ? "Enfoque" : pomodoro.Round == Pomodoro.Rounds ? "Descanso largo" : "Descanso", chip = $"{phase} · Bloque {pomodoro.Round} de {Pomodoro.Rounds}";
            Box(18, 63, c.Measure(chip, 14 * s) / s + 46, 32, 16, Soft);
            Box(29, 73.5f, 13, 12, 6, color); // tomate
            Stroke(color, 1.6f, 35.5f, 73, 38.5f, 69.5f);
            Text(chip, 50, 68, 240, 14, Ink);

            int complete = pomodoro.Break ? pomodoro.Round : pomodoro.Round - 1;
            Text($"{complete} de {Pomodoro.Rounds} completados", 20, 164, 180, 13.5f, Ink2);
            Text(pomodoro.Break ? $"Sigue a las {Hour(now + left)}" : session.State switch { SessionState.Running => $"Descanso a las {Hour(now + left)}", SessionState.Away => "En pausa por ausencia", _ => "En pausa" }, 200, 164, 180, 13.5f, Ink2, 2);
            const float Space = 6, Each = (Wide - 40 - Space * (Pomodoro.Rounds - 1)) / Pomodoro.Rounds;
            for (int i = 0; i < Pomodoro.Rounds; i++)
            {
                float bx = 20 + i * (Each + Space), part = i < complete ? 1 : i == complete && !pomodoro.Break ? 1 - left / (float)pomodoro.Length : 0;
                Box(bx, 194, Each, 7, 3.5f, Track);
                if (part > 0) Box(bx, 194, Math.Max(7, Each * part), 7, 3.5f, Live);
            }
        }

        if (open)
        {
            c.Round(.5f, 50 * s, w * s - 1, (h - 50) * s - 1, 26 * s, Panel, Border);
            string since = $"a las {Hour(session.Started)}";
            if (pomodoro.On) PomodoroHead();
            else Text(session.State switch { SessionState.Away => $"En pausa por ausencia. Empezó {since}", SessionState.Paused => $"En pausa. Empezó {since}", _ => $"Empezó {since}" }, 22, 69, 272, 14, Ink2);
            Hit(306, 62, 34, 34, "pin");
            Box(306, 62, 34, 34, 17, pinned ? Ink : Over() ? SoftHover : Soft);
            uint pin = pinned ? Dark : Ink; // chincheta
            Stroke(pin, 1.6f, 318.5f, 72, 327.5f, 72);
            Stroke(pin, 1.6f, 320.5f, 72, 320.5f, 78, 317.5f, 81, 328.5f, 81, 325.5f, 78, 325.5f, 72);
            Stroke(pin, 1.6f, 323, 81, 323, 87);
            Hit(348, 62, 34, 34, "window");
            Box(348, 62, 34, 34, 17, Over() ? SoftHover : Soft);
            Stroke(Ink, 1.7f, 360, 84, 370.5f, 73.5f); // flecha: abre la ventana
            Stroke(Ink, 1.7f, 362.5f, 73.5f, 370.5f, 73.5f, 370.5f, 81.5f);

            string[] clock = pomodoro.On ? Countdown(left).Split(':') : [$"{sec / 3600}:{sec / 60 % 60:00}", $"{sec % 60:00}"];
            float end = c.Digits(clock[0], 20 * s, 98 * s, 62 * s, 54 * s, Ink);
            c.Digits(pomodoro.On ? ":" + clock[1] : clock[1], end + 7 * s, 107 * s, 62 * s, 21 * s, Ink2);
            Toggle(218, 108, 44);
            Hit(270, 108, 112, 44, "stop");
            Box(270, 108, 112, 44, 22, Over() ? SoftHover : Soft);
            Box(285, 123, 14, 14, 3.5f, Ink);
            Text("Terminar", 307, 119, 70, 14.5f, Ink, 0, true);

            Box(Left, tabs, Inner, 46, 15, Card);
            for (int i = 0; i < 2; i++)
            {
                bool chosen = tab == i;
                float tx = Left + 4 + i * (Inner - 8) / 2, tw = (Inner - 8) / 2;
                Hit(tx, tabs + 4, tw, 38, "tab", i.ToString());
                if (chosen) Box(tx, tabs + 4, tw, 38, 12, SoftHover);
                Text(i == 0 ? "Sesión" : pending > 0 ? $"Tareas  {pending}" : "Tareas", tx, tabs + 12, tw, 14.5f, chosen || Over() ? Ink : Ink2, 1, chosen);
            }

            float y = top0;
            if (tab == TasksTab)
            {
                foreach (var (name, x, dy, cw) in rows)
                {
                    bool chosen = name == filter;
                    Hit(x, y + dy, cw, 32, "filter", name ?? All);
                    Box(x, y + dy, cw, 32, 16, chosen ? Ink : Over() ? SoftHover : Card);
                    Text(name == null ? "Todas" : Label(name), x + 8, y + dy + 5, cw - 16, 13.5f, chosen ? Dark : Ink2, 1);
                }
                y += chipsHigh;

                Box(Left, y, Inner, listHigh, 18, Card);
                float ty = y + 8;
                if (listed.Count == 0) { Text("Nada pendiente aquí.", Pad, ty + 6, 300, 14.5f, Ink3); ty += 36; }
                foreach (var t in listed) ty += TaskLine(t, ty);
                if (more > 0) { Text($"y {more} más en la ventana", Pad + 30, ty + 2, 300, 14, Ink3); ty += 28; }
                Field("taskadd", Left + 6, ty + 4, Inner - 12, 12, filter is { Length: > 0 } ? $"Añadir a {filter}" : "Añadir tarea", "Escribe y pulsa Enter", true);
                y += listHigh + Gap;

                float StepLine(int minutes, int xp, bool earned, float top)
                {
                    double at = ms / 60_000d;
                    string chip = $"+{xp} XP";
                    float cw = c.Measure(chip, 12.5f * s) / s + 18;
                    Box(Pad, top + 11, cw, 24, 12, Soft);
                    Text(chip, Pad, top + 12, cw, 12.5f, Ink, 1);
                    Text(earned ? $"{minutes} minutos en la sesión" : $"Quédate {Math.Ceiling(minutes - at):0} min más", Pad + cw + 10, top + 12, 190, 14.5f, Ink);
                    Text(earned ? "Ganado" : $"{Math.Floor(at):0} de {minutes}", 272, top + 12, 100, 13.5f, earned ? Ink : Ink2, 2);
                    Box(Pad, top + 42, Wide - Pad * 2, 3, 1.5f, Track);
                    Box(Pad, top + 42, (float)Math.Max(3, (Wide - Pad * 2) * Math.Min(1, at / minutes)), 3, 1.5f, earned ? Ink : Live);
                    return 50;
                }
                Box(Left, y, Inner, stepHigh, 18, Card);
                float sy = y;
                if (reached >= 0) sy += StepLine(Progress.Steps[reached].minutes, Progress.Steps[reached].xp, true, sy);
                if (reached + 1 < Progress.Steps.Length) StepLine(Progress.Steps[reached + 1].minutes, Progress.Steps[reached + 1].xp, false, sy);
                y += stepHigh + Gap;

                Box(Left, y, Inner, doneHigh, 18, Card);
                if (done.Count > 0) Hit(Left, y, Inner, 44, "showdone");
                Text("Hechas en esta sesión", Pad, y + 11, 240, 14.5f, done.Count > 0 ? Ink : Ink2);
                Text(done.Count.ToString(), 250, y + 11, 100, 14.5f, Ink2, 2);
                if (done.Count > 0) Chevron(364, y + 22, showDone);
                float dy2 = y + 44;
                if (showDone) foreach (var t in done.TakeLast(MaxTasks)) dy2 += TaskLine(t, dy2);
            }
            else
            {
                Box(Left, y, Inner, useHigh, 18, Card);
                Text($"{focus * 100:0}% en sesión", Pad, y + 14, 240, 18, Ink);
                Text("hoy", 272, y + 14, 100, 14, Ink2, 2);
                Box(Pad, y + 48, Wide - Pad * 2, 6, 3, Track);
                if (focus > 0) Box(Pad, y + 48, (float)Math.Max(6, (Wide - Pad * 2) * Math.Min(1, focus)), 6, 3, Live);
                float ry = y + 66;
                if (shares.Count == 0) Text("Todavía no hay suficiente actividad.", Pad, ry + 2, 330, 14, Ink3);
                foreach (var a in shares)
                {
                    Box(Pad, ry + 9, 10, 10, 3, a.Kind switch { AppKind.Focus => Green, AppKind.Distraction => Red, _ => Ink2 });
                    Icon(c, a, Pad + 20, ry + 4, 20, s);
                    Text(a.Name, Pad + 50, ry + 3, 175, 14.5f, Ink);
                    Text(Minutes(a.Ms), 250, ry + 3, 74, 14, Ink2, 2);
                    Text($"{a.Share * 100:0}%", 326, ry + 3, 46, 14, Ink2, 2);
                    ry += 30;
                }
                y += useHigh + Gap;

                Box(Left, y, Inner, taskHigh, 18, Card);
                Hit(Left, y, Inner, taskHigh - Input - 12, "tab", "1");
                Text(pending == 0 ? "Sin tareas pendientes" : pending == 1 ? "Tareas: 1 pendiente" : $"Tareas: {pending} pendientes", Pad, y + 12, 300, 16, Ink);
                Chevron(364, y + 23, false);
                if (next != null) Text($"Siguiente: {next}", Pad, y + 38, Wide - Pad * 2, 14, Ink2);
                float line = y + taskHigh - Input - 9;
                Stroke(Track, 1, Pad, line, Wide - Pad, line);
                Field("taskadd", Left + 4, line + 5, Inner - 8, 12, "Anota algo para después", "Escribe y pulsa Enter", true);
                y += taskHigh + Gap;

                Box(Left, y, Inner, projectHigh, 18, Card);
                Hit(Left, y, Inner, 60, "choose");
                Text("Proyecto", Pad, y + 9, 240, 14.5f, Ink);
                Text(Label(session.Project), Pad, y + 29, 300, 13.5f, Ink2);
                Chevron(364, y + 30, choosing);
                foreach (var (name, x, dy, cw) in rows)
                {
                    bool chosen = name == session.Project;
                    float cy = y + 60 + dy;
                    Hit(x, cy, cw, Input, "project", name!);
                    Box(x, cy, cw, Input, 17, chosen ? Ink : Over() ? SoftHover : Soft);
                    Text(Label(name!), x + 8, cy + 6, cw - 16, 14, chosen ? Dark : Ink2, 1);
                }
                if (choosing) Field("projectnew", newX, y + 60 + newY, newW, 17, "+  Nuevo", "Nombre y Enter");
                y += projectHigh + Gap;

                Box(Left, y, Inner, pomodoroHigh, 18, Card);
                Hit(Left, y, Inner, pomodoroHigh, "pomodoro");
                Text("Pomodoro", Pad, y + 9, 240, 14.5f, Ink);
                Text(pomodoro.On ? $"Sesión: {Minutes(ms)}, desde las {Hour(session.Started)}" : $"{pomodoro.Focus / 60_000} min de trabajo y {pomodoro.Short / 60_000} de descanso", Pad, y + 29, 280, 13.5f, Ink2);
                Box(326, y + 17, 46, 26, 13, pomodoro.On ? Live : Over() ? SoftHover : 0x26FFFFFF);
                Box(pomodoro.On ? 349 : 329, y + 20, 20, 20, 10, 0xFFFFFFFF);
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
        long now = Program.Now;
        string time = Minutes(pomodoro.On ? pomodoro.Left(session, now) + 59_999 : session.Elapsed(now));
        float text;
        using (var probe = new Canvas(1, 1)) text = probe.Measure(time, Size * s, true) / s;
        float left = current != null ? 35 : 19, w = left + text + 10;
        using var c = new Canvas((int)MathF.Ceiling(w * s), (int)MathF.Ceiling(Tall * s));
        c.Round(.5f, -10 * s, w * s - 1, (Tall + 10) * s - 1, 7 * s, Glass, Border); // la parte de arriba queda fuera
        c.Round(9 * s, 5.5f * s, 5 * s, 5 * s, 2.5f * s, Dot);
        if (current != null) Icon(c, current, 19, 2, 12, s);
        c.Text(time, left * s, 0, (text + 4) * s, 16 * s, Size * s, Counting ? Ink : Ink2, 0, true);
        c.Present(hwnd, x - (int)(w * s / 2), y);
    }

    static string Hour(long at) => $"{DateTimeOffset.FromUnixTimeMilliseconds(at).LocalDateTime:H:mm}";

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
        if (cut != null) { DrawCut(s); return; }
        const float Side = Idle - 38; // botón del pomodoro
        hits.Add((0, 0, Side - 4, High, "start", ""));
        hits.Add((Side - 4, 0, Idle - Side + 4, High, "pomodoro", ""));
        using var c = new Canvas((int)MathF.Ceiling(Idle * s), (int)MathF.Ceiling(High * s));
        c.Round(.5f, .5f, Idle * s - 1, High * s - 1, High * s / 2, Glass, Border);
        c.Round(6 * s, 6 * s, 30 * s, 30 * s, 15 * s, hover == 0 ? SoftHover : Soft);
        c.Triangle(Ink, 17 * s, 15 * s, 17 * s, 27 * s, 27.5f * s, 21 * s);
        c.Text(hover == 1 ? "Pomodoro" : "Iniciar sesión", 45 * s, 10 * s, 108 * s, 22 * s, 14.5f * s, hover >= 0 ? Ink : Ink2);
        c.Round(Side * s, 6 * s, 30 * s, 30 * s, 15 * s, hover == 1 ? SoftHover : Soft);
        uint timer = hover == 1 ? Ink : Ink2; // cronómetro
        float mx = Side + 15;
        c.Round((mx - 6.5f) * s, 15.5f * s, 13 * s, 13 * s, 6.5f * s, 0, timer, 1.6f * s);
        c.Line(timer, 1.6f * s, (mx - 2) * s, 12.3f * s, (mx + 2) * s, 12.3f * s);
        c.Line(timer, 1.6f * s, mx * s, 19 * s, mx * s, 22 * s, (mx + 2) * s, 23.2f * s);
        var (x, y) = Place();
        c.Present(hwnd, x - (int)(Idle * s / 2), Top(y, s));
    }

    /// <summary>En lugar de iniciar: seguir la sesión que se cortó, o descartar la oferta (la sesión queda guardada).</summary>
    void DrawCut(float s)
    {
        const float W = 262, Side = W - 38;
        hits.Add((0, 0, Side - 4, High, "cutgo", ""));
        hits.Add((Side - 4, 0, W - Side + 4, High, "cutno", ""));
        using var c = new Canvas((int)MathF.Ceiling(W * s), (int)MathF.Ceiling(High * s));
        c.Round(.5f, .5f, W * s - 1, High * s - 1, High * s / 2, Glass, Border);
        c.Round(6 * s, 6 * s, 30 * s, 30 * s, 15 * s, Live);
        c.Triangle(Dark, 17 * s, 15 * s, 17 * s, 27 * s, 27.5f * s, 21 * s);
        c.Text(hover == 1 ? "Dejarla terminada" : $"Seguir sesión de {Minutes(cut!.Parts.Sum(p => p.end - p.start))}", 45 * s, 10 * s, (Side - 50) * s, 22 * s, 14.5f * s, Ink);
        c.Round(Side * s, 6 * s, 30 * s, 30 * s, 15 * s, hover == 1 ? SoftHover : Soft);
        float m = Side + 15;
        c.Line(Ink2, 1.7f * s, (m - 4.5f) * s, 16.5f * s, (m + 4.5f) * s, 25.5f * s);
        c.Line(Ink2, 1.7f * s, (m + 4.5f) * s, 16.5f * s, (m - 4.5f) * s, 25.5f * s);
        var (x, y) = Place();
        c.Present(hwnd, x - (int)(W * s / 2), Top(y, s));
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
                    if (cmd == "open") { p.open = !p.open; p.tab = SessionTab; p.choosing = p.showDone = false; p.filter = null; p.hover = -1; p.Refresh(); }
                    else if (cmd == "pin") { p.pinned = !p.pinned; if (!p.pinned) Native.SetTimer(h, Hide, HideAfter, 0); p.Update(); }
                    else if (cmd == "filter") { p.filter = arg == All ? null : arg; p.Update(); }
                    else if (cmd == "showdone") { p.showDone = !p.showDone; p.Update(); }
                    else if (cmd == "tab") { p.StopTyping(); p.tab = int.Parse(arg); p.hover = -1; p.Update(); }
                    else if (cmd == "choose") { p.StopTyping(); p.choosing = !p.choosing; p.Update(); }
                    else if (cmd == "project") { p.choosing = false; p.act(cmd, arg); }
                    else if (cmd == "type") p.Type(arg);
                    else p.act(cmd, arg);
                    return 0;
            }
        }
        catch (Exception e) { self?.log(e); }
        return Native.DefWindowProcW(h, msg, w, l);
    }
}
