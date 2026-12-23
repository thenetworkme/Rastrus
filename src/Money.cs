using System.Globalization;

namespace Rastro;

/// <summary>Day: aaaammdd, el día elegido. Cents: con signo, negativo si es una pérdida.</summary>
public record MoneyRow(long Id, int Day, long Cents, string Source, string Note);

/// <summary>Ganancias y pérdidas anotadas a mano, de donde sea.</summary>
public static class Money
{
    public const long Max = 10_000_000_000_000; // el mismo límite que la nube
    public const int MaxSource = 24, MaxNote = 80;

    public static int Today => int.Parse(DateTime.Now.ToString("yyyyMMdd", CultureInfo.InvariantCulture));

    /// <summary>Céntimos de un monto escrito como 1250.5, 1,250.50 o 12,5. 0 si no es un monto; el signo no se escribe, se elige.</summary>
    public static long Cents(string text)
    {
        text = text.Trim().TrimStart('$').Trim();
        string[] groups = text.Split('.')[0].Split(',');
        bool thousands = groups.Length > 1 && groups[0].Length is >= 1 and <= 3 && groups.Skip(1).All(g => g.Length == 3);
        text = thousands ? text.Replace(",", "") : text.Replace(',', '.');
        return decimal.TryParse(text, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var v) && v is > 0 and <= Max / 100 ? (long)Math.Round(v * 100, MidpointRounding.AwayFromZero) : 0;
    }

    public static string Say(long cents) => (cents < 0 ? "−$" : cents > 0 ? "+$" : "$") + (Math.Abs(cents) / 100m).ToString(cents % 100 == 0 ? "N0" : "N2", CultureInfo.InvariantCulture);

    /// <summary>Lee "día|céntimos|origen|nota", como lo envían la ventana y la píldora. null si algo no vale.</summary>
    public static MoneyRow? Read(string text)
    {
        if (text.Length > 300 || text.Split('|', 4) is not [var day, var cents, var source, var note]) return null;
        if (!DateTime.TryParseExact(day, "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) || d.Year is < 1970 or > 2999 || d > DateTime.Now) return null;
        if (!long.TryParse(cents, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out long c) || c == 0 || c is < -Max or > Max) return null;
        (source, note) = (Store.OneLine(source, MaxSource), Store.OneLine(note, MaxNote));
        return source.Length == 0 ? null : new(0, int.Parse(day), c, source, note);
    }
}
