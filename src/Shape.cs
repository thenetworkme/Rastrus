namespace Rastro;

/// <summary>La forma que se mueve con el sonido: un hilo, un aro o puntos. En silencio queda en reposo.</summary>
sealed class Shape(Sound sound)
{
    // Un color por capa, en cada ambiente.
    static readonly uint[][] palette =
    [
        [0x6FB1FF, 0x8FD3FF, 0xA99BFF, 0xFFC9A3],
        [0xFFB27A, 0xFF8FA3, 0xC79BFF, 0xFFE08A],
        [0x6FE0C0, 0xC8F07A, 0xFFAB6B, 0x8FB4FF],
    ];

    sealed class Drop { public int Layer; public float X, Y, Age, Size; }

    readonly float[] live = new float[4], kick = new float[4];
    readonly float[,] color = new float[4, 3];
    readonly List<Drop> drops = [];
    float on, far, time;
    long last;
    bool painted;

    /// <summary>Se está moviendo o le falta volver al reposo.</summary>
    public bool Awake => sound.Playing || on > .004f || drops.Count > 0;

    /// <summary>Avanza hasta ahora.</summary>
    public void Step()
    {
        long now = Environment.TickCount64;
        float dt = Math.Min(.1f, (now - last) / 1000f);
        last = now;
        on += ((sound.Playing ? 1 : 0) - on) * Math.Min(1, dt * 3);
        far += ((sound.Synth.Far ? 1 : 0) - far) * Math.Min(1, dt * 2.5f);
        time = (time + dt * (.15f + .85f * on) * (1 - far * .6f)) % 10_000;
        for (int l = 0; l < 4; l++)
        {
            live[l] += (Synth.Amount(l, sound.Synth.Minutes) * on - live[l]) * Math.Min(1, dt * 2.5f);
            kick[l] *= MathF.Exp(-dt * 3.4f);
            uint to = palette[sound.Scene][l];
            for (int k = 0; k < 3; k++) color[l, k] += ((to >> (16 - k * 8) & 255) - color[l, k]) * (painted && on > .02f ? Math.Min(1, dt * 3) : 1);
        }
        painted = true;
        while (sound.Synth.Notes.TryPeek(out var note) && now - note.time >= 150) // lo que tarda en llegar al altavoz
        {
            sound.Synth.Notes.TryDequeue(out note);
            if (now - note.time > 600 || on < .1f) continue; // la píldora estaba escondida
            bool often = note.layer == 1 && sound.Scene == 0 || note.layer == 2 && sound.Scene == 2;
            kick[note.layer] = Math.Min(1, kick[note.layer] + (often ? .25f : .7f));
            if (live[note.layer] > .05f && drops.Count < 34)
                drops.Add(new() { Layer = note.layer, X = note.at, Y = note.at * 7.31f % 1, Size = (often ? .55f : 1) * live[note.layer] });
        }
        foreach (var d in drops) d.Age += dt;
        drops.RemoveAll(d => d.Age > 2.6f);
    }

    uint Color(int l, float alpha)
    {
        uint v = (uint)(Math.Clamp(alpha, 0, 1) * 255);
        for (int k = 0; k < 3; k++) v = v << 8 | (uint)Math.Clamp(color[l, k] + ((k == 1 ? 152 : 150) - color[l, k]) * far * .75f, 0, 255);
        return v;
    }

    /// <summary>En grande, en el panel. Todo en píxeles.</summary>
    public void Draw(Canvas c, float x, float y, float w, float h, float s)
    {
        if (sound.Style == 0) Thread(c, x, x + w, y + h / 2, h * .42f, 5, 2 * s);
        else if (sound.Style == 1) Ring(c, x + w / 2, y + h / 2, h * .285f, 2 * s, true);
        else Dots(c, x, y, w, h, 15 * s, s);
    }

    /// <summary>En la píldora cerrada. El aro y los puntos ocupan el lugar del punto de estado.</summary>
    public void Small(Canvas c, float x, float w, float s)
    {
        if (sound.Style == 0) { Thread(c, x + 14 * s, x + w - 14 * s, 36.5f * s, 5.5f * s, 1, 1.5f * s); return; }
        if (sound.Style == 1) Ring(c, x + 20 * s, 21 * s, 6.4f * s, 1.5f * s, false);
        else Grid(c, x + 20 * s, 21 * s, 5 * s, 1.15f, 1, s);
    }

    /// <summary>En la minibarra, con la píldora escondida.</summary>
    public void Tiny(Canvas c, float w, float s)
    {
        if (sound.Style == 0) Thread(c, 6 * s, w - 6 * s, 14.6f * s, 3 * s, 1, 1.1f * s);
        else if (sound.Style == 1) Ring(c, 11.5f * s, 8 * s, 4.2f * s, .85f * s, false);
        else Grid(c, 11.5f * s, 8 * s, 3.7f * s, .9f, .75f, s);
    }

    void Grid(Canvas c, float x, float y, float gap, float small, float grow, float s)
    {
        for (int j = 0; j < 3; j++)
            for (int i = 0; i < 3; i++)
            {
                int l = (i + j) % 4;
                float v = Math.Max(.12f * on, live[l] * (.25f + .75f * kick[l]));
                Dot(c, x + (i - 1) * gap, y + (j - 1) * gap, (small + v * grow) * s, Color(l, .4f + .6f * v));
            }
    }

