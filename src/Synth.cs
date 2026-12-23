using System.Collections.Concurrent;

namespace Rastro;

/// <summary>El sonido de las sesiones, generado al momento: tres ambientes de cuatro capas que entran según los minutos que llevas.
/// No usa archivos ni internet. Solo calcula; lo hace sonar Speaker.</summary>
public sealed class Synth
{
    public const int Rate = 44_100, Layers = 4;
    const int Block = 256;
    const float Dt = 1f / Rate;

    /// <summary>Minutos de sesión en los que entra cada capa.</summary>
    public static readonly int[] Starts = [0, 10, 25, 50];

    // Los cambia la píldora mientras el sonido corre en su propio hilo; cada uno es un solo valor.
    public volatile bool Playing, Far;
    public volatile int Scene = 1, Volume = 55;
    public volatile float Minutes;

    /// <summary>Lo que acaba de sonar, para moverlo en pantalla: capa y un valor al azar que le da sitio.</summary>
    public readonly ConcurrentQueue<(int layer, float at, long time)> Notes = new();

    /// <summary>Ya se apagó del todo.</summary>
    public bool Silent => !Playing && master < .0004f;

    readonly Scenery[] scenes = new Scenery[3];
    readonly Random random;
    readonly float[] left = new float[Block], right = new float[Block];
    readonly Filter muffle = new(Kind.Low, 18_000);
    float master, cutoff = 18_000;
    long clock; // muestras generadas

    public Synth(int? seed = null)
    {
        random = seed is { } s ? new Random(s) : new Random();
        scenes[0] = Rain();
        scenes[1] = Lofi();
        scenes[2] = Night();
    }

    /// <summary>Cuánto se oye una capa a esos minutos, de 0 a 1. Entra poco a poco.</summary>
    public static float Amount(int layer, float minutes)
    {
        if (layer == 0) return 1;
        float k = Math.Clamp((minutes - Starts[layer]) / 2.5f, 0, 1);
        return k * k * (3 - 2 * k);
    }

    /// <summary>Llena el búfer: 16 bits, dos canales.</summary>
    public void Render(Span<short> pcm)
    {
        for (int at = 0; at < pcm.Length / 2; at += Block)
        {
            int n = Math.Min(Block, pcm.Length / 2 - at);
            Array.Clear(left);
            Array.Clear(right);
            for (int i = 0; i < scenes.Length; i++) scenes[i].Render(this, i == Scene, n);
            clock += n;

            float slow = n * Dt;
            cutoff += ((Far ? 380 : 18_000) - cutoff) * Near(slow, .35f);
            muffle.Tune(cutoff);
            muffle.Run(left, right, n);
            float want = Playing ? MathF.Pow(Volume / 100f, 1.6f) * (Far ? .75f : 1.3f) : 0, step = (want - master) * Near(slow, Playing ? .4f : .35f) / n;
            for (int i = 0; i < n; i++)
            {
                master += step;
                pcm[(at + i) * 2] = Out(left[i] * master);
                pcm[(at + i) * 2 + 1] = Out(right[i] * master);
            }
        }
    }

    static float Near(float time, float slowness) => 1 - MathF.Exp(-time / slowness);

    /// <summary>Hasta .6 pasa igual; de ahí en adelante se dobla suave en vez de cortarse.</summary>
    static short Out(float v)
    {
        float a = Math.Abs(v);
        if (a > .6f) v = MathF.CopySign(.6f + .38f * MathF.Tanh((a - .6f) / .38f), v);
        return (short)(v * 32_000);
    }

    float R() => random.NextSingle();
    static float Hz(float note) => 440 * MathF.Pow(2, (note - 69) / 12);

    // --- Ambientes. Cada suceso recibe el momento en que suena y devuelve cuántos segundos faltan para el siguiente. ---

    Scenery Rain()
    {
        var s = new Scenery();
        s.Hiss(s.Bus(0, new(Kind.High, 500), new(Kind.Low, 5200)), .1f, false);
        s.Hiss(s.Bus(0), .77f, true);
        var drops = s.Bus(1);
        s.On(1, t =>
        {
            s.Tone(drops, 900 + R() * 1700, t, .07f + R() * .05f, .05f + R() * .09f, .002f, slide: 500 + R() * 300, pan: R());
            return .05f + R() * .22f;
        });
        var far = s.Bus(2, new Filter(Kind.Low, 170));
        s.On(2, t =>
        {
            s.Hit(far, t + 1, 4.4f, 3.85f, .7f, true);
            s.Hit(far, t + 2.2, 3.5f, 2.45f, .4f, true);
            return 11 + R() * 9;
        });
        Pad(s, .028f, [50, 57, 62, 66], [47, 54, 62, 66], [43, 55, 59, 66], [45, 57, 61, 64]);
        return s;
    }

