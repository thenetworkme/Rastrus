namespace Rastro;

/// <summary>Enciende y apaga el sonido con la sesión, y recuerda lo elegido. El hilo y la salida de audio solo existen mientras suena.</summary>
sealed class Sound(Action<Exception> log)
{
    public static readonly string[] Scenes = ["Lluvia", "Lofi", "Noche"];
    public const int Styles = 3; // hilo, aro y puntos

    public readonly Synth Synth = new();
    readonly Lock gate = new();
    Thread? thread;

    public bool On { get; set; }
    public int Style { get; set; } = 1;
    public int Scene { get => Synth.Scene; set => Synth.Scene = value; }
    public int Volume { get => Synth.Volume; set => Synth.Volume = Math.Clamp(value, 0, 100); }
    public bool Playing => Synth.Playing;

    /// <summary>encendido,ambiente,forma,volumen. Lo que no valga se queda como estaba.</summary>
    public string Saved
    {
        get => $"{(On ? 1 : 0)},{Scene},{Style},{Volume}";
        set
        {
            var p = value.Split(',');
            if (p.Length != 4 || !int.TryParse(p[1], out int scene) || !int.TryParse(p[2], out int style) || !int.TryParse(p[3], out int volume)) return;
            if (scene < 0 || scene >= Scenes.Length || style is < 0 or >= Styles) return;
            (On, Scene, Style, Volume) = (p[0] == "1", scene, style, volume);
        }
    }

    /// <summary>Suena solo con la sesión en marcha. far: de lejos, porque hay una distracción.</summary>
    public void Sync(bool running, bool far, long ms)
    {
        lock (gate)
        {
            Synth.Minutes = ms / 60_000f;
            Synth.Far = far;
            Synth.Playing = On && running;
            if (!Synth.Playing || thread != null) return;
            thread = new Thread(Loop) { IsBackground = true, Priority = ThreadPriority.AboveNormal, Name = "Sonido" };
            thread.Start();
        }
    }

    void Loop()
    {
        bool told = false;
        while (true)
        {
            bool played = false;
            try { played = Speaker.Play(Fill); }
            catch (Exception e) { if (!told) log(e); told = true; }
            lock (gate) if (!Synth.Playing) { thread = null; return; }
            if (!played) Thread.Sleep(5000); // sin salida de audio, o se desconectó: se vuelve a intentar
        }
    }

    /// <summary>false: ya se apagó y se puede cerrar la salida.</summary>
    bool Fill(short[] pcm)
    {
        if (Synth.Silent) return false;
        Synth.Render(pcm);
        return true;
    }
}
