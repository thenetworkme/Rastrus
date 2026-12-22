namespace Rastro;

static class Icons
{
    /// <summary>PNG del ícono de una app, guardado la primera vez. null si no hay.</summary>
    public static string? File(string dir, long app, string? exe)
    {
        string folder = Path.Combine(dir, "iconos"), png = Path.Combine(folder, app + ".png");
        if (System.IO.File.Exists(png)) return png;
        if (string.IsNullOrEmpty(exe) || !System.IO.File.Exists(exe)) return null;
        Directory.CreateDirectory(folder);
        return Canvas.SaveIcon(exe, png) ? png : null;
    }
}
