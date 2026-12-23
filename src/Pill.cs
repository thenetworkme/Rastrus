namespace Rastro;

/// <summary>Píldora flotante, visible siempre; sin sesión es un botón para iniciarla. No toma el foco y solo se redibuja cuando algo cambia o avanza el segundo.
/// Aquí está lo que muestra y hace; la ventana de cada sistema, en Pill.Windows.cs y linux/Pill.Linux.cs.</summary>
sealed partial class Pill
{
    public sealed record AppShare(long Id, string Name, string? Icon, double Share, long Ms = 0)
    {
        public AppKind Kind { get; init; }
    }

    const uint Glass = 0xF2282929, Alert = 0xF2A3262B, Panel = 0xF82A2B2B, Card = 0xFF1B1C1C, Border = 0x24FFFFFF, Ink = 0xFFF7F7F5, Ink2 = 0xFFA6A7A3, Ink3 = 0xFF747571, Soft = 0x18FFFFFF, SoftHover = 0x30FFFFFF, Dark = 0xFF161717, Live = 0xFF58A6F7, Track = 0x22FFFFFF, Green = 0xFF3DD17A, Red = 0xFFE5484D, Loss = 0xFFFF7D80;
    const float Wide = 400, Short = 226, Idle = 196, High = 42, Margin = 8;
    const int HideAfter = 6_000, Clock = 1, Hide = 2, Slide = 3, Motion = 4, Number = 5, MaxTasks = 5;
    const int SessionTab = 0, TasksTab = 1, RaceTab = 2, SoundTab = 3;
    const string All = "\n"; // filtro "Todas"; no puede ser el nombre de un proyecto

    static Pill self = null!;

    readonly Session session;
    readonly Pomodoro pomodoro;
    readonly Func<string[]> projects;
    readonly Func<(double focus, List<AppShare> apps)> today;
    readonly Func<List<TaskRow>> loadTasks;
    readonly Func<(long cents, List<string> sources, bool hide)> loadMoney;
    readonly Action<string, string> act;
    readonly Action<Exception> log;
    readonly nint hwnd;
    readonly Sound sound;
    readonly Shape shape;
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
    (int x, int y)? place; // centro y borde superior de la pantalla, si se arrastró
    bool hidden; // escondida o escondiéndose
    float slide; // 0: a la vista, 1: fuera por arriba
    AppShare? current;
    int hover = -1;
    bool open, visible, covered = true; // oculta hasta saber qué hay al frente

