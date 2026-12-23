namespace Rastro;

/// <summary>El aviso de que ya se puede ver cómo fue el día. Ajustes: recap (la hora, u "off"), recapday (el último día avisado),
/// recapseen (el último día visto o descartado) y recapshow (el día que la ventana debe abrir al llegar desde el aviso).</summary>
public static class Recap
{
    public const string Default = "21";
    const long Enough = 30 * 60_000; // sin sesiones, menos que esto no merece un aviso

    public static bool Valid(string hour) => hour == "off" || int.TryParse(hour, out int h) && h is >= 17 and <= 23 && hour == h.ToString();
    public static string Key(DateTime day) => day.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>Si toca avisar ahora. busy: hay una sesión en marcha o no hay nadie; entonces espera. today: tiempo en sesión y en el PC.</summary>
    public static bool Due(string? hour, string? last, DateTime now, bool busy, Func<(long inside, long used)> today)
    {
        if (busy || !int.TryParse(hour ?? Default, out int h) || now.Hour < h || last == Key(now)) return false;
        var (inside, used) = today();
        return inside >= 60_000 || used >= Enough;
    }

    public static string Say(long inside, long used)
    {
        long m = (inside >= 60_000 ? inside : used) / 60_000;
        return (m < 60 ? $"{m} min" : m % 60 == 0 ? $"{m / 60}h" : $"{m / 60}h {m % 60}m") + (inside >= 60_000 ? " en sesión" : " en el PC");
    }
}
