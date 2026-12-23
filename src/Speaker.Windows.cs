using System.Runtime.InteropServices;

namespace Rastro;

/// <summary>Salida de audio de Windows (waveOut).</summary>
static unsafe partial class Speaker
{
    [StructLayout(LayoutKind.Sequential, Pack = 1)] struct Format { public ushort tag, channels; public uint rate, bytes; public ushort align, bits, extra; }
    [StructLayout(LayoutKind.Sequential)] struct Header { public nint data; public uint length, recorded; public nint user; public uint flags, loops; public nint next, reserved; }

    [LibraryImport("winmm")] private static partial uint waveOutOpen(nint* h, uint device, Format* f, nint callback, nint instance, uint flags);
    [LibraryImport("winmm")] private static partial uint waveOutPrepareHeader(nint h, Header* p, int size);
    [LibraryImport("winmm")] private static partial uint waveOutUnprepareHeader(nint h, Header* p, int size);
    [LibraryImport("winmm")] private static partial uint waveOutWrite(nint h, Header* p, int size);
    [LibraryImport("winmm")] private static partial uint waveOutReset(nint h);
    [LibraryImport("winmm")] private static partial uint waveOutClose(nint h);

    const int Count = 4, Samples = Synth.Rate / 20 * 2; // cuatro trozos de 50 ms

    /// <summary>Pide trozos y los hace sonar hasta que fill devuelva false. Devuelve false si no hay salida de audio o se perdió.</summary>
    public static bool Play(Func<short[], bool> fill)
    {
        var f = new Format { tag = 1, channels = 2, rate = Synth.Rate, bytes = Synth.Rate * 4, align = 4, bits = 16 };
        using var ready = new AutoResetEvent(false);
        nint h;
        if (waveOutOpen(&h, uint.MaxValue, &f, ready.SafeWaitHandle.DangerousGetHandle(), 0, 0x50000 /* avisa con el evento */) != 0) return false;
        var heads = (Header*)NativeMemory.AllocZeroed((nuint)(Count * sizeof(Header)));
        var data = (short*)NativeMemory.AllocZeroed(Count * Samples * 2);
        var pcm = new short[Samples];
        try
        {
            for (int i = 0; i < Count; i++)
            {
                heads[i] = new() { data = (nint)(data + i * Samples), length = Samples * 2 };
                if (waveOutPrepareHeader(h, heads + i, sizeof(Header)) != 0) return false;
                heads[i].flags |= 1; // libre
            }
            for (int i = 0; ; i = (i + 1) % Count)
            {
                while ((Volatile.Read(ref heads[i].flags) & 1) == 0)
                    if (!ready.WaitOne(2000)) return false; // la salida dejó de responder
                if (!fill(pcm)) return true;
                pcm.CopyTo(new Span<short>(data + i * Samples, Samples));
                if (waveOutWrite(h, heads + i, sizeof(Header)) != 0) return false;
            }
        }
        finally
        {
            waveOutReset(h);
            for (int i = 0; i < Count; i++) waveOutUnprepareHeader(h, heads + i, sizeof(Header));
            waveOutClose(h);
            NativeMemory.Free(heads);
            NativeMemory.Free(data);
        }
    }
}