    public Pill(Session session, Pomodoro pomodoro, Func<string[]> projects, Func<(double, List<AppShare>)> today, Func<List<TaskRow>> tasks, Func<(long, List<string>, bool)> money, Action<string, string> act, Action<Exception> log, Sound sound)
    {
        self = this;
        (this.session, this.pomodoro, this.projects, this.today, loadTasks, loadMoney, this.act, this.log) = (session, pomodoro, projects, today, tasks, money, act, log);
        (this.sound, shape) = (sound, new Shape(sound));
        shape.Step();
        hwnd = Create();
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

    public void SetApp(AppShare? app)
    {
        if (app?.Id == current?.Id) return;
        current = app;
        Update();
    }

    bool distracted;
    bool Warn => distracted && session.State == SessionState.Running && !pomodoro.Break; // al pausar se quita sin esperar

    /// <summary>Se tiñe de rojo si llevas un rato en apps de distracción. No se despliega ni suena.</summary>
    public void SetDistracted(bool value)
    {
        if (distracted == value) return;
        distracted = value;
        Update();
    }

    Race? race;

    /// <summary>La carrera contra tu mejor semana; null si aún no hay contra qué correr.</summary>
    public void SetRace(Race? value) => race = value; // se ve al redibujar, que es enseguida

    /// <summary>Con una app en pantalla completa la píldora estorba.</summary>
    public void SetCovered(bool value)
    {
        if (covered == value) return;
        covered = value;
        Update();
    }

    bool notice; // cambió la fase del pomodoro y aún no se ha atendido

    /// <summary>El aviso del pomodoro ocupa la píldora y no se esconde hasta que se toque.</summary>
    public void SetNotice(bool value)
    {
        if (notice == value) return;
        notice = value;
        if (value && !typing) open = false; // a medio escribir no se interrumpe: se ve al cerrar el panel
        hover = -1;
        Reveal();
    }

    string? recap; // el día está listo para verse; lo que se dice de él

    public void SetRecap(string? text)
    {
        if (recap == text) return;
        recap = text;
        if (text != null && !typing) open = false;
        hover = -1;
        Reveal();
    }

    void DrawRecap()
    {
        const float W = 340, Tall = 64;
        float s = Scale;
        hits.Clear();
        hits.Add((W - 58, 0, 58, Tall, "ok", "")); // va antes: gana al resto
        hits.Add((0, 0, W, Tall, "recap", ""));
        using var c = new Canvas((int)MathF.Ceiling(W * s), (int)MathF.Ceiling(Tall * s));
        c.Round(.5f, .5f, W * s - 1, Tall * s - 1, Tall * s / 2, Ink, Border);
        c.Text("Tu día está listo", 26 * s, 11 * s, 240 * s, 24 * s, 18 * s, Dark, 0, true);
        c.Text(hover == 1 ? "Clic para verlo" : recap!, 26 * s, 34 * s, 240 * s, 20 * s, 13.5f * s, 0xCC161717);
        float x0 = (W - 32) * s, y0 = Tall / 2 * s, r = 5.5f * s;
        if (hover == 0) c.Round(x0 - 17 * s, y0 - 17 * s, 34 * s, 34 * s, 17 * s, 0x1F161717, 0);
        c.Line(Dark, 1.8f * s, x0 - r, y0 - r, x0 + r, y0 + r);
        c.Line(Dark, 1.8f * s, x0 - r, y0 + r, x0 + r, y0 - r);
        var (x, y) = Place();
        c.Present(hwnd, x - (int)(W * s / 2), Top(y, s));
    }

    void DrawNotice(long left)
    {
        const float W = 340, Tall = 64;
        float s = Scale;
        hits.Clear();
        hits.Add((0, 0, W, Tall, "ok", ""));
        using var c = new Canvas((int)MathF.Ceiling(W * s), (int)MathF.Ceiling(Tall * s));
        c.Round(.5f, .5f, W * s - 1, Tall * s - 1, Tall * s / 2, pomodoro.Break ? Green : Live, Border);
        string title = !pomodoro.Break ? "A trabajar" : pomodoro.Round == Pomodoro.Rounds ? "Descanso largo" : "Hora de descansar";
        c.Text(title, 26 * s, 11 * s, 180 * s, 24 * s, 18 * s, Dark, 0, true);
        c.Text(hover == 0 ? "Clic para cerrar" : pomodoro.Break ? $"Bloque {pomodoro.Round} de {Pomodoro.Rounds} completado" : $"Bloque {pomodoro.Round} de {Pomodoro.Rounds}", 26 * s, 34 * s, 190 * s, 20 * s, 13.5f * s, 0xCC161717);
        c.Digits(Countdown(left), 222 * s, 0, Tall * s, 34 * s, Dark);
        var (x, y) = Place();
        c.Present(hwnd, x - (int)(W * s / 2), Top(y, s));
    }

    bool Mini => hidden && slide >= 1;

    /// <summary>Muestra la píldora; se vuelve a esconder tras un rato sin el mouse encima.</summary>
    public void Reveal()
    {
        hidden = false;
        Timer(Hide, HideAfter);
        if (slide > 0) Timer(Slide, 15);
        Update();
    }

    // Anotar una ganancia (1) o una pérdida (-1); 0: no se está anotando.
    (long cents, List<string> sources, bool hide) money = (0, [], false);
    int sign;
    string amount = "", source = ""; // lo escrito y el origen elegido

    static readonly string[] Ideas = ["Trabajo", "Inversiones", "Cripto", "Apuestas"]; // hasta que haya orígenes propios
    IEnumerable<string> Sources => money.sources.Count == 0 ? Ideas : money.sources.Take(6);

    void Noting(int value)
    {
        if (sign == 0) (amount, source) = ("", Sources.First());
        sign = value;
        if (value == 0) { draft = ""; StopTyping(); Update(); }
        else if (field == "moneynew" && typing) Update();
        else Type("money");
    }

    /// <summary>Guarda lo anotado si ya tiene monto y origen. Lo que falta por escribir recibe el cursor.</summary>
    void SaveMoney()
    {
        if (field == "money") amount = draft;
        else if (field == "moneynew" && Store.OneLine(draft, Money.MaxSource).Replace("|", " ").Trim() is { Length: > 0 } name) source = name;
        long cents = Money.Cents(amount);
        if (cents == 0) { Type("money"); draft = amount; Update(); return; }
        string line = $"{Money.Today}|{sign * cents}|{source}|";
        Noting(0);
        act("moneyadd", line);
    }

    /// <summary>La píldora nunca toma el foco, salvo mientras se escribe una tarea o un proyecto.</summary>
    void Type(string command)
    {
        if (field != command) (field, draft) = (command, "");
        if (!typing)
        {
            typing = true;
            TakeFocus();
        }
        Update();
    }

    void StopTyping()
    {
        if (!typing) return;
        typing = false;
        ReturnFocus();
        Timer(Hide, HideAfter);
        Update();
    }

    void Key(char k)
    {
        if (field is "money" or "moneynew" && k is '\r' or '\x1b')
        {
            if (k == '\r') SaveMoney(); else Noting(0);
            return;
        }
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
        if (field == "money") draft = string.Concat(draft.Where(d => char.IsAsciiDigit(d) || d is '.' or ','));
        int max = field switch { "taskadd" => Program.MaxTask, "money" => 12, "moneynew" => Money.MaxSource, _ => Program.MaxProject };
        if (draft.Length > max) draft = draft[..max];
        Update();
    }

    void Conceal()
    {
        if (typing || pinned || notice || recap != null) return;
        if (visible && MouseInside()) return; // se vuelve a mirar en 6 s
        StopTimer(Hide);
        hidden = true;
        open = false;
        hover = -1;
        Timer(Slide, 15);
        Update();
    }

    void Step()
    {
        slide = covered ? hidden ? 1 : 0 : Math.Clamp(slide + (hidden ? .1f : -.1f), 0, 1);
        if (slide == (hidden ? 1 : 0)) StopTimer(Slide);
        Update();
    }

    public void Refresh()
    {
        if (!session.Active) return;
        if (open) ((focus, shares), tasks, money) = (today(), loadTasks(), loadMoney());
        Update();
    }

    public void Update()
    {
        sound.Sync(session.State == SessionState.Running && !pomodoro.Break, Warn, session.Active ? session.Elapsed(Program.Now) : 0);
        bool show = !covered;
        if (!session.Active) open = false;
        if (!open) sign = 0;
        if (!open && typing) { StopTyping(); return; } // vuelve a llamar aquí
        if (show) Draw();
        if (show && !visible && !hidden) Timer(Hide, HideAfter);
        if (show != visible) Show(visible = show);
        // El temporizador solo existe mientras el reloj corre y se ve: cada segundo en la píldora, cada minuto en la barra.
        int every = Mini ? 60_000 : 1000;
        long now = Program.Now;
        if (show && Counting) Timer(Clock, (int)((pomodoro.On ? pomodoro.Left(session, now) % every : every - session.Elapsed(now) % every) + 5));
        else StopTimer(Clock);
        Animate();
    }

    /// <summary>La forma del sonido solo se mueve si se ve: fluida en su pestaña y más despacio en la píldora cerrada y la minibarra.</summary>
    void Animate()
    {
        if (visible && session.Active && shape.Awake && (!open || tab == SoundTab || sound.On)) Timer(Motion, open && tab == SoundTab ? 33 : 66);
        else StopTimer(Motion);
    }

    void Move()
    {
        shape.Step();
        if (visible)
            if (still == null) Draw();
            else Frame();
        if (!shape.Awake || !session.Active) StopTimer(Motion);
    }

    // Lo que no se mueve se dibuja una vez por segundo; entre medias solo se pinta la forma encima.
    Canvas? still;
    Action<Canvas>? moving;
    (int x, int y) spot;

    void Frame()
    {
        using var c = new Canvas(still!);
        moving?.Invoke(c);
        c.Present(hwnd, spot.x, spot.y);
    }

    void Forget()
    {
        still?.Dispose();
        (still, moving) = (null, null);
    }

    // --- Volumen: se arrastra la forma arriba o abajo, o se usa la rueda ---

    (float y, int from, bool moved)? pull;
    bool showVolume;

    bool Pull(int hit, float y)
    {
        if (hit < 0 || hits[hit].cmd != "sound") return false;
        pull = (y, sound.Volume, false);
        return true;
    }

    void PullTo(float y)
    {
        if (pull is not { } p || !p.moved && Math.Abs(y - p.y) <= 5) return;
        pull = p with { moved = true };
        Volume(p.from + (int)((p.y - y) / 1.9f));
    }

    /// <summary>Devuelve true si se cambió el volumen; si no, fue un clic.</summary>
    bool Drop()
    {
        bool moved = pull?.moved == true;
        pull = null;
        if (moved) act("sound", sound.Saved);
        return moved;
    }

    void Wheel(int hit, int by)
    {
        if (hit < 0 || hits[hit].cmd != "sound") return;
        Volume(sound.Volume + by * 5);
        act("sound", sound.Saved);
    }

    void Volume(int value)
    {
        sound.Volume = value;
        showVolume = true;
        Timer(Number, 800);
        Update();
    }

    /// <summary>El reloj que se ve avanza: hay trabajo en marcha o un descanso de pomodoro.</summary>
    bool Counting => session.State == SessionState.Running || pomodoro.Break;
    uint Dot => pomodoro.Break ? Green : session.State == SessionState.Running ? Live : Ink3;

    /// <summary>Lo que falta, hacia arriba: 25:00 al empezar y 0:01 en el último segundo.</summary>
    static string Countdown(long ms) => $"{(ms + 999) / 60_000}:{(ms + 999) / 1000 % 60:00}";

    void Draw()
    {
        Forget();
        if (Mini) { DrawMini(); return; }
        if (recap != null && !session.Active) { DrawRecap(); return; }
        if (!session.Active) { DrawIdle(); return; }
        long now = Program.Now, ms = session.Elapsed(now), sec = ms / 1000, left = pomodoro.On ? pomodoro.Left(session, now) : 0;
        if (notice && !open && pomodoro.On) { DrawNotice(left); return; }
        float s = Scale;
        bool on = session.State == SessionState.Running;
        const float Left = 12, Inner = Wide - 24, Pad = 28, Gap = 10; // tarjetas: borde, ancho, margen del texto
        const float Input = 34, Row = 32, TrackWide = 84, RaceHigh = 296, SoundHigh = 338;
        float shift = race == null ? 0 : TrackWide, small = Short + shift; // la pista de la carrera va entre el reloj y los botones
        long lead = race?.Lead(DateTime.Now, ms) ?? 0;
        if (race == null && tab == RaceTab) tab = SessionTab;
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
        var origins = new List<(string? name, float x, float y, float w)>(); // null: uno nuevo
        float moneyHigh = 60;
        if (open && tab == SessionTab && sign != 0)
        {
            using var probe = new Canvas(1, 1);
            float cx = Pad, cy = 0;
            string[] all = [.. Sources];
            if (!all.Contains(source)) all = [source, .. all];
            foreach (string? p in (string?[])[.. all, null])
            {
                float cw = p == null ? field == "moneynew" ? 160 : probe.Measure("+  Otro", 14) + 28 : Math.Min(Wide - Pad * 2, probe.Measure(p, 14) + 28);
                if (cx + cw > Wide - Pad) { cx = Pad; cy += 41; }
                origins.Add((p, cx, cy, cw));
                cx += cw + 7;
            }
            moneyHigh = 172 + cy + Input + 12 + 44 + 12;
        }
        float listHigh = 8 + (listed.Count == 0 ? 36 : listed.Sum(High2)) + 4 + Input + 8 + (more > 0 ? 28 : 0);
        float stepHigh = 4 + 50 * ((reached >= 0 ? 1 : 0) + (reached + 1 < Progress.Steps.Length ? 1 : 0)), doneHigh = 44 + (showDone ? done.TakeLast(MaxTasks).Sum(High2) + 8 : 0);
        float h = !open ? High : top0 + 12 + (tab == RaceTab ? RaceHigh : tab == SoundTab ? SoundHigh : tab == TasksTab ? chipsHigh + listHigh + stepHigh + doneHigh + Gap * 2 : sign != 0 ? moneyHigh : useHigh + taskHigh + projectHigh + moneyHigh + pomodoroHigh + Gap * 4);
        float w = open ? Wide : small;

        hits.Clear();
        var c = still = new Canvas((int)MathF.Ceiling(w * s), (int)MathF.Ceiling(h * s));
        float x0 = (w - small) / 2;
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

        // Fantasma de 13 por 14 (por size), apoyado en y y centrado en x. eyes: el color del fondo.
        void Ghost(float x, float y, float size, uint eyes)
        {
            const uint Sheet = 0xFFD9DAD6;
            float l = x - 6 * size, t = y - 14 * size;
            Box(l, t, 12 * size, 13 * size, 6 * size, Sheet);
            Box(l, t + 7 * size, 12 * size, 4.6f * size, 0, Sheet);
            for (int i = 0; i < 3; i++)
            {
                float a = l + i * 4 * size;
                c.Triangle(Sheet, a * s, (t + 11 * size) * s, (a + 4 * size) * s, (t + 11 * size) * s, (a + 2 * size) * s, (t + 14.5f * size) * s);
            }
            Box(l + 3 * size, t + 5 * size, 2 * size, 2.4f * size, size, eyes);
            Box(l + 7 * size, t + 5 * size, 2 * size, 2.4f * size, size, eyes);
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

        c.Round(x0 * s + .5f, .5f, small * s - 1, High * s - 1, High * s / 2, Warn ? Alert : Glass, Border);
        if (sound.On) moving = to => shape.Small(to, x0 * s, small * s, s);
        if (!sound.On || sound.Style == 0) Box(x0 + 16, 17, 8, 8, 4, Warn ? Ink : Dot);
        if (sound.On) Hit(x0 + 6, 4, 24, 34, "soundtab");
        c.Digits(pomodoro.On ? Countdown(left) : $"{sec / 3600}:{sec / 60 % 60:00}:{sec % 60:00}", (x0 + 33) * s, 0, High * s, 15.5f * s, Counting ? Ink : Ink2);
        if (race != null)
        {
            float from = x0 + 112, mid = from + 38, apart = Math.Clamp(lead / 60_000f * .35f, -30, 30); // cada uno se aleja del centro
            Hit(from - 4, 4, TrackWide, 34, "race");
            Box(from, 28, 76, 2, 1, Over() ? Ink3 : Track);
            Ghost(mid - apart, 26, 1, Warn ? Alert : Glass);
            Box(mid + apart - 5, 22, 10, 10, 5, Warn ? Alert : Glass);
            Box(mid + apart - 3.5f, 23.5f, 7, 7, 3.5f, Warn ? Ink : Live);
        }
        float right = x0 + shift;
        if (current != null) Icon(c, current, right + 116, 11, 20, s);
        Toggle(right + 150, 6, 30);
        Hit(right + 186, 6, 30, 30, "open");
        Box(right + 186, 6, 30, 30, 15, Over() ? SoftHover : Soft);
        float k = open ? -1 : 1, ax = right + 201;
        Stroke(Ink, 1.8f, ax - 5, 21 - 2.5f * k, ax, 21 + 2.5f * k, ax + 5, 21 - 2.5f * k);

        // Lo de hoy y, al pulsar Ganancia o Pérdida, el monto y de dónde viene.
        void MoneyCard(float y)
        {
            Box(Left, y, Inner, moneyHigh, 18, Card);
            Text("Ganancias de hoy", Pad, y + 9, 160, 14.5f, Ink);
            Text(money.hide ? "•••" : Money.Say(money.cents), Pad, y + 29, 160, 13.5f, money.cents > 0 && !money.hide ? Green : money.cents < 0 && !money.hide ? Loss : Ink2);
            if (sign == 0)
            {
                foreach (int side in (int[])[1, -1])
                {
                    float bx = side > 0 ? 194 : 287;
                    Hit(bx, y + 13, 87, 34, "money", side.ToString());
                    Box(bx, y + 13, 87, 34, 17, Over() ? SoftHover : Soft);
                    Text(side > 0 ? "Ganancia" : "Pérdida", bx, y + 19, 87, 14, side > 0 ? Green : Loss, 1);
                }
                return;
            }
            uint tone = sign > 0 ? Green : Loss;
            Hit(338, y + 13, 34, 34, "money", "0");
            Box(338, y + 13, 34, 34, 17, Over() ? SoftHover : Soft);
            Stroke(Ink2, 1.7f, 350, y + 25, 360, y + 35);
            Stroke(Ink2, 1.7f, 360, y + 25, 350, y + 35);
            const float Half = (Wide - Pad * 2) / 2;
            Box(Pad, y + 60, Half * 2, 40, 13, Soft);
            foreach (int side in (int[])[1, -1])
            {
                float bx = side > 0 ? Pad : Pad + Half;
                Hit(bx, y + 60, Half, 40, "money", side.ToString());
                if (side == sign) Box(bx + 3, y + 63, Half - 6, 34, 10, tone & 0xFFFFFF | 0x30000000);
                Text(side > 0 ? "Ganancia" : "Pérdida", bx, y + 69, Half, 14.5f, side == sign ? tone : Over() ? Ink : Ink2, 1, side == sign);
            }
            bool active = typing && field == "money";
            string shown = active ? draft : amount, text = "$" + (shown.Length == 0 ? "0" : shown);
            Hit(Pad, y + 106, Half * 2, 58, "money", sign.ToString());
            float wide = c.Measure(text, 36 * s, true) / s, start = (Wide - wide) / 2;
            c.Text(text, start * s, (y + 110) * s, (wide + 4) * s, 50 * s, 36 * s, shown.Length == 0 ? Ink3 : tone, 0, true);
            if (active)
            {
                float caret = shown.Length == 0 ? start + c.Measure("$", 36 * s, true) / s : start + wide + 2;
                Stroke(Ink, 1.6f, caret, y + 118, caret, y + 152);
            }
            foreach (var (name, x, dy, cw) in origins)
            {
                float cy = y + 172 + dy;
                if (name == null) { Field("moneynew", x, cy, cw, 17, "+  Otro", "Nombre"); continue; }
                bool chosen = name == source && field != "moneynew";
                Hit(x, cy, cw, Input, "moneysource", name);
                Box(x, cy, cw, Input, 17, chosen ? Ink : Over() ? SoftHover : Soft);
                Text(name, x + 8, cy + 6, cw - 16, 14, chosen ? Dark : Ink2, 1);
            }
            bool ready = Money.Cents(active ? draft : amount) > 0;
            float by = y + moneyHigh - 56;
            Hit(Pad, by, Half * 2, 44, "moneysave");
            Box(Pad, by, Half * 2, 44, 14, ready ? Ink : Soft);
            Text("Guardar", Pad, by + 11, Half * 2, 14.5f, ready ? Dark : Ink3, 1, true);
        }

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
            int[] all = race == null ? [SessionTab, TasksTab, SoundTab] : [SessionTab, TasksTab, RaceTab, SoundTab];
            int many = all.Length;
            for (int i = 0; i < many; i++)
            {
                bool chosen = tab == all[i];
                float tx = Left + 4 + i * (Inner - 8) / many, tw = (Inner - 8) / many;
                Hit(tx, tabs + 4, tw, 38, "tab", all[i].ToString());
                if (chosen) Box(tx, tabs + 4, tw, 38, 12, SoftHover);
                Text(all[i] == SessionTab ? "Sesión" : all[i] == RaceTab ? "Carrera" : all[i] == SoundTab ? "Sonido" : pending > 0 ? $"Tareas  {pending}" : "Tareas", tx, tabs + 12, tw, 14.5f, chosen || Over() ? Ink : Ink2, 1, chosen);
            }

            float y = top0;
            if (tab == RaceTab)
            {
                // La línea de puntos es el fantasma; la tuya va por encima cuando ganas.
                Box(Left, y, Inner, RaceHigh, 18, Card);
                Text("Frente a tu mejor semana", Pad, y + 14, 300, 14, Ink2);
                c.Text(Race.Say(lead), Pad * s, (y + 34) * s, (Wide - Pad * 2) * s, 34 * s, 25 * s, Ink, 0, true);
                const float GraphLeft = Pad + 22, GraphWide = Wide - Pad - GraphLeft, Half = 62;
                float zero = y + 150;
                var line = race!.Line(DateTime.Now, ms);
                float top = Math.Max(60 * 60_000f, line.Max(p => Math.Abs((float)p.lead)));
                for (float gx = GraphLeft; gx < GraphLeft + GraphWide - 1; gx += 7) Box(gx, zero - 1, 2, 2, 1, Ink3);
                Ghost(Pad + 6, zero + 7, 1, Card);
                var xy = new float[line.Count * 2];
                for (int i = 0; i < line.Count; i++) (xy[i * 2], xy[i * 2 + 1]) = (GraphLeft + line[i].at * GraphWide, zero - line[i].lead / top * Half);
                if (line.Count > 1) Stroke(Live, 2.4f, xy);
                Box(xy[^2] - 6.5f, xy[^1] - 6.5f, 13, 13, 6.5f, Card);
                Box(xy[^2] - 4.5f, xy[^1] - 4.5f, 9, 9, 4.5f, Live);
                int weekday = ((int)DateTime.Now.DayOfWeek + 6) % 7;
                for (int i = 0; i < 7; i++) Text("LMXJVSD"[i].ToString(), GraphLeft + i * GraphWide / 7, y + 219, GraphWide / 7, 13, i == weekday ? Ink : Ink3, 1);
                Stroke(Track, 1, Pad, y + 249, Wide - Pad, y + 249);
                Text($"Mejor semana, {Hours(race.Total)}", Pad, y + 261, 190, 13.5f, Ink2);
                Text($"Esta semana, {Hours(race.Mine(DateTime.Now, ms))}", 200, y + 261, 172, 13.5f, Ink2, 2);
            }
            else if (tab == SoundTab)
            {
                // Una sola forma: se pulsa para encender o apagar y se arrastra para el volumen.
                const float Art = 248, Words = 88, Pick = 44;
                Hit(1, y - 6, Wide - 2, Art, "sound");
                bool over = Over();
                float from = y - 6, mid = from + Art / 2;
                var small2 = moving;
                moving = to =>
                {
                    small2?.Invoke(to);
                    shape.Draw(to, 1.5f * s, from * s, (Wide - 3) * s, Art * s, s);
                    string number = sound.Volume.ToString();
                    if (showVolume)
                    {
                        if (sound.Style != 1) to.Round((Wide / 2 - 44) * s, (mid - 44) * s, 88 * s, 88 * s, 44 * s, Panel | 0xFF000000);
                        to.Digits(number, (Wide / 2 - number.Length * 12.2f) * s, (mid - 30) * s, 60 * s, 40 * s, Ink);
                    }
                    else if (!sound.On)
                    {
                        if (sound.Style != 1) to.Round((Wide / 2 - 24) * s, (mid - 24) * s, 48 * s, 48 * s, 24 * s, Panel | 0xFF000000);
                        to.Triangle(over ? Ink : Ink2, (Wide / 2 - 6) * s, (mid - 9) * s, (Wide / 2 - 6) * s, (mid + 9) * s, (Wide / 2 + 10) * s, mid * s);
                    }
                };
                y += Art;
                for (int i = 0; i < Sound.Scenes.Length; i++)
                {
                    float tx = Wide / 2 + (i - 1.5f) * Words;
                    Hit(tx, y, Words, 38, "scene", i.ToString());
                    Text(Sound.Scenes[i], tx, y + 8, Words, 15.5f, i == sound.Scene || Over() ? Ink : Ink3, 1, i == sound.Scene);
                }
                y += 42;
                for (int i = 0; i < Sound.Styles; i++)
                {
                    float tx = Wide / 2 + (i - Sound.Styles / 2f) * Pick;
                    Hit(tx, y, Pick, 34, "style", i.ToString());
                    if (i == sound.Style) Box(tx + 4, y, Pick - 8, 34, 17, Soft);
                    Shape.Sample(c, i, (tx + Pick / 2) * s, (y + 17) * s, s, i == sound.Style || Over() ? Ink : Ink3);
                }
            }
            else if (tab == TasksTab)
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
            else if (sign != 0) MoneyCard(y);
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

                MoneyCard(y);
                y += moneyHigh + Gap;

                Box(Left, y, Inner, pomodoroHigh, 18, Card);
                Hit(Left, y, Inner, pomodoroHigh, "pomodoro");
                Text("Pomodoro", Pad, y + 9, 240, 14.5f, Ink);
                Text(pomodoro.On ? $"Sesión: {Minutes(ms)}, desde las {Hour(session.Started)}" : $"{pomodoro.Focus / 60_000} min de trabajo y {pomodoro.Short / 60_000} de descanso", Pad, y + 29, 280, 13.5f, Ink2);
                Box(326, y + 17, 46, 26, 13, pomodoro.On ? Live : Over() ? SoftHover : 0x26FFFFFF);
                Box(pomodoro.On ? 349 : 329, y + 20, 20, 20, 10, 0xFFFFFFFF);
            }
        }

        var (px, py) = Place();
        spot = (px - (int)(w * s / 2), Top(py, s));
        Frame();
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
        var c = still = new Canvas((int)MathF.Ceiling(w * s), (int)MathF.Ceiling(Tall * s));
        c.Round(.5f, -10 * s, w * s - 1, (Tall + 10) * s - 1, 7 * s, Warn ? Alert : Glass, Border); // la parte de arriba queda fuera
        if (sound.On) moving = to => shape.Tiny(to, w * s, s);
        if (!sound.On || sound.Style == 0) c.Round(9 * s, 5.5f * s, 5 * s, 5 * s, 2.5f * s, Warn ? Ink : Dot);
        if (current != null) Icon(c, current, 19, 2, 12, s);
        c.Text(time, left * s, 0, (text + 4) * s, 16 * s, Size * s, Counting ? Ink : Ink2, 0, true);
        spot = (x - (int)(w * s / 2), y);
        Frame();
    }