    Scenery Lofi()
    {
        const float Beat = 60 / 74f;
        var s = new Scenery();
        int[][] chords = [[53, 57, 60, 64], [52, 55, 59, 62], [50, 53, 57, 60], [48, 52, 55, 59]];
        int[] roots = [41, 40, 38, 36], tune = [72, 74, 76, 79, 81, 84];
        int chord = 0, drum = 0, low = 0, place = 2;

        var piano = s.Bus(0, new Filter(Kind.Low, 1500));
        s.On(0, t =>
        {
            var notes = chords[chord++ % 4];
            for (int i = 0; i < notes.Length; i++)
                foreach (bool again in (bool[])[false, true])
                {
                    double at = t + (again ? Beat * 2.5 : 0) + i * .018;
                    s.Tone(piano, Hz(notes[i]), at, again ? 1.3f : 2.6f, again ? .05f : .085f, .012f, pan: .35f + i * .1f);
                    s.Tone(piano, Hz(notes[i] + 12), at, .7f, again ? .012f : .022f, .006f, true, pan: .35f + i * .1f);
                }
            return Beat * 4;
        });
        var vinyl = s.Bus(0, new Filter(Kind.Band, 2600, .5f));
        s.On(0, t => { s.Hit(vinyl, t, .012f, .025f + R() * .06f, .001f); return .03f + R() * .3f; }, false);
        s.Hiss(s.Bus(0, new Filter(Kind.Band, 3000)), .006f, false);

        Bus kick = s.Bus(1), snare = s.Bus(1, new Filter(Kind.Band, 1700, .6f)), hat = s.Bus(1, new Filter(Kind.High, 6500));
        s.On(1, t =>
        {
            int k = drum++ % 8;
            double at = t + (k % 2 == 1 ? Beat * .09 : 0); // con un poco de retraso, como tocado a mano
            if (k is 0 or 5) s.Tone(kick, 115, at, .32f, .42f, .003f, slide: 42);
            if (k is 2 or 6) s.Hit(snare, at, .2f, .21f);
            s.Hit(hat, at, k % 2 == 1 ? .05f : .035f, k % 2 == 1 ? .065f : .04f);
            return Beat / 2;
        });
        var bass = s.Bus(2);
        s.On(2, t =>
        {
            int k = low++ % 8, root = roots[k / 2];
            if (k % 2 == 0) s.Tone(bass, Hz(root), t, Beat * 1.7f, .3f, .02f);
            else s.Tone(bass, Hz(root + (R() < .5f ? 7 : 12)), t + Beat * .5, Beat * .8f, .2f, .02f);
            return Beat * 2;
        });
        var melody = s.Bus(3, new Filter(Kind.Low, 2200));
        s.On(3, t =>
        {
            if (R() < .62f)
            {
                place = Math.Clamp(place + random.Next(3) - 1, 0, tune.Length - 1);
                s.Tone(melody, Hz(tune[place]), t, 1.2f, .085f, .01f, pan: .6f);
                s.Tone(melody, Hz(tune[place]), t + Beat * .75, .9f, .028f, .01f, pan: .3f); // eco
            }
            return Beat * (R() < .3f ? .5f : 1);
        });
        return s;
    }

    Scenery Night()
    {
        var s = new Scenery();
        s.Hiss(s.Bus(0, new Filter(Kind.Low, 420) { Sway = 200 }), 1.12f, true);
        var crickets = s.Bus(1, new Filter(Kind.Band, 4300, 3));
        s.On(1, t =>
        {
            float f = 4100 + R() * 400, pan = R();
            for (int i = 0; i < 3; i++) s.Tone(crickets, f, t + i * .055, .045f, .05f, .008f, pan: pan);
            return .5f + R() * .5f;
        });
        s.Hiss(s.Bus(2, new Filter(Kind.Low, 260)), .45f, true);
        var fire = s.Bus(2, new Filter(Kind.Band, 1500, .5f));
        s.On(2, t => { s.Hit(fire, t, .015f + R() * .04f, .075f + R() * .3f, .001f, pan: .3f + R() * .4f); return .03f + R() * R() * .5f; });
        Pad(s, .034f, [45, 57, 64, 71], [41, 53, 60, 69], [48, 55, 64, 71], [43, 55, 62, 69]);
        return s;
    }

