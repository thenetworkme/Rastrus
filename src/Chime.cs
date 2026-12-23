namespace Rastro;

/// <summary>Los avisos del pomodoro. Se generan aquí para no depender del sonido de avisos del sistema, que puede ser casi inaudible o estar apagado.</summary>
public static class Chime
{
    const int Rate = 44_100;

    /// <summary>Campanas en WAV: bajan al empezar el descanso y suben al volver al trabajo.</summary>
    public static byte[] Wav(bool rest)
    {
        double[] notes = rest ? [783.99, 659.26, 523.25] : [523.25, 659.26, 783.99, 1046.50];
        double gap = rest ? .34 : .17, ring = 1.9, wake = .6; // silencio inicial: unos auriculares Bluetooth dormidos se comen el principio
        var mix = new double[(int)(Rate * (wake + gap * (notes.Length - 1) + ring))];
        for (int n = 0; n < notes.Length; n++)
        {
            int at = (int)(Rate * (wake + gap * n));
            for (int i = 0; i < (int)(Rate * ring); i++)
            {
                double t = (double)i / Rate, w = 2 * Math.PI * notes[n] * t;
                double bell = Math.Sin(w) * Math.Exp(-2.6 * t) + .35 * Math.Sin(2 * w) * Math.Exp(-4.5 * t) + .12 * Math.Sin(4.2 * w) * Math.Exp(-9 * t);
                mix[at + i] += bell * Math.Min(1, t / .004) * Math.Min(1, (ring - t) / .05); // sin chasquidos al empezar ni al acabar
            }
        }
        double scale = .6 * short.MaxValue / mix.Max(Math.Abs);
        using var ms = new MemoryStream();
        using (var w = new BinaryWriter(ms))
        {
            int size = mix.Length * 2;
            w.Write("RIFF"u8); w.Write(36 + size); w.Write("WAVEfmt "u8); w.Write(16);
            w.Write((short)1); w.Write((short)1); w.Write(Rate); w.Write(Rate * 2); w.Write((short)2); w.Write((short)16); // PCM, un canal, 16 bits
            w.Write("data"u8); w.Write(size);
            foreach (double v in mix) w.Write((short)(v * scale));
        }
        return ms.ToArray();
    }
}
