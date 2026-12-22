namespace Rastro;

/// <summary>Lo que piden al sistema los dos procesos de Rastro. La versión de Linux está en linux/Sys.Linux.cs.</summary>
static unsafe class Sys
{
    /// <summary>Abre un archivo, una carpeta o una dirección con su programa.</summary>
    public static void Open(string target) => Native.ShellExecuteW(0, "open", target, null, null, 1);

    /// <summary>Otro proceso de Rastro.</summary>
    public static void Run(string args, bool show = true) => Native.ShellExecuteW(0, "open", Environment.ProcessPath!, args, null, show ? 1 : 0);

    /// <summary>null si ya hay otro proceso igual con esos datos.</summary>
    public static IDisposable? Single(string kind, string dir)
    {
        var m = new Mutex(true, $@"Local\{kind}:" + dir.ToLowerInvariant().Replace('\\', '/'), out bool first);
        if (first) return m;
        m.Dispose();
        return null;
    }

    /// <summary>Pone delante la ventana que ya está abierta.</summary>
    public static void ShowWindow(string dir)
    {
        nint open = Native.FindWindowW(Host.Class, "Rastro");
        if (open == 0) return;
        if (Native.IsIconic(open) != 0) Native.ShowWindow(open, 9);
        Native.SetForegroundWindow(open);
    }

    /// <summary>Da una orden al proceso principal y espera su respuesta (ver Program.Act). 0 si no contesta.</summary>
    public static int Send(string dir, string text)
    {
        nint main = Native.FindWindowW(Program.Class, dir.ToLowerInvariant());
        if (main == 0) return 0;
        fixed (char* chars = text)
        {
            var c = new Native.COPYDATASTRUCT { data = 1, size = (uint)text.Length * 2, ptr = (nint)chars };
            nint result;
            return Native.SendMessageTimeoutW(main, Native.WM_COPYDATA, 0, (nint)(&c), 2, 5000, &result) == 0 ? 0 : (int)result;
        }
    }
}
