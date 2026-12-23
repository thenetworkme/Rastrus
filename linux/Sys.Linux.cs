using System.Diagnostics;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;

namespace Rastro;

/// <summary>Lo que piden al sistema los dos procesos de Rastro. Se hablan por un socket en una carpeta que solo puede leer el usuario.</summary>
static class Sys
{
    public static void Open(string target)
    {
        if (target.StartsWith("http")) Task.Run(() => OpenWeb(target)); // puede tardar, y a veces lo pide el hilo de la ventana
        else Start("xdg-open", target);
    }

    static readonly string[] Browsers = ["x-www-browser", "firefox", "google-chrome", "google-chrome-stable", "chromium", "chromium-browser", "brave-browser", "brave", "vivaldi-stable", "microsoft-edge", "opera", "librewolf", "epiphany"];

    /// <summary>Prueba con el escritorio, con xdg-open y, si no hay navegador predeterminado, con los más comunes.</summary>
    static void OpenWeb(string url)
    {
        try
        {
            if (Gtk.Launch(url)) return;
            string why = "no está instalado";
            if (Find("xdg-open"))
            {
                using var p = Process.Start(new ProcessStartInfo("xdg-open", [url]))!;
                if (!p.WaitForExit(8000) || p.ExitCode == 0) return; // si sigue en marcha, es que es el propio navegador
                why = $"salió con {p.ExitCode}";
            }
            string? other = Browsers.FirstOrDefault(Find);
            Program.Log(new InvalidOperationException($"No hay navegador predeterminado (xdg-open {why}); se usa: {other ?? "ninguno"}"));
            if (other != null) Start(other, url);
        }
        catch (Exception e) { Program.Log(e); }
    }

    static bool Find(string program) => (Environment.GetEnvironmentVariable("PATH") ?? "").Split(':').Any(d => d.Length > 0 && File.Exists(Path.Combine(d, program)));

    public static void Run(string args, bool show = true) => Process.Start(new ProcessStartInfo(Executable, args))?.Dispose();

    static string Executable => Path.Combine(AppContext.BaseDirectory, "rastro");

    /// <summary>Con qué se abre Rastro desde fuera: la AppImage, si salió de una, porque su contenido desaparece al cerrarse.</summary>
    public static string Self => Update.AppImage ?? Executable;

    /// <summary>Abre Rastro otra vez en cuanto termine este proceso.</summary>
    public static void StartAfterExit(string[] args) =>
        Start("/bin/sh", ["-c", "p=$1; shift; n=0; while kill -0 $p 2>/dev/null && [ $n -lt 200 ]; do sleep 0.1; n=$((n+1)); done; exec \"$@\"", "rastro", Environment.ProcessId.ToString(), Self, .. args]);

    /// <summary>Cierra la ventana y espera a que lo haga. Devuelve si estaba abierta.</summary>
    public static bool CloseWindow(string dir)
    {
        string s = Name("RastroVentana", dir, "sock");
        if (Send(s, "quit", -1) == -1) return false;
        for (int i = 0; i < 50 && Send(s, "", -1) != -1; i++) Thread.Sleep(100);
        return true;
    }

    public static bool Start(string program, params string[] args)
    {
        try { Process.Start(new ProcessStartInfo(program, args) { RedirectStandardError = false })?.Dispose(); return true; }
        catch (System.ComponentModel.Win32Exception e) { Program.Log(e); return false; } // no está instalado
    }

    /// <summary>Carpeta de la sesión del usuario; se vacía al reiniciar.</summary>
    public static string Runtime
    {
        get
        {
            string at = Environment.GetEnvironmentVariable("XDG_RUNTIME_DIR") is { Length: > 0 } d && Directory.Exists(d) ? d
                : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolderOption.Create), "rastro-sesion");
            return Directory.CreateDirectory(Path.Combine(at, "rastro"), UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute).FullName;
        }
    }

    static string Name(string kind, string dir, string end) => Path.Combine(Runtime, $"{kind}-{Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(dir)))[..12]}.{end}");

    /// <summary>null si ya hay otro proceso igual con esos datos. El bloqueo se suelta solo si el proceso muere.</summary>
    public static IDisposable? Single(string kind, string dir)
    {
        try { return new FileStream(Name(kind, dir, "lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None); }
        catch (IOException) { return null; }
    }

    public static void ShowWindow(string dir) => Send(Name("RastroVentana", dir, "sock"), "show", 0);
    public static int Send(string dir, string text) => Send(Name("Rastro", dir, "sock"), text, 0);

    static int Send(string socket, string text, int failed)
    {
        try
        {
            using var s = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified) { SendTimeout = 5000, ReceiveTimeout = 5000 };
            s.Connect(new UnixDomainSocketEndPoint(socket));
            s.Send(Encoding.UTF8.GetBytes(text));
            s.Shutdown(SocketShutdown.Send);
            var answer = new byte[1];
            return s.Receive(answer) == 1 ? answer[0] : failed;
        }
        catch (SocketException) { return failed; }
    }

    /// <summary>Atiende órdenes en el hilo de la ventana. Solo después de Single: el socket que hubiera es de un proceso que ya no está.</summary>
    public static void Listen(string kind, string dir, Func<string, int> handle)
    {
        string file = Name(kind, dir, "sock");
        File.Delete(file);
        var server = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
        server.Bind(new UnixDomainSocketEndPoint(file));
        server.Listen(8);
        new Thread(() =>
        {
            while (true)
                try
                {
                    using var s = server.Accept();
                    s.ReceiveTimeout = 2000;
                    var buf = new byte[8192];
                    int n = 0;
                    for (int r; n < buf.Length && (r = s.Receive(buf, n, buf.Length - n, SocketFlags.None)) > 0;) n += r;
                    string text = Encoding.UTF8.GetString(buf, 0, n);
                    var done = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
                    Gtk.Invoke(() =>
                    {
                        try { done.SetResult(handle(text)); }
                        catch (Exception e) { Program.Log(e); done.SetResult(0); }
                    });
                    s.Send([done.Task.Wait(5000) ? (byte)done.Task.Result : (byte)0]);
                }
                catch (SocketException) { }
        }) { IsBackground = true }.Start();
    }

    /// <summary>Pide a todas las copias abiertas que se cierren. Devuelve si lo hicieron.</summary>
    public static bool QuitAll()
    {
        var open = Directory.GetFiles(Runtime, "*.sock").Where(f => Send(f, "quit", -1) != -1).ToList();
        for (int i = 0; i < 100 && open.Count > 0; i++)
        {
            Thread.Sleep(100);
            open.RemoveAll(f => Send(f, "", -1) == -1);
        }
        return open.Count == 0;
    }
}
