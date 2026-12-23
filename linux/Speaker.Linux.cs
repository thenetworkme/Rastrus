using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Rastro;

/// <summary>Salida de audio en Linux: se le pasa el sonido al reproductor del sistema, que también vale con PipeWire.</summary>
static class Speaker
{
    static readonly (string file, string[] args)[] players =
    [
        ("/usr/bin/pacat", ["--playback", "--raw", "--format=s16le", "--rate=44100", "--channels=2", "--latency-msec=200", "--client-name=Rastro", "--stream-name=Sonido"]),
        ("/usr/bin/aplay", ["-q", "-t", "raw", "-f", "S16_LE", "-r", "44100", "-c", "2", "--buffer-time=200000"]),
    ];

    /// <summary>Pide trozos y los hace sonar hasta que fill devuelva false. Devuelve false si no hay reproductor o se cerró.</summary>
    public static bool Play(Func<short[], bool> fill)
    {
        var (file, args) = players.FirstOrDefault(p => File.Exists(p.file));
        if (file == null) return false;
        using var p = Process.Start(new ProcessStartInfo(file, args) { RedirectStandardInput = true, RedirectStandardError = true })!;
        p.ErrorDataReceived += (_, _) => { };
        p.BeginErrorReadLine();
        var pcm = new short[Synth.Rate / 20 * 2]; // 50 ms
        try
        {
            using var to = p.StandardInput.BaseStream;
            while (fill(pcm)) to.Write(MemoryMarshal.AsBytes(pcm.AsSpan())); // espera cuando el reproductor va lleno
            return true;
        }
        catch (IOException) { return false; }
        finally { if (!p.WaitForExit(1000)) p.Kill(); }
    }
}