    /// <summary>Muestra quieta de cada forma, para elegirla.</summary>
    public static void Sample(Canvas c, int style, float x, float y, float s, uint ink)
    {
        if (style == 0)
        {
            Span<float> xy = stackalloc float[42];
            for (int i = 0; i <= 20; i++) (xy[i * 2], xy[i * 2 + 1]) = (x + (i - 10) * .95f * s, y - MathF.Sin(i / 20f * MathF.Tau) * MathF.Sin(i / 20f * MathF.PI) * 6 * s);
            c.Line(ink, 1.7f * s, xy);
        }
        else if (style == 1) c.Round(x - 7 * s, y - 7 * s, 14 * s, 14 * s, 7 * s, 0, ink, 1.7f * s);
        else for (int j = -1; j <= 1; j++) for (int i = -1; i <= 1; i++) Dot(c, x + i * 5.5f * s, y + j * 5.5f * s, (i == 0 && j == 0 ? 2 : 1.3f) * s, ink);
    }

    static void Dot(Canvas c, float x, float y, float r, uint ink) => c.Round(x - r, y - r, r * 2, r * 2, r, ink);

    /// <summary>Un hilo por capa, con hebras finas detrás. En silencio, una línea recta.</summary>
    void Thread(Canvas c, float from, float to, float y, float high, int strands, float thick)
    {
        int points = strands > 1 ? 72 : 56;
        Span<float> xy = stackalloc float[(points + 1) * 2];
        Span<uint> tint = stackalloc uint[4];
        for (int l = 3; l >= 0; l--)
        {
            if (l > 0 && live[l] < .01f) continue;
            for (int k = strands - 1; k >= 0; k--)
            {
                if (k > 0 && on < .02f) continue;
                float tall = high * (.2f + .17f * l + .5f * kick[l]) * live[l] * (1 - k * .13f), turn = l * 1.7f + k * .24f, waves = 1.15f + l * .55f;
                for (int i = 0; i <= points; i++)
                {
                    float u = i / (float)points, edge = MathF.Pow(Math.Max(0, MathF.Sin(MathF.PI * u)), 2.2f);
                    float q = MathF.Sin(u * MathF.Tau * waves + time * (1.1f + l * .23f) + turn) * .65f + MathF.Sin(u * MathF.Tau * waves * 1.9f - time * .8f + turn * 1.3f) * .35f;
                    (xy[i * 2], xy[i * 2 + 1]) = (from + u * (to - from), y + q * edge * tall);
                }
                float strong = (k == 0 ? 1 : .4f - k * .05f) * (l == 0 ? 1 : live[l]);
                (tint[0], tint[1], tint[2], tint[3]) = (Color(l, 0), Color(l, strong), Color((l + 1) % 4, strong), Color(l, 0));
                c.Ribbon(xy, k == 0 ? thick : thick * .55f, tint);
            }
        }
    }

    /// <summary>Un contorno por capa, que respira y se deforma con lo que suena. En silencio, un círculo.</summary>
    void Ring(Canvas c, float x, float y, float radius, float thick, bool glow)
    {
        if (glow && on > .02f) c.Glow(x, y, radius * (1.72f + kick[0] * .03f), Color(0, .15f * on));
        int points = glow ? 120 : 40;
        Span<float> xy = stackalloc float[points * 2];
        for (int l = 3; l >= 0; l--)
        {
            float v = l == 0 ? 1 : live[l];
            if (v < .01f) continue;
            float bend = .05f * on + .1f * live[l] + .13f * kick[l], size = radius * (1 + (l * .055f + kick[l] * .09f) * live[l]) * (.55f + .45f * on);
            for (int i = 0; i < points; i++)
            {
                float t = i / (float)points * MathF.Tau, q = MathF.Sin(t * (3 + l) + time * (.7f + l * .2f) * (l % 2 == 1 ? -1 : 1) + l) * .6f + MathF.Sin(t * (2 + l) - time * .9f + l * 2) * .4f;
                (xy[i * 2], xy[i * 2 + 1]) = (x + MathF.Cos(t) * size * (1 + q * bend), y + MathF.Sin(t) * size * (1 + q * bend));
            }
            c.Blob(xy, Color(l, .09f * live[l]), Color(l, (.45f + .5f * live[l]) * v), thick);
        }
    }

    /// <summary>Cada nota o gota hace una onda de su color. En silencio, puntos casi invisibles.</summary>
    void Dots(Canvas c, float x, float y, float w, float h, float gap, float s)
    {
        int cols = (int)((w - gap) / gap), rows = (int)((h - gap) / gap);
        float left = x + (w - (cols - 1) * gap) / 2, top = y + (h - (rows - 1) * gap) / 2;
        for (int j = 0; j < rows; j++)
            for (int i = 0; i < cols; i++)
            {
                float px = left + i * gap, py = top + j * gap, edge = Math.Min(1, Math.Min(i + 1, cols - i) / 3.5f) * Math.Min(1, Math.Min(j + 1, rows - j) / 2.5f);
                float up = (.5f + .5f * MathF.Sin(i * .42f + time * .9f + MathF.Sin(j * .5f + time * .5f))) * .16f * live[0], best = up;
                int who = 0;
                foreach (var d in drops)
                {
                    float dx = px - (x + w * (.12f + d.X * .76f)), dy = py - (y + h * (.18f + d.Y * .64f)), away = (MathF.Sqrt(dx * dx + dy * dy) - d.Age * w * .3f) / (gap * 1.5f);
                    if (Math.Abs(away) > 3) continue;
                    float e = MathF.Exp(-away * away - d.Age * 1.5f) * d.Size;
                    up += e;
                    if (e > best) (best, who) = (e, d.Layer);
                }
                up = Math.Min(1, up) * edge;
                Dot(c, px, py, (1.15f + up * 4) * s, up < .03f ? (uint)((.13f * edge + .03f) * 255) << 24 | 0xFFFFFF : Color(who, .22f + .78f * Math.Min(1, up * 1.5f)));
            }
    }
}