    static string Hour(long at) => $"{DateTimeOffset.FromUnixTimeMilliseconds(at).LocalDateTime:H:mm}";

    static string Minutes(long ms)
    {
        long m = ms / 60_000;
        return m < 60 ? $"{m} min" : $"{m / 60} h {m % 60:00}";
    }

    static string Hours(long ms) => ms < 3_600_000 ? $"{ms / 60_000} min" : ms / 60_000 % 60 == 0 || ms >= 36_000_000 ? $"{ms / 3_600_000d:0} h" : Minutes(ms);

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

    void Hover(int i)
    {
        if (i == hover) return;
        hover = i;
        Update();
    }

    /// <summary>Qué botón hay en un punto, en unidades sin escalar.</summary>
    int Find(float x, float y) => hits.FindIndex(b => x >= b.x && x < b.x + b.w && y >= b.y && y < b.y + b.h);

    void OnTimer(int id)
    {
        if (id == Hide) Conceal();
        else if (id == Slide) Step();
        else if (id == Motion) Move();
        else if (id == Number) { StopTimer(Number); if (pull == null) { showVolume = false; Update(); } }
        else Update();
    }

    void Click(int i)
    {
        var (_, _, _, _, cmd, arg) = hits[i];
        if (cmd == "open") { open = !open; tab = SessionTab; choosing = showDone = false; filter = null; hover = -1; Refresh(); }
        else if (cmd == "race") { bool shut = open && tab == RaceTab; open = !shut; tab = shut ? SessionTab : RaceTab; hover = -1; Refresh(); } // la pista lleva a su pestaña
        else if (cmd == "soundtab") { bool shut = open && tab == SoundTab; open = !shut; tab = shut ? SessionTab : SoundTab; hover = -1; Refresh(); }
        else if (cmd is "sound" or "scene" or "style")
        {
            if (cmd == "sound") sound.On = !sound.On;
            else if (cmd == "scene") sound.Scene = int.Parse(arg);
            else sound.Style = int.Parse(arg);
            shape.Step();
            act("sound", sound.Saved);
        }
        else if (cmd == "pin") { pinned = !pinned; if (!pinned) Timer(Hide, HideAfter); Update(); }
        else if (cmd == "filter") { filter = arg == All ? null : arg; Update(); }
        else if (cmd == "showdone") { showDone = !showDone; Update(); }
        else if (cmd == "tab") { StopTyping(); tab = int.Parse(arg); hover = -1; Update(); }
        else if (cmd == "choose") { StopTyping(); choosing = !choosing; Update(); }
        else if (cmd == "project") { choosing = false; act(cmd, arg); }
        else if (cmd == "money") { if (field == "money") amount = draft; Noting(int.Parse(arg)); }
        else if (cmd == "moneysource") { if (field == "money") amount = draft; source = arg; Type("money"); draft = amount; Update(); }
        else if (cmd == "moneysave") SaveMoney();
        else if (cmd == "type") { if (field == "money") amount = draft; Type(arg); }
        else act(cmd, arg);
    }
}
