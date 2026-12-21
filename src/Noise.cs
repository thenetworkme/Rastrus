using System.Runtime.InteropServices;

namespace Rastro;

/// <summary>Sonido de enfoque: ruido marrón generado aquí mismo, en bucle. Solo suena mientras la sesión corre.</summary>
static unsafe partial class Noise
{
    const int Rate = 44100, Seconds = 20, Blend = Rate; // el final se funde con el principio para que no se note el corte

    [LibraryImport("winmm")] private static partial int PlaySoundW(byte* sound, nint module, uint flags);

    static byte* wav;

    public static bool On { get; set; }

    public static void Sync(bool running)
    {
        bool play = On && running;
        if (play == (wav != null)) return;
        if (play)
        {
            wav = Build();
            if (PlaySoundW(wav, 0, 1 | 2 | 4 | 8 /* sin esperar, sin sonido por defecto, desde memoria, en bucle */) != 0) return;
            On = false; // no hay salida de audio
        }
        PlaySoundW(null, 0, 0);
        NativeMemory.Free(wav);
        wav = null;
    }

    static byte* Build()
    {
        const int N = Rate * Seconds;
        var raw = new float[N + Blend];
        var random = new Random(7);
        float x = 0;
        for (int i = 0; i < raw.Length; i++) raw[i] = x = (x + .02f * (random.NextSingle() * 2 - 1)) / 1.02f;
        byte* b = (byte*)NativeMemory.Alloc(44 + N * 2);
        "RIFF"u8.CopyTo(new Span<byte>(b, 4));
        *(int*)(b + 4) = 36 + N * 2;
        "WAVEfmt "u8.CopyTo(new Span<byte>(b + 8, 8));
        *(int*)(b + 16) = 16;
        *(short*)(b + 20) = 1; // PCM
        *(short*)(b + 22) = 1; // mono
        *(int*)(b + 24) = Rate;
        *(int*)(b + 28) = Rate * 2;
        *(short*)(b + 32) = 2;
        *(short*)(b + 34) = 16;
        "data"u8.CopyTo(new Span<byte>(b + 36, 4));
        *(int*)(b + 40) = N * 2;
        var pcm = (short*)(b + 44);
        for (int i = 0; i < N; i++)
        {
            float k = Math.Min(1, i / (float)Blend), v = raw[i] * MathF.Sqrt(k) + (k < 1 ? raw[N + i] * MathF.Sqrt(1 - k) : 0);
            pcm[i] = (short)(Math.Clamp(v * 1.1f, -1, 1) * 32000);
        }
        return b;
    }
}