    /// <summary>La cuarta capa de Lluvia y Noche: acordes largos que se funden uno con otro.</summary>
    static void Pad(Scenery s, float loud, params int[][] chords)
    {
        int next = 0;
        var bus = s.Bus(3, new Filter(Kind.Low, 900));
        s.On(3, t =>
        {
            foreach (int note in chords[next++ % chords.Length])
            {
                s.Tone(bus, Hz(note - .06f), t, 11, loud, 3.5f, true, pan: .2f);
                s.Tone(bus, Hz(note + .06f), t, 11, loud, 3.5f, true, pan: .8f);
            }
            return 7;
        });
    }

    // --- Piezas ---

    enum Kind { Low, High, Band }

    /// <summary>Filtro de dos polos, en estéreo.</summary>
    sealed class Filter
    {
        readonly Kind kind;
        readonly float q, center;
        float b0, b1, b2, a1, a2, l1, l2, r1, r2, tuned;
        public float Sway; // cuánto se mece su frecuencia, como el viento

        public Filter(Kind kind, float hz, float q = .7f)
        {
            (this.kind, center) = (kind, hz);
            this.q = kind == Kind.Band ? q : MathF.Pow(10, q / 20);
            Tune(hz);
        }

        public void Drift(double time) { if (Sway > 0) Tune(center + Sway * MathF.Sin((float)(time * .07 % 1) * MathF.Tau)); }

        public void Tune(float hz)
        {
            if (hz == tuned) return;
            tuned = hz;
            float w = MathF.Tau * Math.Min(hz, Rate * .45f) / Rate, cos = MathF.Cos(w), alpha = MathF.Sin(w) / (2 * q), a0 = 1 + alpha;
            (b0, b1, b2) = kind switch
            {
                Kind.Low => ((1 - cos) / 2, 1 - cos, (1 - cos) / 2),
                Kind.High => ((1 + cos) / 2, -1 - cos, (1 + cos) / 2),
                _ => (alpha, 0, -alpha),
            };
            (b0, b1, b2, a1, a2) = (b0 / a0, b1 / a0, b2 / a0, -2 * cos / a0, (1 - alpha) / a0);
        }

        public void Run(float[] left, float[] right, int n)
        {
            for (int i = 0; i < n; i++)
            {
                float x = left[i], y = b0 * x + l1;
                l1 = b1 * x - a1 * y + l2;
                l2 = b2 * x - a2 * y;
                left[i] = y;
                x = right[i];
                y = b0 * x + r1;
                r1 = b1 * x - a1 * y + r2;
                r2 = b2 * x - a2 * y;
                right[i] = y;
            }
            if (Math.Abs(l1) + Math.Abs(r1) < 1e-15f) l1 = l2 = r1 = r2 = 0; // los números diminutos son lentos
        }
    }

    sealed class Bus(int layer, Filter[] filters)
    {
        public readonly int Layer = layer;
        public readonly Filter[] Filters = filters;
        public readonly List<Voice> Voices = [];
        public float Hiss; // ruido continuo
        public bool Brown;
        public float BrownLeft, BrownRight;
    }

    struct Voice
    {
        public long Start;
        public int Age, Length, Attack;
        public float Peak, Level, Fall, Phase, Step, Glide, Left, Right, Brown;
        public int GlideFor;
        public byte Wave; // 0 seno, 1 triángulo, 2 ruido blanco, 3 ruido marrón
    }

    /// <summary>Un ambiente: sus capas, lo que suena en ellas y lo próximo que va a sonar.</summary>
    sealed class Scenery
    {
        sealed class Happening(int layer, Func<double, float> what, bool seen)
        {
            public readonly int Layer = layer;
            public readonly Func<double, float> What = what;
            public readonly bool Seen = seen;
            public double Next;
        }

        readonly List<Bus> buses = [];
        readonly List<Happening> happenings = [];
        readonly float[] left = new float[Block], right = new float[Block], layers = [1, 0, 0, 0];
        float gain;
        bool on;
        uint seed = 0x9E3779B9;

        public Bus Bus(int layer, params Filter[] filters)
        {
            var b = new Bus(layer, filters);
            buses.Add(b);
            return b;
        }

        public void Hiss(Bus bus, float loud, bool brown) => (bus.Hiss, bus.Brown) = (loud, brown);
        public void On(int layer, Func<double, float> what, bool seen = true) => happenings.Add(new(layer, what, seen));

        public void Tone(Bus bus, float hz, double at, float length, float peak, float attack, bool triangle = false, float slide = 0, float pan = .5f) =>
            Add(bus, at, length, peak, attack, pan, (byte)(triangle ? 1 : 0), hz, slide);

        public void Hit(Bus bus, double at, float length, float peak, float attack = .002f, bool brown = false, float pan = .5f) =>
            Add(bus, at, length, peak, attack, pan, (byte)(brown ? 3 : 2), 0, 0);

        static void Add(Bus bus, double at, float length, float peak, float attack, float pan, byte wave, float hz, float slide)
        {
            int n = (int)(length * Rate), up = Math.Max(1, (int)(attack * Rate)), glide = (int)(n * .6f);
            bus.Voices.Add(new()
            {
                Start = (long)(at * Rate), Length = n, Attack = up, Peak = peak, Wave = wave,
                Fall = MathF.Pow(.0001f / peak, 1f / Math.Max(1, n - up)), Step = hz * Dt,
                Glide = slide > 0 ? MathF.Pow(slide / hz, 1f / glide) : 1, GlideFor = slide > 0 ? glide : 0,
                Left = MathF.Sqrt(2 * (1 - pan)), Right = MathF.Sqrt(2 * pan),
            });
        }

        float White()
        {
            seed ^= seed << 13; seed ^= seed >> 17; seed ^= seed << 5;
            return (int)seed / 2147483648f;
        }

        public void Render(Synth synth, bool chosen, int n)
        {
            double now = synth.clock / (double)Rate;
            if (chosen && !on) foreach (var h in happenings) h.Next = now + .05;
            on = chosen;
            if (!on && gain < .0005f) { if (gain > 0) { gain = 0; foreach (var b in buses) b.Voices.Clear(); } return; }
            float slow = n * Dt;
            gain += ((on ? 1 : 0) - gain) * Near(slow, .5f);
            for (int l = 0; l < Layers; l++) layers[l] += (Amount(l, synth.Minutes) - layers[l]) * Near(slow, .4f);

            if (on)
                foreach (var h in happenings)
                    while (h.Next < now + slow)
                    {
                        if (h.Seen && synth.Playing && layers[h.Layer] > .05f && synth.Notes.Count < 64) synth.Notes.Enqueue((h.Layer, synth.R(), Environment.TickCount64));
                        h.Next += h.What(h.Next);
                    }

            foreach (var b in buses)
            {
                float loud = layers[b.Layer] * gain;
                if (loud < .0005f) { b.Voices.RemoveAll(v => v.Start + v.Length < synth.clock); continue; }
                Array.Clear(left);
                Array.Clear(right);
                if (b.Hiss > 0)
                    for (int i = 0; i < n; i++)
                    {
                        float l = White(), r = White();
                        if (b.Brown) (l, r) = (b.BrownLeft = (b.BrownLeft + .02f * l) / 1.02f, b.BrownRight = (b.BrownRight + .02f * r) / 1.02f);
                        left[i] = l * b.Hiss;
                        right[i] = r * b.Hiss;
                    }
                for (int k = b.Voices.Count - 1; k >= 0; k--)
                {
                    var v = b.Voices[k];
                    Sing(ref v, (int)Math.Clamp(v.Start - synth.clock, 0, n), n);
                    if (v.Age >= v.Length) b.Voices.RemoveAt(k);
                    else b.Voices[k] = v;
                }
                foreach (var f in b.Filters) { f.Drift(now); f.Run(left, right, n); }
                for (int i = 0; i < n; i++)
                {
                    synth.left[i] += left[i] * loud;
                    synth.right[i] += right[i] * loud;
                }
            }
        }

        void Sing(ref Voice v, int from, int n)
        {
            for (int i = from; i < n && v.Age < v.Length; i++, v.Age++)
            {
                v.Level = v.Age < v.Attack ? v.Peak * v.Age / v.Attack : v.Age == v.Attack ? v.Peak : v.Level * v.Fall;
                float x = v.Wave switch
                {
                    0 => MathF.Sin(v.Phase * MathF.Tau),
                    1 => 1 - 4 * Math.Abs(v.Phase - .5f),
                    2 => White(),
                    _ => v.Brown = (v.Brown + .02f * White()) / 1.02f,
                };
                if ((v.Phase += v.Step) >= 1) v.Phase -= 1;
                if (v.Age < v.GlideFor) v.Step *= v.Glide;
                x *= v.Level;
                left[i] += x * v.Left;
                right[i] += x * v.Right;
            }
        }
    }
}
