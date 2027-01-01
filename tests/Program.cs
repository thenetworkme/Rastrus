using System.Text.Json;
using Rastro;

Console.OutputEncoding = System.Text.Encoding.UTF8;
int failed = 0, total = 0, seen = 0;
int[] share = args is [var some] ? [.. some.Split('/').Select(int.Parse)] : [1, 1]; // 1/4: solo una de cada cuatro, para pasarlas a la vez
AppId A = new("a", "App A"), B = new("b", "App B");
const long T = 1_800_000_000_000, S = 1000, M = 60_000;

void Test(string name, Action body)
{
    if (seen++ % share[1] != share[0] - 1) return;
    total++;
    try { body(); Console.WriteLine($"ok    {name}"); }
    catch (Exception e) { failed++; Console.WriteLine($"FALLA {name}: {e.Message}"); }
}
string Local(string path) => OperatingSystem.IsWindows() ? path : path.Replace("C:", "").Replace('\\', '/');
void Eq(object? want, object? got) { if (!Equals(want, got)) throw new Exception($"esperado {want}, obtenido {got}"); }

// Ticks cada 15 s entre dos instantes, como la app real.
void Ticks(Tracker t, long from, long to, Func<long, long> input, bool display = false)
{
    for (long n = from; n <= to; n += 15 * S) t.Tick(n, input(n), display);
}

Test("cambio de app no solapa ni deja huecos", () =>
{
    var f = new Fake(); var t = new Tracker(f);
    t.Focus(A, "x", T, T); t.Focus(B, "y", T + 10 * S, T + 10 * S); t.Stop(T + 30 * S);
    Eq("a:x 0-10|b:y 10-30", f.Show(T));
});
Test("tramo menor de 1 s se descarta", () =>
{
    var f = new Fake(); var t = new Tracker(f);
    t.Focus(A, "x", T, T); t.Focus(B, "y", T + 500, T + 500); t.Stop(T + 5 * S);
    Eq("b:y 0.5-5", f.Show(T));
});
Test("título estable parte el tramo donde empezó", () =>
{
    var f = new Fake(); var t = new Tracker(f);
    t.Focus(A, "x", T, T); t.Focus(A, "z", T + 10 * S, T); Eq(true, t.TitlePending);
    t.Focus(A, "z", T + 12 * S, T); Eq(false, t.TitlePending); t.Stop(T + 20 * S);
    Eq("a:x 0-10|a:z 10-20", f.Show(T));
});
Test("título inestable no crea tramos", () =>
{
    var f = new Fake(); var t = new Tracker(f);
    t.Focus(A, "x", T, T);
    for (int i = 1; i <= 20; i++) t.Focus(A, "giro" + i, T + i * 2 * S, T);
    t.Stop(T + 50 * S);
    Eq("a:x 0-50", f.Show(T));
});
Test("ausencia se descuenta desde la última actividad", () =>
{
    var f = new Fake(); var t = new Tracker(f);
    t.Focus(A, "x", T, T);
    Ticks(t, T, T + 10 * M, n => Math.Min(n, T + 60 * S));
    Eq(true, t.Idle);
    t.Tick(T + 10 * M + 15 * S, T + 10 * M + 5 * S, false); t.Stop(T + 11 * M);
    Eq("a:x 0-60|a:x 605-660", f.Show(T));
});
Test("variación de milisegundos no termina la ausencia", () =>
{
    var f = new Fake(); var t = new Tracker(f);
    t.Focus(A, "x", T, T);
    Ticks(t, T, T + 10 * M, n => T + 60 * S + n / 15000 % 2 * 16);
    Eq(true, t.Idle); Eq(1, f.Segs.Count);
});
Test("cambio de ventana durante la ausencia no cuenta", () =>
{
    var f = new Fake(); var t = new Tracker(f);
    t.Focus(A, "x", T, T); Ticks(t, T, T + 5 * M, _ => T + 30 * S);
    foreach (var (title, s) in new[] { ("y", 1), ("z", 2), ("z", 5) }) t.Focus(B, title, T + 5 * M + s * S, T + 30 * S);
    Eq("a:x 0-30", f.Show(T));
    t.Tick(T + 5 * M + 15 * S, T + 5 * M + 10 * S, false); t.Stop(T + 5 * M + 20 * S);
    Eq("a:x 0-30|b:z 310-320", f.Show(T));
});
Test("video evita la ausencia y al terminar corre el plazo", () =>
{
    var f = new Fake(); var t = new Tracker(f);
    t.Focus(A, "x", T, T);
    Ticks(t, T, T + 20 * M, _ => T, display: true); Eq(false, t.Idle);
    Ticks(t, T + 20 * M + 15 * S, T + 24 * M, _ => T); Eq(true, t.Idle);
    Eq("a:x 0-1200", f.Show(T));
});
Test("bloqueo y suspensión combinados", () =>
{
    var f = new Fake(); var t = new Tracker(f);
    t.Focus(A, "x", T, T);
    t.SetHold(Hold.Locked, true, T + 10 * S); t.SetHold(Hold.Asleep, true, T + 20 * S);
    t.SetHold(Hold.Asleep, false, T + 30 * S); t.Focus(B, "y", T + 40 * S, T + 40 * S);
    Eq("a:x 0-10", f.Show(T));
    t.SetHold(Hold.Locked, false, T + 50 * S); t.Stop(T + 60 * S);
    Eq("a:x 0-10|b:y 50-60", f.Show(T));
});
Test("pausa con cambio de título no registra", () =>
{
    var f = new Fake(); var t = new Tracker(f);
    t.Focus(A, "x", T, T); t.SetHold(Hold.Paused, true, T + 10 * S);
    t.Focus(A, "z", T + 12 * S, T); t.Focus(A, "z", T + 15 * S, T);
    t.SetHold(Hold.Paused, false, T + 20 * S); t.Stop(T + 30 * S);
    Eq("a:x 0-10|a:z 20-30", f.Show(T));
});
Test("hueco sin aviso (suspensión moderna) no es uso", () =>
{
    var f = new Fake(); var t = new Tracker(f);
    t.Focus(A, "x", T, T); t.Tick(T + 15 * S, T + 15 * S, false);
    t.Tick(T + 60 * M, T + 60 * M, false); t.Stop(T + 60 * M + 20 * S);
    Eq("a:x 0-15|a:x 3600-3620", f.Show(T));
});
Test("reloj hacia atrás no da tiempos negativos", () =>
{
    var f = new Fake(); var t = new Tracker(f);
    t.Focus(A, "x", T, T); t.Tick(T + 30 * S, T + 30 * S, false);
    t.Tick(T - 60 * M, T - 60 * M, false); t.Stop(T - 60 * M + 10 * S);
    Eq("a:x 0-30|a:x -3600--3590", f.Show(T));
});
Test("app excluida no se registra", () =>
{
    var f = new Fake(); var t = new Tracker(f);
    t.Focus(A, "x", T, T); t.Focus(null, "", T + 5 * S, T); t.Focus(B, "y", T + 9 * S, T); t.Stop(T + 12 * S);
    Eq("a:x 0-5|b:y 9-12", f.Show(T));
});
Test("limpieza de títulos", () =>
{
    Eq("Compilar", Titles.Clean("⠂ Compilar")); Eq("Compilar", Titles.Clean("✳ Compilar"));
    Eq("Correo", Titles.Clean("(3) Correo - Brave")); Eq("(borrador) Correo", Titles.Clean("(borrador) Correo"));
    Eq("Docs", Titles.Clean("Docs and 4 more pages - Personal - Microsoft\u200B Edge"));
    Eq("Docs", Titles.Clean("Docs y 1 página más - Personal - Microsoft Edge"));
    Eq("Docs - Trabajo", Titles.Clean("Docs - Trabajo: Microsoft\u200B Edge"));
    Eq("Tom and 3 cats", Titles.Clean("Tom and 3 cats - Brave")); Eq("✳", Titles.Clean("✳")); Eq("", Titles.Clean(""));
});
Test("privacidad de config", () =>
{
    var c = Config.Parse(Config.Default); Eq("", c.Title(A, "Banco - [InPrivate] - Microsoft Edge")); Eq("Doc", c.Title(A, "Doc")); Eq("", c.Title(new(OperatingSystem.IsWindows() ? "brave" : "brave-browser", "Brave"), "Doc")); Eq("", c.Title(A, "Banco — Navegación privada de Mozilla Firefox")); Eq("Doc", c.Title(A, "Doc — Mozilla Firefox"));
    c = Config.Parse("""{"excluirApps":["A.exe"],"sinTitulo":["b"]}"""); Eq(true, c.Excludes(A)); Eq(false, c.Excludes(B)); Eq("", c.Title(B, "secreto"));
    string f = Path.GetTempFileName();
    foreach (var bad in new[] { "{roto", "[]", """{"sinTitulo":"b"}""" }) { File.WriteAllText(f, bad); c = Config.Load(f); Eq(true, c.Broken); Eq("", c.Title(A, "secreto")); }
    File.Delete(f);
});

string dir = Directory.CreateTempSubdirectory("rastro-test").FullName, db = Path.Combine(dir, "ñ.db");
Test("cierre inesperado conserva el último guardado", () =>
{
    var s = new Store(db); var t = new Tracker(s); // nunca se cierra: simula que el proceso muere
    t.Focus(A, "título ñ 🎉", T, T); t.Tick(T + 50 * S, T + 50 * S, false); t.Checkpoint(T + 60 * S);
    using var other = new Store(db); var g = other.Segments(0);
    Eq(1, g.Count); Eq("título ñ 🎉", g[0].title); Eq(T + 60 * S, g[0].end);
});
Test("minutos abiertos se acumulan por día", () =>
{
    using var s = new Store(db); s.AddOpenMinute(20270115, [A, B]); s.AddOpenMinute(20270115, [A]); s.AddOpenMinute(20270116, [A]);
    Eq(4L, s.OpenMinutes(0).Sum(x => x.minutes)); Eq(2L, s.OpenMinutes(0).Where(x => x.day == 20270115).Max(x => x.minutes));
});
Test("la medianoche parte el tramo entre dos días", () =>
{
    var today = new DateTime(2026, 12, 21); long mid = new DateTimeOffset(today).ToUnixTimeMilliseconds();
    var d = Report.Split([(1, "x", mid - 5 * M, mid + 3 * M)], today, 2);
    Eq(5 * M, d[0].Used[1]); Eq(3 * M, d[1].Used[1]);
});
Test("el reporte no deja pasar HTML de un título", () =>
{
    using var s = new Store(Path.Combine(dir, "x.db")); var now = DateTime.Now; long n = new DateTimeOffset(now).ToUnixTimeMilliseconds();
    const string evil = "</script><script>alert(1)</script>";
    s.SetEnd(s.Open(A, evil, n - 60 * S), n);
    string html = Report.Build(s, new(now.Year, now.Month, 1), now, new Rules()).ReplaceLineEndings("\n"); Eq(false, html.Contains(evil));
    int i = html.IndexOf("const DATA = ") + 13;
    using var doc = JsonDocument.Parse(html[i..html.IndexOf(";\n", i)]);
    Eq(true, doc.RootElement.GetProperty("days").EnumerateArray().Any(x => x.GetProperty("titles").EnumerateObject().Any(p => p.Value[0][0].GetString() == evil)));
});

Test("un archivo por mes: se actualiza y los pasados se completan una vez", () =>
{
    string d = Path.Combine(dir, "meses"); Directory.CreateDirectory(d);
    using var s = new Store(Path.Combine(d, "m.db"));
    void Add(string title, DateTime at) { long t = new DateTimeOffset(at).ToUnixTimeMilliseconds(); s.SetEnd(s.Open(A, title, t), t + 60 * S); }
    Add("octubre-31", new(2026, 10, 31, 12, 0, 0)); Add("diciembre-1", new(2026, 12, 1, 9, 0, 0));
    string cur = Report.Write(s, d, new(2026, 12, 2, 10, 0, 0));
    Eq("reporte-2026-12.html", Path.GetFileName(cur));
    Eq("reporte-2026-10.html,reporte-2026-11.html,reporte-2026-12.html", string.Join(",", Directory.GetFiles(d, "*.html").Select(Path.GetFileName).Order()));
    string oct = Path.Combine(d, "reporte-2026-10.html"), nov = Path.Combine(d, "reporte-2026-11.html");
    Eq(true, File.ReadAllText(oct).Contains("octubre-31")); Eq(false, File.ReadAllText(oct).Contains("diciembre-1"));
    File.WriteAllText(oct, "completo"); File.SetLastWriteTime(oct, new(2026, 11, 3)); File.WriteAllText(nov, "a medias"); File.SetLastWriteTime(nov, new(2026, 11, 20));
    Add("diciembre-2", new(2026, 12, 2, 11, 0, 0)); Report.Write(s, d, new(2026, 12, 2, 12, 0, 0));
    Eq("completo", File.ReadAllText(oct)); Eq(false, File.ReadAllText(nov) == "a medias"); Eq(true, File.ReadAllText(cur).Contains("diciembre-2"));
    Eq(3, Directory.GetFiles(d, "*.html").Length);
});

Test("categorías: gana la primera y app + título exigen ambos", () =>
{
    var r = Rules.Parse("""{"categorias":[{"nombre":"P","titulos":["payroll"]},{"nombre":"E","apps":["msedge.exe"],"titulos":["docs"]},{"nombre":"C","apps":["discord"],"enfoque":false},{"nombre":"Vacía"}]}""");
    Eq(0, r.Find("discord", "PayrollVerification")); Eq(1, r.Find("msedge", "Mis Docs")); Eq(-1, r.Find("msedge", "Otra")); Eq(-1, r.Find("code", "docs")); Eq(2, r.Find("discord", "")); Eq(false, r.List[2].Focus);
    Eq(0, Rules.Parse(Config.Default).List.Count(c => c.Focus)); // los proyectos los crea el usuario
    Eq(0, Rules.Parse("{}").List.Count);
    string f = Path.Combine(dir, "reglas.json");
    foreach (var bad in new[] { "{roto", """{"categorias":[{"apps":["x"]}]}""", """{"categorias":{}}""" }) { File.WriteAllText(f, bad); Eq(true, Rules.Load(f).Broken); }
});
Test("bloques de enfoque", () =>
{
    string Show(params (string?, long, long)[] s) => string.Join("|", Focus.Blocks(s.Select(x => (x.Item1, x.Item2 * M, x.Item3 * M))).Select(b => $"{b.Label} {b.Start / M}-{b.End / M} {b.Active / M}"));
    Eq("a 0-25 25", Show(("a", 0, 25))); Eq("", Show(("a", 0, 24)));
    Eq("a 0-31 30", Show(("a", 0, 15), ("b", 15, 16), ("a", 16, 31)));      // interrupción corta
    Eq("", Show(("a", 0, 15), ("b", 15, 18), ("a", 18, 33)));               // interrupción larga
    Eq("", Show([.. Enumerable.Range(0, 60).Select(i => ((string?)(i % 2 == 0 ? "a" : "b"), (long)i, (long)i + 1))])); // alternar no es enfoque
    Eq("", Show((null, 0, 60)));
    Eq(2, Report.Switches([1, 1, 2, 1])); Eq(0, Report.Switches([]));
});
Test("comparación: misma hora, y solo con periodo anterior completo", () =>
{
    using var s = new Store(Path.Combine(dir, "comp.db"));
    void Add(AppId a, DateTime at, int min) { long t = new DateTimeOffset(at).ToUnixTimeMilliseconds(); s.SetEnd(s.Open(a, "x", t), t + min * M); }
    Add(A, new(2026, 12, 14, 20, 0, 0), 5);
    Add(A, new(2026, 12, 20, 9, 0, 0), 30); Add(B, new(2026, 12, 20, 11, 50, 0), 20); Add(A, new(2026, 12, 20, 18, 0, 0), 60); Add(A, new(2026, 12, 21, 9, 0, 0), 10);
    string html = Report.Build(s, new(2026, 12, 1), new(2026, 12, 21, 12, 0, 0), new Rules()).ReplaceLineEndings("\n");
    int i = html.IndexOf("const DATA = ") + 13;
    using var doc = JsonDocument.Parse(html[i..html.IndexOf(";\n", i)]);
    var p = doc.RootElement.GetProperty("previous");
    Eq(40 * M, p[0].GetProperty("used").EnumerateObject().Sum(x => x.Value.GetInt64())); // ayer hasta las 12:00
    Eq(0L, p[1].GetProperty("used").EnumerateObject().Sum(x => x.Value.GetInt64()));
    Eq(JsonValueKind.Null, p[2].ValueKind); Eq(JsonValueKind.Null, p[3].ValueKind);
});
Test("cambiar las reglas actualiza los meses pasados", () =>
{
    string d = Path.Combine(dir, "reglas"); Directory.CreateDirectory(d); string cfg = Path.Combine(d, "config.json"), oct = Path.Combine(d, "reporte-2026-10.html");
    using var s = new Store(Path.Combine(d, "m.db")); long t = new DateTimeOffset(new DateTime(2026, 10, 5, 12, 0, 0)).ToUnixTimeMilliseconds(); s.SetEnd(s.Open(A, "x", t), t + M);
    File.WriteAllText(oct, "viejo"); File.SetLastWriteTime(oct, new(2026, 11, 2)); File.WriteAllText(cfg, "{}"); File.SetLastWriteTime(cfg, new(2026, 11, 1));
    Report.Write(s, d, new(2026, 12, 2)); Eq("viejo", File.ReadAllText(oct));
    File.SetLastWriteTime(cfg, new(2026, 11, 3)); Report.Write(s, d, new(2026, 12, 2)); Eq(false, File.ReadAllText(oct) == "viejo");
});

Test("sesión: pausa, ausencia y regreso", () =>
{
    using var s = new Store(Path.Combine(dir, "s1.db")); var x = new Session(s);
    x.Start("P", T); for (long n = T; n <= T + 10 * M; n += 15 * S) x.Tick(n);
    x.Pause(T + 10 * M); x.Back(T + 11 * M); Eq(SessionState.Paused, x.State);   // estar presente no quita una pausa manual
    x.Resume(T + 20 * M); for (long n = T + 20 * M; n <= T + 28 * M; n += 15 * S) x.Tick(n);
    x.Away(T + 25 * M); Eq(15 * M, x.Elapsed(T + 28 * M)); x.Back(T + 40 * M); x.Tick(T + 41 * M); Eq(16 * M, x.Elapsed(T + 41 * M));
    Eq(true, x.Stop(T + 41 * M)); var r = s.Sessions(0); Eq(1, r.Count); Eq(3, r[0].Parts.Count); Eq(16 * M, r[0].Parts.Sum(p => p.end - p.start)); Eq(SessionState.Ended, r[0].State);
});
Test("sesión: ausencia larga la cierra donde quedó", () =>
{
    using var s = new Store(Path.Combine(dir, "s2.db")); var x = new Session(s);
    x.Start("P", T); for (long n = T; n <= T + 5 * M; n += 15 * S) x.Tick(n);
    x.Away(T + 5 * M); x.Back(T + 70 * M); Eq(false, x.Active); Eq(5 * M, s.Sessions(0)[0].Parts.Sum(p => p.end - p.start));
});
Test("sesión: suspensión sin aviso no cuenta; menos de 1 min se descarta", () =>
{
    using var s = new Store(Path.Combine(dir, "s3.db")); var x = new Session(s);
    x.Start("", T); x.Tick(T + 60 * S); x.Tick(T + 30 * M); x.Tick(T + 30 * M + 60 * S); Eq(2 * M, x.Elapsed(T + 30 * M + 60 * S));
    x.Tick(T + 30 * M + 75 * S); x.Tick(T + 200 * M); Eq(false, x.Active); Eq(135 * S, s.Sessions(0)[0].Parts.Sum(p => p.end - p.start));
    x.Start("corta", T + 300 * M); Eq(false, x.Stop(T + 300 * M + 59 * S)); Eq(1, s.Sessions(0).Count);
});
Test("sesión: tras un cierre inesperado queda lo guardado", () =>
{
    string f = Path.Combine(dir, "s4.db"); var s = new Store(f); var x = new Session(s); x.Start("P", T); x.Tick(T + 50 * S); x.Checkpoint(T + 60 * S);
    using var o = new Store(f); o.CloseSessions(); Eq(SessionState.Ended, o.Sessions(0)[0].State); Eq(60 * S, o.Sessions(0)[0].Parts[0].end - T);
});
Test("sesión: al reabrir tras un apagón, la de menos de 1 min se descarta", () =>
{
    string f = Path.Combine(dir, "s4b.db"); var s = new Store(f); var x = new Session(s); x.Start("P", T); x.Checkpoint(T + 45 * S);
    using var o = new Store(f); long full = o.Begin("Q", T + 5 * M); o.EndPart(o.OpenPart(full, T + 5 * M), T + 7 * M); o.CloseSessions();
    Eq("Q", string.Join(",", o.Sessions(0).Select(r => r.Project))); Eq(SessionState.Ended, o.Sessions(0)[0].State);
});
Test("corte: se ofrece seguir la sesión, suma lo anterior y no cuenta el hueco", () =>
{
    string f = Path.Combine(dir, "cut1.db"); var s = new Store(f); var x = new Session(s); x.Start("P", T); for (long n = T; n <= T + 80 * M; n += 15 * S) x.Tick(n); x.Checkpoint(T + 80 * M); // se va la luz
    using var o = new Store(f); o.CloseSessions(); long at = T + 100 * M; var cut = o.Cut(at)!; Eq("P", cut.Project); Eq(null, o.Cut(T + 80 * M + 13 * 60 * M));
    var y = new Session(o); y.Continue(cut, at); Eq(80 * M, y.Elapsed(at)); Eq(null, o.Cut(at)); for (long n = at; n <= at + 20 * M; n += 15 * S) y.Tick(n); Eq(true, y.Stop(at + 20 * M));
    var r = o.Sessions(0); Eq(1, r.Count); Eq(100 * M, r[0].Parts.Sum(p => p.end - p.start)); Eq(T, r[0].Start);
    using var z = new Store(Path.Combine(dir, "cut2.db")); var w = new Session(z); w.Start("", T); w.Tick(T + M); w.Stop(T + 2 * M); z.CloseSessions(); Eq(null, z.Cut(T + 3 * M)); // la que termina el usuario no se ofrece
    z.Begin("corta", T + 5 * M); z.CloseSessions(); Eq(null, z.Cut(T + 6 * M));
});
Test("actualización: solo instala una versión nueva con la firma de Rastro", () =>
{
    using var mine = System.Security.Cryptography.ECDsa.Create(System.Security.Cryptography.ECCurve.NamedCurves.nistP256); using var other = System.Security.Cryptography.ECDsa.Create(System.Security.Cryptography.ECCurve.NamedCurves.nistP256);
    var f = new FakeReleases(); string d = Path.Combine(dir, "act"); Directory.CreateDirectory(d); Update Up(string now = "0.1.0") => new(d, f, Convert.ToBase64String(mine.ExportSubjectPublicKeyInfo()), now);
    bool Refuses() { try { Up().Check(); return false; } catch (InvalidDataException) { return true; } }
    Eq("", Up().Check()); // nada publicado
    f.Publish("0.2.0", "instalador bueno", mine); Eq("0.2.0", Up().Check()); Eq("instalador bueno", File.ReadAllText(Up().Ready()!.Value.file)); int n = f.Downloads; Eq("0.2.0", Up().Check()); Eq(n, f.Downloads); // no lo baja dos veces
    f.Offline = true; Eq("0.2.0", Up().Check()); f.Offline = false;
    File.WriteAllText(Up().Ready()!.Value.file, "instalador malo!"); Eq(null, Up().Ready()); Eq("0.2.0", Up().Check()); Eq(true, Up().Ready() != null); // cambiado en el disco
    Eq("", Up("0.2.0").Check()); Eq(false, Directory.Exists(Path.Combine(d, "actualizacion"))); // ya instalada: se limpia
    f.Publish("0.0.9", "viejo", mine); Eq("", Up().Check()); Eq(null, Up().Ready()); // no se vuelve atrás
    f.Publish("0.3.0", "de otro", other); Eq(true, Refuses()); Eq(null, Up().Ready());
    f.Publish("0.3.0", "bueno", mine); f.Installer = "malo!"u8.ToArray(); Eq(true, Refuses()); Eq(null, Up().Ready()); f.Installer = new byte[5000]; Eq(true, Refuses());
    // cada paquete, con su nota: la firma de uno no vale para otro
    foreach (var (kind, name) in ((string, string)[])[("deb", "rastro_0.4.0_amd64.deb"), ("appimage", "Rastro-x86_64.AppImage")])
    {
        Update Of(string at, string k) => new(at, f, Convert.ToBase64String(mine.ExportSubjectPublicKeyInfo()), "0.1.0", k); string l = Path.Combine(dir, "act-" + kind), root = Path.Combine(dir, "raiz-" + kind);
        f.Publish("0.4.0", "paquete", mine, kind); Eq("0.4.0", Of(l, kind).Check()); Eq(name, Path.GetFileName(Of(l, kind).Ready()!.Value.file)); Eq(true, Refuses());
        Eq("paquete", File.ReadAllText(Of(root, kind).Take(l)!.Value.file)); File.WriteAllText(Of(l, kind).Ready()!.Value.file, "malo!!!"); Eq(null, Of(root + "2", kind).Take(l)); // quien instala no se fía de lo descargado
        f.Publish("0.4.0", "exe", mine); bool refused = false; try { Of(l, kind).Check(); } catch (InvalidDataException) { refused = true; } Eq(true, refused);
    }
    Eq(true, Update.Newer("0.10.0", "0.9.0")); Eq(false, Update.Newer("", "0.1.0")); Eq(false, Update.Newer("0.1.0", "0.1.0"));
});
Test("carrera: ventaja frente a la mejor semana, al mismo momento", () =>
{
    var now = new DateTime(2026, 12, 23, 12, 0, 0); // miércoles; Ses(día, hora, horas)
    Eq(null, Race.Build([Ses(21, 9, 2)], 0, now)); Eq(null, Race.Build([Ses(15, 9, 0.5)], 0, now)); // sin semana anterior, o con muy poco
    List<SessionRow> all = [Ses(7, 9, 1), Ses(14, 9, 2), Ses(16, 11, 2), Ses(18, 9, 1), Ses(21, 9, 1.5)];
    var r = Race.Build(all, 0, now)!; Eq(new DateTime(2026, 12, 14), r.Best); Eq(5L * 60 * M, r.Total);
    Eq(-90L * M, r.Lead(now, 0)); Eq(90L * M, r.Mine(now, 0)); Eq(true, r.Current(now)); Eq(false, r.Current(now.AddDays(7))); // el fantasma llevaba 3 h
    var line = r.Line(now, 0); Eq(0L, line[0].lead); Eq(-90L * M, line[^1].lead); Eq(-30L * M, line.Single(p => p.at == 1 / 7f).lead);
    all.Add(new(99, "", Ms(now.AddHours(-2)), SessionState.Running, [(Ms(now.AddHours(-2)), Ms(now))]));
    Eq(30L * M, Race.Build(all, 99, now)!.Lead(now, 120 * M)); Eq(30L * M, Race.Build(all, 0, now)!.Lead(now, 0)); // en curso o ya guardada, lo mismo
    var cross = Ses(20, 23, 2); Eq(60L * M, Race.Build([Ses(14, 9, 2), cross], 0, now)!.Mine(now, 0)); // la que cruza al lunes se reparte
    Eq("Vas igual", Race.Say(59_000)); Eq("Vas 25 min por delante", Race.Say(25 * M)); Eq("Vas 1 h 5 min por detrás", Race.Say(-65 * M)); Eq("Vas 2 h por delante", Race.Say(120 * M));
});
Test("repetición: tramos de un día, unidos y cortados a medianoche", () =>
{
    using var s = new Store(Path.Combine(dir, "dia.db")); var day = new DateTime(2026, 12, 20); long z = Ms(day);
    s.SetEnd(s.Open(A, "x", z - 30 * M), z + 30 * M); s.SetEnd(s.Open(A, "y", z + 30 * M), z + 45 * M); s.SetEnd(s.Open(B, "x", z + 60 * M), z + 70 * M); s.SetEnd(s.Open(A, "x", z + 1430 * M), z + 1500 * M);
    Eq("[[1,0,45],[2,60,70],[1,1430,1440]]", System.Text.Encoding.UTF8.GetString(Summary.Day(s, day))); Eq("[]", System.Text.Encoding.UTF8.GetString(Summary.Day(s, day.AddDays(5))));
});
Test("commits: lectura del registro de git", () =>
{
    var c = Commits.Parse("\u001eaaa\u001f1800000000\u001fAñade el carrito\n\n12\t3\tsrc/a.js\n-\t-\tfoto.png\n30\t0\tb con\ttab.js\n\u001ebbb\u001f1800000600\u001f\n", "/r/tienda").ToList();
    Eq(2, c.Count); Eq("Añade el carrito", c[0].Subject); Eq(42, c[0].Added); Eq(3, c[0].Removed); Eq(1800000000000, c[0].At); Eq(0, c[1].Added);
});
Test("commits: cada uno va a la sesión en la que se hizo", () =>
{
    List<SessionRow> s = [new(1, "", T, SessionState.Ended, [(T, T + 10 * M), (T + 20 * M, T + 30 * M)]), new(2, "", T + 32 * M, SessionState.Ended, [(T + 32 * M, T + 40 * M)])];
    var r = Commits.BySession(s, [.. new long[] { -1, 5, 15, 31, 33, 44, 46 }.Select(m => new CommitRow("h" + m, "r", T + m * M, "", 1, 0))]);
    Eq("h5 h15 h31", string.Join(' ', r[1].Select(c => c.Hash))); Eq("h33 h44", string.Join(' ', r[2].Select(c => c.Hash)));
});
Test("cards: XP y racha de cada semana", () =>
{
    var now = new DateTime(2026, 12, 23, 23, 0, 0); Eq(0, Progress.Build([], [], now).Weeks.Count);
    var p = Progress.Build([Ses(12, 9, 1), Ses(13, 9, 1), Ses(14, 9, 1), Ses(15, 9, 0.1), Ses(16, 9, 1), Ses(21, 9, 1)], [], now); // sáb, dom | lun, mar (6 min no cuentan), mié | lun
    Eq(string.Join(" ", ["07/12:2", "14/12:3", "21/12:1"]), string.Join(" ", p.Weeks.Select(w => $"{w.day:dd'/'MM}:{w.streak}")));
    Eq(p.Xp, p.Weeks.Sum(w => w.xp)); Eq(p.WeekXp, p.Weeks[^1].xp); Eq(180, p.Weeks[0].xp);
});
Test("distracción: avisa a los 5 min en apps rojas y se quita al salir", () =>
{
    var d = new Distraction(); long t = T; bool Go(bool red, long ms, long id = 1) { bool r = false; for (long end = t + ms; t < end;) { t += 15 * S; r = d.See(id, red, t); } return r; }
    d.See(1, true, t); Eq(false, Go(true, 4 * M + 45 * S)); Eq(true, Go(true, 15 * S)); // entre dos apps rojas la cuenta sigue
    Eq(false, Go(false, 15 * S)); Eq(true, Go(true, 15 * S)); // asomarse a otra app no la borra
    Eq(false, Go(false, 2 * M)); Eq(false, Go(true, 4 * M)); // un minuto fuera, sí
    Eq(false, Go(true, 15 * S, 0)); Eq(false, Go(true, 4 * M)); Eq(true, Go(true, 2 * M)); // la pausa y el descanso empiezan de cero
    Eq(false, Go(true, 4 * M, 2)); t += 60 * M; Eq(false, d.See(2, true, t)); // otra sesión; suspendido no cuenta
});
Test("pomodoro: trabajo, descanso en pausa y descanso largo al cuarto", () =>
{
    using var s = new Store(Path.Combine(dir, "pomo1.db")); var x = new Session(s); var p = new Pomodoro(); x.Start("P", T); p.Start(x, T);
    long n = T; var log = new List<string>();
    for (; n <= T + 135 * M; n += 15 * S) if (p.Tick(x, n)) log.Add($"{(n - T) / M}{(p.Break ? "d" : "t")}{p.Round}");
    Eq("25d1,30t2,55d2,60t3,85d3,90t4,115d4,130t1", string.Join(",", log)); Eq(105 * M, x.Elapsed(T + 135 * M));
});
Test("pomodoro: la ausencia lo detiene, y se puede saltar el descanso", () =>
{
    using var s = new Store(Path.Combine(dir, "pomo2.db")); var x = new Session(s); var p = new Pomodoro(); x.Start("P", T); p.Start(x, T);
    void Run(long a, long b) { for (long n = a; n <= b; n += 15 * S) p.Tick(x, n); }
    Run(T, T + 10 * M); x.Away(T + 10 * M); Run(T + 10 * M, T + 40 * M); Eq(15 * M, p.Left(x, T + 40 * M));
    x.Back(T + 40 * M); Run(T + 40 * M, T + 55 * M); Eq(true, p.Break); Eq(SessionState.Paused, x.State);
    x.Resume(T + 56 * M); Eq(false, p.Tick(x, T + 56 * M)); Eq(false, p.Break); Eq(2, p.Round); Eq(25 * M, p.Left(x, T + 56 * M));
});
Test("pomodoro: apagarlo en el descanso sigue la sesión; terminarla lo apaga", () =>
{
    using var s = new Store(Path.Combine(dir, "pomo3.db")); var x = new Session(s); var p = new Pomodoro(); p.Start(x, T); Eq(false, p.On); x.Start("P", T); p.Start(x, T);
    for (long n = T; n <= T + 26 * M; n += 15 * S) p.Tick(x, n);
    Eq(true, p.Break); p.Stop(x, T + 27 * M); Eq(SessionState.Running, x.State); Eq(false, p.On || p.Break);
    p.Start(x, T + 27 * M); x.Stop(T + 28 * M); Eq(false, p.Tick(x, T + 28 * M)); Eq(false, p.On);
});
Test("pomodoro: tiempos elegidos, y los no válidos", () =>
{
    using var s = new Store(Path.Combine(dir, "pomo4.db")); var x = new Session(s); var p = new Pomodoro(); p.Use("50,10,30"); x.Start("P", T); p.Start(x, T); Eq(50 * M, p.Left(x, T));
    var log = new List<string>(); for (long n = T; n <= T + 270 * M; n += 15 * S) if (p.Tick(x, n)) log.Add($"{(n - T) / M}");
    Eq("50,60,110,120,170,180,230,260", string.Join(",", log));
    p.Use("25,5,15"); Eq(15 * M, p.Left(x, T + 270 * M)); // vale para el bloque en curso
    foreach (string? bad in new[] { null, "", "50", "0,5,15", "25,5,61", "181,5,15", "a,b,c", "25,5,15,1" }) Eq(null, Pomodoro.Times(bad)); p.Use("roto"); Eq(25 * M, p.Focus);
});
Test("pomodoro: qué dice al cambiar de fase, y cómo suena", () =>
{
    using var s = new Store(Path.Combine(dir, "pomo6.db")); var x = new Session(s); var p = new Pomodoro(); x.Start("P", T); p.Start(x, T); var said = new List<string>();
    for (long n = T; n <= T + 116 * M; n += 15 * S) if (p.Tick(x, n)) { var (title, text) = p.Notice(n); said.Add(title + "|" + text); }
    string At(int m) => DateTimeOffset.FromUnixTimeMilliseconds(T + m * M).LocalDateTime.ToString("H:mm");
    Eq($"Hora de descansar|Completaste el bloque 1 de 4. Descansa 5 min, hasta las {At(30)}.", said[0]); Eq("Terminó el descanso|Empieza el bloque 2 de 4: 25 min.", said[1]);
    Eq($"Hora del descanso largo|Completaste el bloque 4 de 4. Descansa 15 min, hasta las {At(130)}.", said[^1]);
    foreach (bool rest in new[] { true, false })
    {
        var w = Chime.Wav(rest); Eq(w.Length - 8, BitConverter.ToInt32(w, 4)); Eq(w.Length - 44, BitConverter.ToInt32(w, 40)); int Peak(int from, int to) => Enumerable.Range(from, to - from).Max(i => Math.Abs((int)BitConverter.ToInt16(w, 44 + i * 2)));
        int all = (w.Length - 44) / 2; Eq(true, Peak(0, all) is > 19_000 and < 20_000); Eq(true, Peak(all - 20, all) < 50); Eq(0, Peak(0, 26_000)); // se oye, no satura y no acaba en seco
    }
    Eq(false, Chime.Wav(true).AsSpan().SequenceEqual(Chime.Wav(false)));
});
Test("sonido: niveles parecidos, sin saturar, y se apaga", () =>
{
    var pcm = new short[Synth.Rate * 2]; var levels = new List<double>(); var watch = System.Diagnostics.Stopwatch.StartNew(); int seconds = 0;
    double Level(Synth y, int s) { double sum = 0; int peak = 0; for (int i = 0; i < s; i++, seconds++) { y.Render(pcm); foreach (short v in pcm) { sum += (double)v * v; peak = Math.Max(peak, Math.Abs((int)v)); } } if (peak > 31_500) throw new Exception("satura: " + peak); return 20 * Math.Log10(Math.Sqrt(sum / (s * pcm.Length)) / 32_768 + 1e-9); }
    for (int scene = 0; scene < 3; scene++)
        foreach (int minutes in new[] { 0, 60 })
        {
            var y = new Synth(7) { Scene = scene, Minutes = minutes, Volume = 100, Playing = true }; Level(y, 3); double loud = Level(y, 12); levels.Add(loud);
            if (loud is < -32 or > -14) throw new Exception($"ambiente {scene} a los {minutes} min: {loud:0.0} dB");
            Eq(true, y.Notes.Select(n => n.layer).Distinct().Count() == (minutes == 0 ? scene == 1 ? 1 : 0 : scene == 1 ? 4 : 3));
            y.Playing = false; Level(y, 6); Eq(true, y.Silent); Eq(true, Level(y, 1) < -80);
        }
    Console.WriteLine($"      niveles: {string.Join(", ", levels.Select(v => $"{v:0.0}"))} dB; {watch.ElapsedMilliseconds * 100.0 / (seconds * 1000):0.00}% de un núcleo");
});
Test("sonido: las capas entran a los 10, 25 y 50 min, y de lejos pierde agudos", () =>
{
    Eq("1 0 0 0", string.Join(' ', Enumerable.Range(0, 4).Select(l => Synth.Amount(l, 10)))); Eq("1 1 0 0", string.Join(' ', Enumerable.Range(0, 4).Select(l => Synth.Amount(l, 24)))); Eq("1 1 1 1", string.Join(' ', Enumerable.Range(0, 4).Select(l => Synth.Amount(l, 53))));
    double Bright(bool far) { var y = new Synth(3) { Scene = 0, Volume = 100, Far = far, Playing = true }; var b = new short[Synth.Rate * 2]; for (int i = 0; i < 4; i++) y.Render(b); double d = 0, e = 0; for (int i = 2; i < b.Length; i += 2) { d += Math.Abs(b[i] - b[i - 2]); e += Math.Abs((int)b[i]); } return d / e; }
    Eq(true, Bright(true) < Bright(false) / 4);
});
Test("pomodoro: la ventana recibe los tiempos y lo que falta", () =>
{
    using var s = new Store(Path.Combine(dir, "pomo5.db")); var now = new DateTime(2026, 12, 21, 12, 0, 0); long n = new DateTimeOffset(now).ToUnixTimeMilliseconds();
    JsonElement Get() { using var doc = JsonDocument.Parse(Summary.Build(s, now)); return doc.RootElement.GetProperty("pomodoro").Clone(); }
    Eq("[25,5,15]", Get().GetProperty("times").GetRawText()); Eq(false, Get().GetProperty("on").GetBoolean());
    s.Set("pomodoro", "50,10,30"); s.Set("pomodoro_on", "1"); s.Set("pomodoro_now", $"0,2,1,{50 * M},{40 * M},{n - 5 * M}"); Eq("[50,10,30]", Get().GetProperty("times").GetRawText()); Eq(false, Get().TryGetProperty("now", out _)); // sin sesión no hay fase
    s.OpenPart(s.Begin("P", n - 20 * M), n - 20 * M); s.EndPart(1, n); var live = Get().GetProperty("now"); Eq(35 * M, live.GetProperty("left").GetInt64()); Eq(2, live.GetProperty("round").GetInt32());
    s.Set("pomodoro_now", $"0,2,0,{50 * M},{40 * M},{n - 5 * M}"); Eq(40 * M, Get().GetProperty("now").GetProperty("left").GetInt64()); // en pausa no avanza
});
Test("sesión pasada: cambiar su proyecto no toca las demás", () =>
{
    using var s = new Store(Path.Combine(dir, "s5.db")); long a = s.Begin("P", T), b = s.Begin("P", T + 5 * M); s.OpenPart(a, T); s.OpenPart(b, T + 5 * M);
    s.SetProject(a, "Q"); Eq("Q,P", string.Join(",", s.Sessions(0).Select(r => r.Project)));
});
Test("resumen de la ventana: días, medianoche y parte abierta", () =>
{
    using var s = new Store(Path.Combine(dir, "s6.db")); var now = new DateTime(2026, 12, 21, 12, 0, 0); long n = new DateTimeOffset(now).ToUnixTimeMilliseconds();
    s.SetEnd(s.Open(A, "x", n - 13 * 60 * M), n - 11 * 60 * M); long id = s.Begin("<b>", n - 10 * M); s.OpenPart(id, n - 10 * M);
    using var doc = JsonDocument.Parse(Summary.Build(s, now)); var d = doc.RootElement.GetProperty("days");
    Eq(60 * M, d.GetProperty("2026-12-20").EnumerateObject().First().Value.GetInt64()); Eq(60 * M, d.GetProperty("2026-12-21").EnumerateObject().First().Value.GetInt64());
    var p = doc.RootElement.GetProperty("sessions")[0].GetProperty("parts")[0]; Eq(10 * M, p[1].GetInt64() - p[0].GetInt64()); Eq(40, doc.RootElement.GetProperty("goal").GetInt32());
});

Test("proyectos: crear, renombrar, quitar y recuperar", () =>
{
    using var s = new Store(Path.Combine(dir, "p1.db")); string All() => string.Join(",", s.Projects().Select(p => p.name)); string Used() => string.Join(",", s.Sessions(0).Select(x => x.Project));
    void Use(string p, long at) => s.EndPart(s.OpenPart(s.Begin(p, at), at), at + M);
    Eq(("Ágil", true), s.AddProject("Ágil", T)); Eq(("Ágil", false), s.AddProject("ÁGIL", T)); s.AddProject("B", T + 1); Use("Ágil", T); Use("B", T + M); Use("", T + 2 * M);
    Eq(null, s.RenameProject(1, "b")); Eq(null, s.RenameProject(99, "X")); Eq("Ágil", s.RenameProject(1, "ágil")); Eq("ágil", s.RenameProject(1, "Nuevo")); Eq("Nuevo,B", All()); Eq("Nuevo,B,", Used());
    s.RemoveProject(2); Eq("Nuevo", All()); Eq("Nuevo,B,", Used());                  // sus horas se conservan
    Eq(null, s.RenameProject(1, "B"));                                                 // no mezcla horas con uno quitado
    Eq(("B", true), s.AddProject("b", T)); Eq("Nuevo,B", All());
    for (int i = 0; i < 9; i++) s.AddProject("p" + i, T - 1000 + i); Use("p0", T + 9 * M);
    Eq("Nuevo,B,p0,p8", string.Join(",", s.RecentProjects(4)));
});
Test("tokens: Codex, y solo los que se usaron", () =>
{
    string r = Path.Combine(dir, "ia"), cx = Path.Combine(r, "codex"), day = Path.Combine(cx, "sessions", "2026", "12", "21"); Directory.CreateDirectory(day);
    string J(object o) => JsonSerializer.Serialize(o) + "\n"; const string At = "2026-12-21T16:00:00.000Z"; int total = 0;
    string Turn(string model) => J(new { timestamp = At, type = "turn_context", payload = new { model, cwd = Local(@"C:\x\app") } });
    string Use(int input, int cached, int output) => J(new { timestamp = At, type = "event_msg", payload = new { type = "token_count", info = new { total_token_usage = new { total_tokens = total += input + output }, last_token_usage = new { input_tokens = input, cached_input_tokens = cached, output_tokens = output } } } });
    using var s = new Store(Path.Combine(dir, "ia1.db")); string Show() { AgentUsage.Update(s, cx); return string.Join("|", s.Tokens(0).Select(t => $"{t.Tool} {t.Model} {t.Folder} {t.Fresh} {t.Output} {t.Cached}")); }
    Eq("", Show()); string f = Path.Combine(day, "rollout-a.jsonl"), one = Use(100, 80, 5);
    File.WriteAllText(f, Turn("gpt") + one + one + J(new { timestamp = At, type = "event_msg", payload = new { type = "token_count", info = (object?)null } })); Eq("Codex gpt app 20 5 80", Show()); // el aviso repetido cuenta una vez
    File.AppendAllText(f, Use(10, 0, 1)); Eq("Codex gpt app 30 6 80", Show()); // sigue con el modelo que ya sabía
    File.WriteAllText(Path.Combine(day, "rollout-b.jsonl"), Turn("gpt") + one); Eq("Codex gpt app 30 6 80", Show()); // sesión copiada
    using var d = JsonDocument.Parse(Summary.Build(s, new DateTime(2026, 12, 22, 12, 0, 0))); var ai = d.RootElement.GetProperty("ai"); Eq("codex", string.Join(",", ai.EnumerateObject().Select(p => p.Name))); Eq("0,0,0,0,0,36,0", string.Join(",", ai.GetProperty("codex").EnumerateArray())); // sin Claude: no aparece
    Eq(0, d.RootElement.GetProperty("tokens").GetInt32()); Eq(0, d.RootElement.GetProperty("claude").EnumerateObject().Count()); using var later = JsonDocument.Parse(Summary.Build(s, new DateTime(2026, 12, 29, 12, 0, 0))); Eq(0, later.RootElement.GetProperty("ai").EnumerateObject().Count());
});
Test("límites: lo último de Codex y de Claude Code", () =>
{
    string r = Path.Combine(dir, "lim"), cx = Path.Combine(r, "codex"), day = Path.Combine(cx, "sessions", "2026"), cl = Path.Combine(r, "uso.json"); string Show() => AgentUsage.Limits(cx, cl);
    Eq("{}", Show()); Directory.CreateDirectory(day); Eq("{}", Show());
    string Use(string at, double five, double week, string id = "codex") => JsonSerializer.Serialize(new { timestamp = $"2026-12-21T{at}:00.000Z", type = "event_msg", payload = new { type = "token_count", rate_limits = new { limit_id = id, primary = new { used_percent = five, window_minutes = 300, resets_at = 1000 }, secondary = new { used_percent = week, window_minutes = 10080, resets_at = 2000 } } } }) + "\n";
    File.WriteAllText(Path.Combine(day, "a.jsonl"), Use("10:00", 5, 6) + Use("16:00", 23.5, 43) + Use("17:00", 99, 99, "otro") + "{\"payload\":{\"rate_limits\":null}}\n{\"rate_limits\":{cortada"); Eq("{\"codex\":[[23.5,1000000],[43,2000000]]}", Show());
    File.WriteAllText(Path.Combine(day, "b.jsonl"), Use("12:00", 1, 1)); Eq("{\"codex\":[[23.5,1000000],[43,2000000]]}", Show()); // manda la hora del aviso, no la del archivo
    File.WriteAllText(cl, "{\"sevenDay\":35,\"sevenDayResets\":3000}"); Eq("{\"claude\":[null,[35,3000]],\"codex\":[[23.5,1000000],[43,2000000]]}", Show());
    File.WriteAllText(cl, "{roto"); Eq("{\"codex\":[[23.5,1000000],[43,2000000]]}", Show());
    using var s = new Store(Path.Combine(dir, "lim.db")); using var none = JsonDocument.Parse(Summary.Build(s, DateTime.Now)); Eq("{}", none.RootElement.GetProperty("limits").GetRawText()); s.Set("limits", Show()); using var some = JsonDocument.Parse(Summary.Build(s, DateTime.Now)); Eq(43, some.RootElement.GetProperty("limits").GetProperty("codex")[1][0].GetInt32());
});
Test("tokens: sin duplicados, por partes y solo líneas completas", () =>
{
    string root = Path.Combine(dir, "claude"), d = Path.Combine(root, OperatingSystem.IsWindows() ? "C--x-Mi-App" : "-x-Mi-App"), f = Path.Combine(d, "a.jsonl"); Directory.CreateDirectory(Path.Combine(d, "sub"));
    string Line(string id, int input, int output, string model = "claude-x", string extra = "") => JsonSerializer.Serialize(new { type = "assistant", cwd = Local(@"C:\x\Mi App\src"), timestamp = "2026-12-21T16:00:00.000Z", message = new { id, model, content = extra, usage = new { input_tokens = input, output_tokens = output, cache_creation_input_tokens = 100, cache_read_input_tokens = 1000 } } }) + "\n";
    using var s = new Store(Path.Combine(dir, "k1.db")); string Show() { ClaudeUsage.Update(s, root); return string.Join("|", s.Tokens(0).Select(t => $"{t.Day} {t.Model} {t.Folder} {t.Fresh} {t.Output} {t.Cached}")); }
    Eq("", Show());
    string half = Line("m2", 5, 7);
    File.WriteAllText(f, Line("m1", 1, 2) + Line("m1", 1, 9) + Line("s", 50, 50, "<synthetic>") + "{roto \"usage\":{ \"type\":\"assistant\"\n" + JsonSerializer.Serialize(new { type = "user", text = Line("no", 9, 9) }) + "\n" + half[..40]);
    Eq("20261221 claude-x Mi App 101 9 1000", Show());
    File.AppendAllText(f, half[40..]); Eq("20261221 claude-x Mi App 206 16 2000", Show());
    File.WriteAllText(Path.Combine(d, "sub", "b.jsonl"), Line("m1", 1, 9) + Line("m3", 0, 1, extra: new string('x', 600_000))); // sesión continuada y línea más larga que el búfer
    Eq("20261221 claude-x Mi App 306 17 3000", Show()); Eq("20261221 claude-x Mi App 306 17 3000", Show());
    File.WriteAllText(f, Line("m4", 0, 1)); Eq("20261221 claude-x Mi App 406 18 4000", Show());     // archivo reescrito: lo anterior se conserva
    File.Delete(f); Eq("20261221 claude-x Mi App 406 18 4000", Show());
    Eq("otra", ClaudeUsage.Folder("", "C--x-otra")); Eq("claude-mem", ClaudeUsage.Folder("", "C--Users-Y--claude-mem-observer-sessions"));
});
Test("tareas: completar, reabrir y borrar", () =>
{
    using var s = new Store(Path.Combine(dir, "t1.db")); string Show(long id, long since = long.MaxValue) => string.Join(",", s.Tasks(id, since).Select(t => t.Text + (t.Done != 0 ? "*" : "")));
    s.AddTask("a"); s.AddTask("b"); s.AddTask("c"); long id = s.Begin("P", T);
    s.FinishTask(1, T, id); s.FinishTask(2, T, 0); Eq("a*,c", Show(id)); Eq("c", Show(0)); Eq("a*,b*,c", Show(0, T)); Eq("c", Show(0, T + 1));
    s.DeleteTask(1); Eq(2, s.TasksDone().Count);           // una completada no se borra
    s.Discard(id); Eq("c", Show(id)); Eq(2, s.TasksDone().Count); // otra sesión puede recibir el mismo número
    s.ReopenTask(1); s.DeleteTask(3); Eq("a", Show(0));
});
long At(int d, double h) => new DateTimeOffset(new DateTime(2026, 12, d).AddHours(h)).ToUnixTimeMilliseconds();
long Ms(DateTime d) => new DateTimeOffset(d).ToUnixTimeMilliseconds();
SessionRow Ses(int d, double from, double hours, string project = "") => new(0, project, At(d, from), SessionState.Ended, [(At(d, from), At(d, from + hours))]);
Test("progreso: XP, extra por sesión larga y niveles", () =>
{
    Eq("0,100,300,600,1000", string.Join(",", Enumerable.Range(1, 5).Select(Progress.Floor)));
    var now = new DateTime(2026, 12, 21, 23, 0, 0); var p = Progress.Build([], [], now); Eq(1, p.Level); Eq(0, p.Xp); Eq(3, p.Challenges.Count); Eq(true, p.Badges.All(b => b.Day == null));
    p = Progress.Build([Ses(21, 9, 1)], [], now); Eq(60 + 30, p.Xp); Eq(1, p.Level);        // hitos de 25 y 50 min
    p = Progress.Build([Ses(21, 9, 1), Ses(21, 11, 1.5)], [], now); Eq(90 + 108 + 60, p.Xp); Eq(2, p.Level); Eq(258, p.WeekXp); Eq(2.5, p.Recent);
    p = Progress.Build([Ses(14, 9, 1), Ses(15, 9, 2)], [], now); Eq(90 + 244, p.Xp); Eq(0, p.WeekXp); Eq(2.0, p.Recent); // hace 7 días ya no cuenta para la liga
});
Test("progreso: retos de la semana y su premio", () =>
{
    foreach (int monday in new[] { 7, 14, 21 }) // los tres turnos: todo cumplido da 300 XP y el logro
    {
        SessionRow[] s = [.. Enumerable.Range(monday, 5).Select(d => Ses(d, 8, 2))]; var tasks = Enumerable.Range(0, 10).Select(i => At(monday, 9) + i);
        var p = Progress.Build(s, tasks, new(2026, 12, monday + 4, 23, 0, 0)); Eq(3, p.Challenges.Count(c => c.Done)); Eq(5 * (144 + 100) + 300, p.Xp); Eq(new DateTime(2026, 12, monday), p.Badges.Single(b => b.Name == "Pleno").Day);
    }
    Eq(false, Progress.Build([Ses(21, 8, 2)], [], new(2026, 12, 21, 23, 0, 0)).Challenges.All(c => c.Done));
});
Test("progreso: racha, medianoche y fecha de los logros", () =>
{
    var now = new DateTime(2026, 12, 21, 23, 0, 0); Badge Get(string n, params SessionRow[] s) => Progress.Build(s, [], now).Badges.Single(b => b.Name == n);
    Eq(new DateTime(2026, 12, 10), Get("Arranque", Ses(8, 9, 1), Ses(9, 9, 1), Ses(10, 9, 1), Ses(11, 9, 1)).Day);
    var broken = Get("Arranque", Ses(8, 9, 1), Ses(9, 9, 1), Ses(11, 9, 1)); Eq(null, broken.Day); Eq(2.0, broken.Value);
    Eq(null, Get("Arranque", Ses(8, 9, 1), Ses(9, 9, .1), Ses(10, 9, 1)).Day);        // 6 min no mantienen la racha
    Eq(2.0, Get("Arranque", Ses(8, 23, 2)).Value);                                    // cruza la medianoche: cuenta en los dos días
    Eq(4.0, Get("Gran día", Ses(8, 20, 8)).Value);
    Eq(5.0, Get("Especialista", Ses(8, 9, 2, "P"), Ses(9, 9, 3, "P"), Ses(9, 13, 4, "Q"), Ses(10, 9, 9)).Value); // sin proyecto no cuenta
});
Test("progreso: totales del perfil", () =>
{
    var now = new DateTime(2026, 12, 21, 23, 0, 0); var p = Progress.Build([], [], now); Eq((0, 0d, 0d, 0), (p.Sessions, p.Total, p.Longest, p.BestStreak));
    p = Progress.Build([Ses(14, 9, 1), Ses(15, 9, 2), Ses(16, 9, 1), Ses(18, 9, 1), Ses(19, 9, 0.1)], [], now); Eq((5, 306d, 120d, 3), (p.Sessions, Math.Round(p.Total), p.Longest, p.BestStreak)); // el 17 corta la racha y 6 min no cuentan
});
Test("resumen de la ventana: tareas y progreso", () =>
{
    using var s = new Store(Path.Combine(dir, "t2.db")); var now = new DateTime(2026, 12, 21, 12, 0, 0); long n = new DateTimeOffset(now).ToUnixTimeMilliseconds();
    long id = s.Begin("P", n - 70 * M); s.OpenPart(id, n - 70 * M); s.AddTask("<b>"); s.AddTask("vieja"); s.FinishTask(1, n, id); s.FinishTask(2, n - 30L * 24 * 60 * M, 0);
    using var doc = JsonDocument.Parse(Summary.Build(s, now)); var r = doc.RootElement;
    Eq(2, r.GetProperty("tasks").GetArrayLength()); Eq("<b>", r.GetProperty("tasks")[0].GetProperty("text").GetString()); Eq(1, r.GetProperty("sessions")[0].GetProperty("tasks").GetInt32()); Eq(70 + 30, r.GetProperty("progress").GetProperty("xp").GetInt32());
});
Test("tareas y metas por proyecto", () =>
{
    using var s = new Store(Path.Combine(dir, "g1.db")); s.AddProject("P", T); s.AddTask("a", "P"); s.AddTask("b"); string Show() => string.Join(",", s.Tasks(0).Select(t => t.Text + ":" + t.Project));
    Eq("a:P,b:", Show()); s.SetTaskProject(2, "P"); Eq("P", s.RenameProject(1, "Q")); Eq("a:Q,b:Q", Show());
    Eq(0, s.Goals()[1]); s.SetGoal(1, 8); Eq(8, s.Goals()[1]); s.RemoveProject(1); Eq("a:Q,b:Q", Show()); Eq(("Q", true), s.AddProject("q", T)); // las tareas también conservan el nombre
});
Test("feed: publicaciones, comentarios y sesiones", () =>
{
    using var s = new Store(Path.Combine(dir, "n1.db")); long a = s.AddPost(T, "hola"), b = s.SessionPost(7, T + 1); Eq(b, s.SessionPost(7, T + 9));
    s.AddPost(T + 2, "c", parent: a); s.SetPostText(b, "x"); s.SetPostImage(b, "f"); s.SetPostLiked(b, true); s.SetPostHidden(a, true);
    Eq(new PostRow(b, 7, 0, T + 1, "x", "f", true, false), s.Post(b)); Eq(true, s.Post(a)!.Hidden); s.DeletePost(a); Eq("x", string.Join(",", s.Posts().Select(p => p.Text))); // se lleva sus comentarios
});
Test("feed: apps y XP de cada sesión", () =>
{
    using var s = new Store(Path.Combine(dir, "n2.db")); var now = new DateTime(2026, 12, 21, 12, 0, 0); long n = new DateTimeOffset(now).ToUnixTimeMilliseconds(), t = n - 100 * M; void Seg(AppId a, long f, long e) => s.SetEnd(s.Open(a, "x", t + f * M), t + e * M);
    Seg(A, 0, 10); Seg(B, 10, 40); Seg(A, 40, 50); long id = s.Begin("P", t + 5 * M); s.EndPart(s.OpenPart(id, t + 5 * M), t + 12 * M); s.EndPart(s.OpenPart(id, t + 35 * M), t + 60 * M); s.SetState(id, SessionState.Ended);
    long two = s.Begin("Q", t + 70 * M); s.EndPart(s.OpenPart(two, t + 70 * M), t + 80 * M); s.SetState(two, SessionState.Ended);
    using var doc = JsonDocument.Parse(Summary.Build(s, now)); var r = doc.RootElement.GetProperty("sessions");
    Eq("1,2", string.Join(",", r[0].GetProperty("apps").EnumerateArray().Select(x => x.GetInt64()))); Eq(32 + 10, r[0].GetProperty("xp").GetInt32()); Eq(0, r[1].GetProperty("apps").GetArrayLength()); // A: 15 min, B: 7
});
Test("tipo de app: por defecto y elegido; una base anterior se actualiza", () =>
{
    string f = Path.Combine(dir, "a1.db"); using (var s = new Store(f)) { long d = s.IdOf(new("steam", "Steam")), x = s.IdOf(new("x", "X")); Eq(AppKind.Distraction, s.Kinds()[d]); Eq(AppKind.Neutral, s.Kinds()[x]); s.SetKind(d, AppKind.Neutral); s.SetKind(x, AppKind.Focus); }
    using (var s = new Store(f)) { Eq("Neutral,Focus", string.Join(",", s.Kinds().Values)); s.IdOf(new("steam", "Steam 2")); Eq(AppKind.Neutral, s.Kinds()[1]); Eq(AppKind.Neutral, Kind.Default("discord")); Eq(AppKind.Neutral, Kind.Default("telegram")); }
});

// --- Nube: dos PC contra un Supabase en memoria ---

var fakes = new List<(Cloud c, FakeCloud f)>(); FakeCloud Fake(Cloud c) => fakes.Single(x => x.c == c).f;
(Cloud cloud, Store s, string folder) Pc(FakeCloud f, string name)
{
    string d = Path.Combine(dir, name); Directory.CreateDirectory(Path.Combine(d, "fotos"));
    var c = new Cloud(d, e => throw new Exception("registrado", e), f); fakes.Add((c, f));
    return (c, new Store(Path.Combine(d, "rastro.db")), d);
}
void Login(Cloud c, string answer = "code=123456") => c.SignIn(Fake(c).Browser(answer), default, 20);
void Enter(params Cloud[] all) { foreach (var c in all) { Login(c); c.Sync(); } }
int Fails(Action a) { try { a(); return 0; } catch (CloudException e) { return e.Code; } }
long Finished(Store s, string project, long start) { long id = s.Begin(project, start); s.EndPart(s.OpenPart(id, start), start + 10 * M); s.EndPart(s.OpenPart(id, start + 20 * M), start + 30 * M); s.SetState(id, SessionState.Ended); return id; }
string Photo(string d, char c) { string n = new(c, 32); File.WriteAllBytes(Path.Combine(d, "fotos", n + ".jpg"), [0xFF, 0xD8, (byte)c, 0]); return n; }
bool Has(string d, string n) => File.Exists(Path.Combine(d, "fotos", n + ".jpg"));
string Sent(FakeCloud f) => string.Join("", f.Tables.Values.SelectMany(t => t.Values).Select(r => r.ToJsonString()));
string View(Store s) => string.Join(";", s.Sessions(0).Select(x => $"{x.Project}{x.Start - T}[{string.Join(",", x.Parts.Select(p => p.end - p.start))}]"))
    + "|" + string.Join(";", s.Tasks(0, 0).Select(t => $"{t.Text}:{t.Project}:{t.Done}").Order())
    + "|" + string.Join(";", s.Projects().Select(p => $"{p.name}:{s.Goals()[p.id]}").Order())
    + "|" + string.Join(";", s.Posts().Where(p => p.Parent == 0).Select(p => $"{p.Text}:{(p.Session == 0 ? "" : s.Sessions(0).Single(x => x.Id == p.Session).Project)}:{string.Join("+", p.Photos)}:{p.Liked}({string.Join(",", s.Posts().Where(c => c.Parent == p.Id).Select(c => c.Text))})").Order())
    + "|" + s.Get("bio") + s.Get("goal") + string.Join(";", s.MoneyRows().Select(m => $"{m.Day}:{m.Cents}:{m.Source}:{m.Note}").Order())
    + string.Join(";", s.HabitRows().Select(h => $"{h with { Id = 0 }}:{string.Join(",", (s.HabitMarks().GetValueOrDefault(h.Id) ?? []).OrderBy(d => d.Key))}").Order())
    + string.Join(";", s.AimRows().Select(a => $"{a with { Id = 0 }}:{string.Join(",", s.AimSteps().Where(x => x.Aim == a.Id).Select(x => $"{x with { Id = 0, Aim = 0, Habit = 0 }}{s.HabitRows().Find(h => h.Id == x.Habit)?.Name}"))}").Order());

Test("ganancias: montos, orígenes y lo que se rechaza", () =>
{
    foreach (var (text, cents) in new[] { ("150", 15000L), ("1,250.50", 125050), ("12,5", 1250), ("$ 7", 700), ("1,250", 125000), ("0.005", 1), (".5", 50), ("0", 0), ("-5", 0), ("+5", 0), ("abc", 0), ("", 0), ("1e9", 0), ("999999999999999", 0) }) Eq(cents, Money.Cents(text));
    Eq("+$1,250.50", Money.Say(125050)); Eq("−$40", Money.Say(-4000)); Eq("$0", Money.Say(0));
    int today = Money.Today; foreach (string bad in new[] { "", "20261221|100|X", "20261340|100|X|", "20261221|0|X|", "20261221|1.5|X|", "20261221|100|  |", "20261221|99999999999999|X|", "29990101|100|X|", new string('1', 400) }) Eq(null, Money.Read(bad));
    Eq(new MoneyRow(0, 20261221, -4050, "Mi cripto", "vendí | todo"), Money.Read("20261221|-4050|  Mi   cripto |vendí | todo ")); Eq(24, Money.Read($"{today}|1|{new string('x', 60)}|")!.Source.Length);
    using var s = new Store(Path.Combine(dir, "money.db")); s.AddMoney(new(0, 20261221, 500, "Cripto", ""), 1); long b = s.AddMoney(new(0, 20261221, -200, "Polymarket", "Fed"), 2); s.AddMoney(new(0, 20261222, 100, "cripto", ""), 3);
    Eq(300L, s.MoneyOn(20261221)); Eq(0L, s.MoneyOn(20261220)); Eq("Cripto,Polymarket", string.Join(",", s.MoneySources())); s.DeleteMoney(b); Eq(500L, s.MoneyOn(20261221)); Eq(2, s.MoneyRows().Count);
    using var doc = JsonDocument.Parse(Summary.Build(s, DateTime.Now)); Eq("""[[1,20261221,500,"Cripto",""],[3,20261222,100,"Cripto",""]]""", doc.RootElement.GetProperty("money").GetRawText());
});
Test("nube: las ganancias van y vuelven, y borrarlas no deja rastro", () =>
{
    var f = new FakeCloud(); var (c1, a, _) = Pc(f, "m1"); var (c2, b, _) = Pc(f, "m2"); a.AddMoney(new(0, 20261221, 12850, "Cripto", "nota ñ"), T); b.AddMoney(new(0, 20261220, -3500, "Polymarket", ""), T + 1);
    Enter(c1, c2); c1.Sync(); Eq(View(a), View(b)); Eq(2, a.MoneyRows().Count); int before = f.Log.Count(l => l.StartsWith("POST rest")); c1.Sync(); c2.Sync(); Eq(before, f.Log.Count(l => l.StartsWith("POST rest")));
    b.DeleteMoney(b.MoneyRows().Single(m => m.Source == "Cripto").Id); c2.Sync(); c1.Sync(); Eq(View(a), View(b)); Eq(-3500L, a.MoneyRows().Single().Cents); Eq(false, Sent(f).Contains("nota")); a.Dispose(); b.Dispose();
});

var thursday = new DateTime(2026, 12, 31, 12, 0, 0); // la semana empieza el lunes 28
long Utc(DateTime d) => new DateTimeOffset(d).ToUnixTimeMilliseconds();
Habits Hab(int times, int days, string marks, DateTime? made = null, int minutes = 0, List<SessionRow>? ses = null, DateTime? now = null) => Habits.Build(new(1, "h", times, days, minutes > 0 ? "P" : "", minutes, Utc(made ?? new(2026, 12, 1, 9, 0, 0))),
    marks.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(int.Parse).Select(d => d > 100 ? 20261100 + d - 100 : 20261200 + d).ToDictionary(d => d, _ => 0), Habits.Time(ses ?? []), now ?? thursday);
Test("hábitos: seguidos en días fijos, sin que hoy ni los descansos los corten", () =>
{
    Eq(3, Hab(0, 127, "28 29 30").Run); Eq(4, Hab(0, 127, "28 29 30 31").Run); Eq(2, Hab(0, 127, "27 29 30").Run); Eq(0, Hab(0, 127, "28 29").Run);
    var g = Hab(0, 1 | 4 | 16, "21 23 25 28 30"); Eq(5, g.Run); Eq(false, g.Due); Eq(false, g.Must); Eq(5, Hab(0, 1 | 4 | 16, "21 23 25 27 28 30").Run); // lunes, miércoles y viernes; uno de más no suma
    Eq(HabitState.Missed, Hab(0, 127, "30").States[^3]); Eq(HabitState.Rest, Hab(0, 127, "30").States[^1]); Eq(HabitState.Rest, g.States[^3]); Eq(true, Hab(0, 127, "").Must); Eq(false, Hab(0, 127, "31").Must); Eq(true, Hab(0, 127, "31").Due);
    var fresh = Hab(0, 127, "", thursday); Eq(0, fresh.States.Count(s => s == HabitState.Missed)); Eq(1, Hab(0, 127, "29", thursday).States.Count(s => s == HabitState.Missed)); Eq(32, fresh.Levels.Length);
    var w = Hab(0, 127, "28 30").Levels; Eq(true, w[^4] > w[^5] && w[^3] < w[^4] && w[^2] > w[^3] && w[^1] == w[^2]);
});
Test("hábitos: veces por semana, de lunes a domingo", () =>
{
    Eq(2, Hab(3, 0, "14 16 18 21 23 27 29").Run); Eq(3, Hab(3, 0, "14 16 18 21 23 27 28 29 30").Run); Eq(0, Hab(3, 0, "14 16 18 21 23").Run); Eq(1, Hab(3, 0, "29").Week);
    Eq(true, Hab(3, 0, "29").Due); Eq(false, Hab(3, 0, "28 29 30").Due); Eq(false, Hab(3, 0, "29").Must); Eq(true, Hab(4, 0, "").Must); Eq(true, Hab(1, 0, "", now: new(2027, 1, 3, 9, 0, 0)).Must); Eq(false, Hab(1, 0, "", new(2027, 1, 3), now: new(2027, 1, 3, 9, 0, 0)).Must); // creado hoy, domingo
    Eq(0, Hab(3, 0, "").States.Count(s => s == HabitState.Missed)); var w = Hab(3, 0, "14 16 18 21").Levels; Eq(true, w[^5] < w[^6]); Eq(true, w[^12] == w[^13]); // baja el domingo 27, no el 20
    var made = Hab(3, 0, "", new(2026, 12, 24)).Levels; Eq(made[0], made[^1]); // la semana en que se creó no cuenta
    Eq(1, Hab(1, 0, "28", now: new(2027, 1, 1, 9, 0, 0)).Run); Eq(1, Hab(1, 0, "28", now: new(2027, 1, 4, 9, 0, 0)).Run); // cambia el año y la semana
});
Test("hábitos: se cumplen con las sesiones del proyecto, también al pasar la medianoche", () =>
{
    SessionRow P(DateTime a, int min, string project = "P") => new(1, project, Utc(a), SessionState.Ended, [(Utc(a), Utc(a) + min * M)]);
    var v = Hab(0, 127, "28", minutes: 30, ses: [P(new(2026, 12, 29, 23, 40, 0), 60), P(new(2026, 12, 29, 9, 0, 0), 10), P(new(2026, 12, 31, 8, 0, 0), 18), P(new(2026, 12, 31, 9, 0, 0), 50, "Otro")]);
    Eq("Done,Auto,Auto,Rest", string.Join(",", v.States[^4..])); Eq(18, v.Today); Eq(3, v.Run); Eq(true, v.Must);
    Eq(HabitState.Rest, Hab(0, 127, "", thursday, 30, [P(new(2026, 12, 30, 9, 0, 0), 60)]).States[^2]); // antes de crearlo
});
Test("hábitos: lo que se rechaza, guardar, archivar y renombrar el proyecto", () =>
{
    foreach (string bad in new[] { "", "Leer", "\nt3\n\n0\n0\n", "Leer\nt0\n\n0\n0\n", "Leer\nt8\n\n0\n0\n", "Leer\nd0\n\n0\n0\n", "Leer\nd128\n\n0\n0\n", "Leer\nx3\n\n0\n0\n", "Leer\nt-3\n\n0\n0\n", "Leer\nt3\n\n30\n0\n", "Leer\nt3\nP\n0\n0\n", "Leer\nt3\nP\n601\n0\n", "Leer\nt3\nP\n30", new string('a', 400) }) Eq(null, Habits.Read(bad));
    Eq(new Habit(0, "Leer más", 3, 0), Habits.Read("  Leer   más \nt3\n\n0\n0\n")); Eq(new Habit(0, "Leer", 0, 127, "P", 30), Habits.Read("Leer\nt7\nP\n30\n0\n")); Eq(21, Habits.Read("Gimnasio\nd21\n\n0\n0\n")!.Days);
    foreach (string bad in new[] { "", "1|20261231", "1|20261231|2", "x|20261231|1", "1|20270101|1", "1|20261224|1", "1|20261340|1" }) Eq(null, Habits.ReadMark(bad, thursday)); Eq((1L, 20261225, true), Habits.ReadMark("1|20261225|1", thursday)); Eq((1L, 20261231, false), Habits.ReadMark("1|20261231|0", thursday));
    using var s = new Store(Path.Combine(dir, "habitos.db")); s.AddProject("P", T); long a = s.AddHabit(Habits.Read("Leer\nt3\nP\n30\n0\n")!, T), b = s.AddHabit(Habits.Read("Correr\nt1\n\n0\n0\n")!, T + 1);
    s.MarkHabit(a, 20261230, true); s.MarkHabit(a, 20261230, true); s.MarkHabit(b, 20261231, true); s.MarkHabit(99, 20261231, true); Eq(1, s.HabitMarks()[a].Count); Eq(2, s.HabitMarks().Count); s.MarkHabit(a, 20261230, false); Eq(false, s.HabitMarks().ContainsKey(a));
    s.RenameProject(1, "Q"); Eq("Q", s.HabitRows()[0].Project); s.SetHabit(a, Habits.Read("Leer algo\nd1\n\n0\n0\n")!); Eq(new Habit(a, "Leer algo", 0, 1, "", 0, T), s.HabitRows()[0]); s.SetHabitArchived(a, true); Eq(true, s.HabitRows()[0].Archived);
    using (var doc = JsonDocument.Parse(Summary.Build(s, thursday))) { var h = doc.RootElement.GetProperty("habits")[1]; Eq("Correr", h.GetProperty("name").GetString()); Eq(32, h.GetProperty("days").GetArrayLength()); Eq(1, h.GetProperty("days")[31].GetInt32()); Eq(1, h.GetProperty("run").GetInt32()); }
    s.DeleteHabit(b); Eq(0, s.HabitMarks().Count); Eq(1, s.HabitRows().Count);
});
Test("hábitos: con cantidad, a medias no cumple pero baja menos la ola", () =>
{
    Habits Q(int times, int days, params (int day, int n)[] made) => Habits.Build(new(1, "Agua", times, days, Created: Utc(new(2026, 12, 1, 9, 0, 0)), Amount: 8, Unit: "vasos"), made.ToDictionary(m => 20261200 + m.day, m => m.n), [], thursday);
    var v = Q(0, 127, (27, 8), (28, 0), (29, 9), (30, 6), (31, 3)); Eq("Done,Done,Done,Missed,Rest", string.Join(",", v.States[^5..])); Eq("8,8,9,6,3", string.Join(",", v.Counts[^5..])); Eq(0, v.Run); Eq(true, v.Must); // 0: marcado antes de ponerle cantidad
    double After(int n) => Q(0, 127, (27, 8), (28, 8), (29, 8), (30, n)).Levels[^1]; double full = After(8), most = After(7), some = After(2), none = Q(0, 127, (27, 8), (28, 8), (29, 8)).Levels[^1], old = Q(0, 127, (27, 8), (28, 8), (29, 8)).Levels[^3];
    Eq(true, full > old && old > most && most > some && some > none); Eq(4, Q(0, 127, (28, 8), (29, 8), (30, 8), (31, 8)).Run); Eq(false, Q(0, 127, (31, 8)).Must);
    double Week(int n) => Q(2, 0, (14, 8), (16, 8), (22, 8), (24, n)).Levels[^4]; Eq(true, Week(8) > Week(7) && Week(7) > Week(1)); Eq(1, Q(2, 0, (28, 8), (29, 7)).Week);
    foreach (string bad in new[] { "Agua\nt3\n\n0\n8", "Agua\nt3\n\n0\n-1\n", "Agua\nt3\n\n0\n10001\nx", "Agua\nt3\n\n0\n0\nvasos", "Agua\nt3\nP\n30\n8\nvasos", "Agua\nt3\n\n0\n1.5\nl" }) Eq(null, Habits.Read(bad)); Eq(new Habit(0, "Agua", 0, 127, Amount: 8, Unit: "vasos"), Habits.Read("Agua\nt7\n\n0\n8\n vasos "));
    foreach (string bad in new[] { "1|20261231|-1", "1|20261231|+0", "1|20261231|+", "1|20261231|100001", "1|20261224|1", "1|20270101|1" }) Eq(null, Habits.ReadCount(bad, thursday)); Eq((1L, 20261231, 1, true), Habits.ReadCount("1|20261231|+1", thursday)); Eq((1L, 20261231, 0, false), Habits.ReadCount("1|20261231|0", thursday));
    using var s = new Store(Path.Combine(dir, "cantidad.db")); long a = s.AddHabit(new(0, "Agua", 0, 127, Amount: 8, Unit: "vasos"), T), b = s.AddHabit(new(0, "Leer", 0, 127), T); int? N(long h) => s.HabitMarks().GetValueOrDefault(h)?.GetValueOrDefault(20261231, -1);
    s.CountHabit(a, 20261231, 1, true); s.CountHabit(a, 20261231, 1, true); Eq(2, N(a)); s.CountHabit(a, 20261231, 20, false); Eq(20, N(a)); s.CountHabit(a, 20261231, 100000, true); Eq(100000, N(a)); s.CountHabit(a, 20261231, 0, false); Eq(null, N(a)); s.CountHabit(b, 20261231, 3, false); Eq(null, N(b));
    s.MarkHabit(b, 20261231, true); s.SetHabit(b, new(0, "Leer", 0, 127, Amount: 20, Unit: "páginas")); s.CountHabit(b, 20261231, 1, true); Eq(0, N(b)); using var doc = JsonDocument.Parse(Summary.Build(s, thursday)); Eq(20, doc.RootElement.GetProperty("habits")[1].GetProperty("counts")[31].GetInt32()); // lo ya hecho sigue hecho
});
Test("nube: las cantidades van y vuelven, y si chocan queda una", () =>
{
    var f = new FakeCloud(); var (c1, a, _) = Pc(f, "q1"); var (c2, b, _) = Pc(f, "q2"); long h = a.AddHabit(new(0, "Agua", 0, 127, Amount: 8, Unit: "vasos"), T); a.CountHabit(h, 20261231, 3, false); Enter(c1, c2); Eq(View(a), View(b)); long k = b.HabitRows().Single().Id; Eq(3, b.HabitMarks()[k][20261231]);
    b.CountHabit(k, 20261231, 1, true); c2.Sync(); c1.Sync(); Eq(4, a.HabitMarks()[h][20261231]); a.CountHabit(h, 20261231, 1, true); b.CountHabit(k, 20261231, 3, true); c1.Sync(); c2.Sync(); c1.Sync(); Eq(View(a), View(b)); Eq(7, a.HabitMarks()[h][20261231]); Eq(1, f.Tables["habit_day"].Count);
    b.CountHabit(k, 20261231, 0, false); c2.Sync(); c1.Sync(); Eq(0, a.HabitMarks().Count); a.Dispose(); b.Dispose();
});
const string Car = "Correr un maratón\nCrucé la línea\n20261201\n20271231\nentra un pago\naparto el 20 %\n";
string StepRow(string name, int kind, long target = 0, long from = 0, string of = "", long habit = 0, int months = 0, int to = 0, long id = 0) => $"{id}\t{name}\t{kind}\t{target}\t{from}\t{of}\t{habit}\t{months}\t{to}";
Test("metas: lo que se acepta y lo que se rechaza", () =>
{
    var (a, l) = Aims.Read($"{Car}{StepRow(" Elegir   plan ", 0)}\n{StepRow("Ahorro", 1, 300000, 5000, "$", to: 20270630)}\n{StepRow("Horas", 2, 40, 0, "P")}\n{StepRow("Nadar", 4, 12, habit: 3)}\n{StepRow("Mes", 5, 180000, months: 3)}")!.Value;
    Eq(new Aim(0, "Correr un maratón", "Crucé la línea", 20261201, 20271231, "entra un pago", "aparto el 20 %"), a); Eq(5, l.Count); Eq("Elegir plan", l[0].Name); Eq(5000L, l[1].Value); Eq(20270630, l[1].To); Eq(4, l[4].Pos);
    string ok = StepRow("x", 0); foreach (string bad in new[] { "", Car.TrimEnd(), Car, "\nk\n20261201\n0\n\n\n" + ok, "n\n\n20261201\n0\n\n\n" + ok, "n\nk\n0\n0\n\n\n" + ok, "n\nk\n20261340\n0\n\n\n" + ok, "n\nk\n20261201\n20261130\n\n\n" + ok, "n\nk\n20261201\n0\nsi\n\n" + ok, Car + string.Join("\n", Enumerable.Repeat(ok, 9)), Car + StepRow("", 0), Car + StepRow("x", 6), Car + StepRow("x", 1, 5, 5), Car + StepRow("x", 2, 40), Car + StepRow("x", 2, 0, 0, "P"), Car + StepRow("x", 4, 3), Car + StepRow("x", 5, 100), Car + StepRow("x", 0, habit: 2), Car + StepRow("x", 0, to: 20261130), Car + StepRow("x", 0, id: 2) + "\n" + StepRow("y", 0, id: 2), Car + "0\tx\t0" }) Eq(null, Aims.Read(bad));
    Eq(true, Aims.Read("n\nk\n20261201\n0\n\n\n" + ok) != null); Eq((3L, 125050L, false), Aims.ReadValue("3|125050")); Eq((3L, 5000L, true), Aims.ReadValue("3|+5000")); Eq(-50L, Aims.ReadValue("3|-50")!.Value.value); foreach (string bad in new[] { "", "3", "0|1", "3|", "3|+", "3|1.5", "3|999999999999" }) Eq(null, Aims.ReadValue(bad));
});
Test("metas: cada submeta se mide con lo que ya se anota", () =>
{
    AimProgress V(AimStep s, int from = 20261201, Dictionary<int, long>? money = null, DateTime? now = null, List<SessionRow>? ses = null, Habit? h = null, string marks = "") { var n = now ?? thursday; var time = Habits.Time(ses ?? []); var m = marks.Split(' ', StringSplitOptions.RemoveEmptyEntries).ToDictionary(d => 20261200 + int.Parse(d), _ => 0);
        return Aims.Build(s, from, new(time, [(new(2026, 11, 30), "P"), (new(2026, 12, 2), "P"), (new(2026, 12, 29), "P"), (new(2026, 12, 29), "Q")], h == null ? [] : new() { [7] = (h, Habits.Build(h, m, time, n).Made) }, money ?? [], n)); }
    AimStep St(AimKind k, long target = 0, long b = 0, string of = "", long value = 0, int months = 0) => new(1, 1, 0, "s", k, target, b, of, k == AimKind.Habit ? 7 : 0, months, 0, value);
    Eq(false, V(St(AimKind.Hand)).Done); Eq(true, V(St(AimKind.Hand, value: 1)).Done); Eq(false, V(St(AimKind.Number, 300000, value: 299999)).Done); Eq(true, V(St(AimKind.Number, 300000, value: 300000)).Done);
    Eq(false, V(St(AimKind.Number, 7500, 8200, value: 7600)).Done); Eq(true, V(St(AimKind.Number, 7500, 8200, value: 7450)).Done); // bajar
    SessionRow P(DateTime at, int min) => new(1, "P", Utc(at), SessionState.Ended, [(Utc(at), Utc(at) + min * M)]);
    List<SessionRow> all = [P(new(2026, 11, 30, 9, 0, 0), 600), P(new(2026, 12, 2, 9, 0, 0), 90), P(new(2026, 12, 29, 9, 0, 0), 31)]; Eq(new AimProgress(121, true, 31), V(St(AimKind.Hours, 2, of: "P"), ses: all)); Eq(false, V(St(AimKind.Hours, 3, of: "P"), ses: all).Done); Eq(0L, V(St(AimKind.Hours, 2, of: "Q"), ses: all).Value);
    Eq(new AimProgress(2, true, 1), V(St(AimKind.Tasks, 2, of: "P"))); Eq(new AimProgress(0, false, 0), V(St(AimKind.Tasks, 2, of: "P"), from: 20270201));
    var swim = new Habit(7, "Nadar", 3, 0, Created: T); Eq(new AimProgress(2, true, 1), V(St(AimKind.Habit, 2), h: swim, marks: "1 3 5 8 10 14 16 18 28")); // del 1 al 6 y del 14 al 20; la del 7 se queda en 2
    Eq(new AimProgress(1, false, 1), V(St(AimKind.Habit, 2), from: 20261202, h: swim, marks: "1 3 5 8 10 14 16 18 28")); var days = new Habit(7, "Nadar", 0, 21, Created: T); Eq(1L, V(St(AimKind.Habit, 2), h: days, marks: "7 9 11 14 15 17 18").Value); Eq(new AimProgress(0, false, 0), V(St(AimKind.Habit, 2)));
    Dictionary<int, long> cash = new() { [20260915] = 900000, [20261005] = 200000, [20261103] = 150000, [20261120] = 60000, [20261210] = 250000, [20261211] = -40000 }; Eq(new AimProgress(3, true, 210000), V(St(AimKind.Money, 180000, months: 3), 20261001, cash)); Eq(new AimProgress(2, false, 210000), V(St(AimKind.Money, 180000, months: 3), 20261101, cash));
    Eq(new AimProgress(210000, false, 210000), V(St(AimKind.Money, 300000, months: 1), 20261201, cash)); cash[20261212] = -900000; Eq(new AimProgress(2, false, -690000), V(St(AimKind.Money, 180000, months: 3), 20261001, cash)); // el mes en curso no corta
    Eq(0L, V(St(AimKind.Money, 180000, months: 3), 20261001, cash, new(2027, 1, 5)).Value); // al terminar, sí
});
Test("metas: guardar, editar sin perder lo anotado y el límite de seis", () =>
{
    using var s = new Store(Path.Combine(dir, "metas.db")); s.AddProject("P", T); var (a, l) = Aims.Read($"{Car}{StepRow("Plan", 0)}\n{StepRow("Ahorro", 1, 300000, 0, "$")}\n{StepRow("Horas", 2, 40, 0, "P")}")!.Value; long id = s.AddAim(a, l, T); var st = s.AimSteps(); Eq(3, st.Count);
    s.SetStepValue(st[0].Id, 5, false); s.SetStepValue(st[1].Id, 5000, true); s.SetStepValue(st[1].Id, 2500, true); s.SetStepValue(st[2].Id, 9, false); Eq("1,7500,0", string.Join(",", s.AimSteps().Select(x => x.Value)));
    var (e, k) = Aims.Read($"{Car}{StepRow("Ahorro", 1, 400000, 0, "$", id: st[1].Id)}\n{StepRow("Nueva", 0)}\n{StepRow("Plan", 1, 10, 3, id: st[0].Id)}")!.Value; s.SetAim(id, e, k); Eq("Ahorro:7500,Nueva:0,Plan:3", string.Join(",", s.AimSteps().Select(x => $"{x.Name}:{x.Value}"))); s.SetAim(99, e, k); Eq(3, s.AimSteps().Count);
    s.SetAim(id, a, l); s.RenameProject(1, "Q"); Eq("Q", s.AimSteps().Single(x => x.Kind == AimKind.Hours).Ref); Eq("$", s.AimSteps().Single(x => x.Kind == AimKind.Number).Ref);
    for (int i = 0; i < 6; i++) s.AddAim(a, l, T + i + 1); var rows = s.AimRows(); Eq(6, rows.Count(x => x.State == AimState.Active)); Eq(AimState.Later, rows[6].State); Eq(false, s.SetAimState(rows[6].Id, AimState.Active)); Eq(true, s.SetAimState(id, AimState.Active)); Eq(true, s.SetAimState(id, AimState.Done)); Eq(true, s.SetAimState(rows[6].Id, AimState.Active));
    s.SetAimReviewed(id, 20261227, 2); s.SetAimSeen(id, 1); Eq((20261227, 2, 1), (s.AimRows()[0].Reviewed, s.AimRows()[0].Why, s.AimRows()[0].Seen)); s.DeleteAim(id); Eq(6, s.AimRows().Count); Eq(18, s.AimSteps().Count);
    using var doc = JsonDocument.Parse(Summary.Build(s, thursday)); var j = doc.RootElement.GetProperty("aims")[0]; Eq("aparto el 20 %", j.GetProperty("then").GetString()); Eq(3, j.GetProperty("steps").GetArrayLength());
});
Test("metas: cada domingo toca revisarlas, y se avisa una vez", () =>
{
    DateTime sun = new(2027, 1, 3, 21, 0, 0); Aim a = new(1, "a", "k", 20261201, 0, "", "", Utc(new(2026, 12, 20, 9, 0, 0))); Eq(true, Aims.ReviewDue(a, sun)); Eq(true, Aims.ReviewDue(a with { Reviewed = 20261230 }, sun)); Eq(false, Aims.ReviewDue(a with { Reviewed = 20270103 }, sun.AddDays(3))); Eq(true, Aims.ReviewDue(a with { Reviewed = 20270103 }, sun.AddDays(7)));
    Eq(false, Aims.ReviewDue(a with { State = AimState.Later }, sun)); Eq(false, Aims.ReviewDue(a with { From = 20270104 }, sun)); Eq(false, Aims.ReviewDue(a with { Created = Utc(sun) }, sun)); Eq(new DateTime(2026, 12, 27), Aims.Sunday(thursday));
    Eq(true, Aims.NoticeDue(null, null, sun, false)); Eq(false, Aims.NoticeDue(null, "2027-01-03", sun, false)); Eq(false, Aims.NoticeDue(null, null, sun, true)); Eq(false, Aims.NoticeDue("off", null, sun, false)); Eq(false, Aims.NoticeDue("22", null, sun, false)); Eq(false, Aims.NoticeDue(null, null, sun.AddDays(1), false));
});
Test("nube: las metas van y vuelven con sus submetas", () =>
{
    var f = new FakeCloud(); var (c1, a, _) = Pc(f, "g1"); var (c2, b, _) = Pc(f, "g2"); b.AddHabit(new(0, "Correr", 1, 0), T); long h = a.AddHabit(new(0, "Nadar", 3, 0), T + 1); var (g, l) = Aims.Read($"{Car}{StepRow("Ahorro ñ", 1, 300000, 0, "$")}\n{StepRow("Nadar", 4, 12, habit: h)}")!.Value; long id = a.AddAim(g, l, T); a.SetStepValue(a.AimSteps()[0].Id, 105000, false);
    Enter(c1, c2); c1.Sync(); Eq(View(a), View(b)); Eq("Nadar", b.HabitRows().Single(x => x.Id == b.AimSteps()[1].Habit).Name); int Posted() => f.Log.Count(x => x.StartsWith("POST rest")); int n = Posted(); c1.Sync(); c2.Sync(); Eq(n, Posted());
    long k = b.AimRows().Single().Id; b.SetStepValue(b.AimSteps()[0].Id, 5000, true); b.SetAimReviewed(k, 20261227, 1); b.SetAimState(k, AimState.Later); c2.Sync(); c1.Sync(); Eq(View(a), View(b)); Eq(110000L, a.AimSteps()[0].Value); Eq(AimState.Later, a.AimRows()[0].State);
    a.SetAim(id, g, [l[0] with { Id = a.AimSteps()[0].Id, Name = "Otra" }]); c1.Sync(); c2.Sync(); Eq(View(a), View(b)); Eq(1, b.AimSteps().Count); b.DeleteAim(k); c2.Sync(); c1.Sync(); Eq(0, a.AimRows().Count + a.AimSteps().Count); Eq(false, Sent(f).Contains("maratón") || Sent(f).Contains("Ahorro")); n = Posted(); c1.Sync(); c2.Sync(); Eq(n, Posted()); a.Dispose(); b.Dispose();
});
Test("nube: los hábitos van y vuelven, y marcar lo mismo en dos PC no duplica", () =>
{
    var f = new FakeCloud(); var (c1, a, _) = Pc(f, "h1"); var (c2, b, _) = Pc(f, "h2"); long h = a.AddHabit(new(0, "Médico ñ", 3, 0, "P", 30), T); a.MarkHabit(h, 20261228, true); b.AddHabit(new(0, "Correr", 0, 21), T + 1);
    Enter(c1, c2); c1.Sync(); Eq(View(a), View(b)); Eq(2, a.HabitRows().Count); int Posted() => f.Log.Count(l => l.StartsWith("POST rest")); int n = Posted(); c1.Sync(); c2.Sync(); Eq(n, Posted());
    long k = b.HabitRows().Single(x => x.Project == "P").Id; a.MarkHabit(h, 20261230, true); b.MarkHabit(k, 20261230, true); b.MarkHabit(k, 20261231, true); c1.Sync(); c2.Sync(); c1.Sync(); Eq(View(a), View(b)); Eq(3, f.Tables["habit_day"].Count); Eq(3, a.HabitMarks()[h].Count);
    a.MarkHabit(h, 20261230, false); c1.Sync(); c2.Sync(); Eq(2, b.HabitMarks()[k].Count); b.MarkHabit(k, 20261230, true); c2.Sync(); c1.Sync(); Eq(View(a), View(b)); Eq(3, a.HabitMarks()[h].Count); Eq(3, f.Tables["habit_day"].Count); // quitar y volver a marcar
    b.SetHabitArchived(k, true); c2.Sync(); c1.Sync(); Eq(true, a.HabitRows().Single(x => x.Id == h).Archived); a.DeleteHabit(h); c1.Sync(); c2.Sync(); Eq(View(a), View(b)); Eq(0, b.HabitMarks().Count); Eq(1, b.HabitRows().Count); Eq(false, Sent(f).Contains("dico")); n = Posted(); c1.Sync(); c2.Sync(); c1.Sync(); Eq(n, Posted());
    a.Dispose(); b.Dispose();
});
Test("feed: varias fotos en una publicación", () =>
{
    string A = new('a', 32), B = new('b', 32), C = new('c', 32); string P(PostRow? p) => string.Join(",", p!.Photos.Select(x => x[0])); using var s = new Store(Path.Combine(dir, "fotos.db"));
    Eq(true, Store.ArePhotos(A)); Eq(true, Store.ArePhotos($"{A},{B}")); foreach (string bad in new[] { "", $"{A},", $"{A},{A}", $"{A},../x", string.Join(",", "0123456789a".Select(c => new string(c, 32))) }) Eq(false, Store.ArePhotos(bad));
    long p = s.AddPost(T, "x", $"{A},{B}"); Eq(A, s.Post(p)!.Image); Eq("a,b", P(s.Post(p))); s.SetPostImage(p, $"{B},{A},{C}"); Eq("b,a,c", P(s.Post(p))); s.SetPostImage(p, C); Eq("c", P(s.Post(p))); Eq("", s.Post(p)!.Album); s.SetPostImage(p, ""); Eq("", P(s.Post(p)));
    Eq("c,a,b", P(new(1, 0, 0, 0, "", C, false, false, $"{A},{B}"))); Eq("a,b", P(new(1, 0, 0, 0, "", "", false, false, $"{A},{B}"))); // una versión anterior cambió o quitó la primera
});
Test("nube: varias fotos van y vuelven, y las que se quitan se borran", () =>
{
    var f = new FakeCloud(); var (c1, a, d1) = Pc(f, "f1"); var (c2, b, d2) = Pc(f, "f2"); string x = Photo(d1, 'a'), y = Photo(d1, 'b'), z = Photo(d1, 'c'); long p = a.AddPost(T, "viaje", $"{x},{y},{z}"), solo = a.AddPost(T + 1, "una", Photo(d1, 'd'));
    Enter(c1, c2); Eq(View(a), View(b)); Eq(3, b.Posts().Single(q => q.Text == "viaje").Photos.Length); foreach (string n in new[] { x, y, z }) Eq(true, Has(d2, n)); Eq(4, f.Photos.Count); Eq(1, f.Tables["album"].Count); int n0 = f.Log.Count(l => l.StartsWith("POST rest")); c1.Sync(); c2.Sync(); Eq(n0, f.Log.Count(l => l.StartsWith("POST rest")));
    long pb = b.Posts().Single(q => q.Text == "viaje").Id; b.SetPostImage(pb, $"{y},{z}"); File.Delete(Path.Combine(d2, "fotos", x + ".jpg")); c2.Sync(); c1.Sync(); Eq(View(a), View(b)); Eq(false, Has(d1, x)); Eq(true, Has(d1, y) && Has(d1, z)); Eq(3, f.Photos.Count); // quitar la primera
    a.SetPostImage(p, z); File.Delete(Path.Combine(d1, "fotos", y + ".jpg")); c1.Sync(); c2.Sync(); Eq(View(a), View(b)); Eq(z, string.Join(",", b.Post(pb)!.Photos)); Eq(false, Has(d2, y)); Eq(true, Has(d2, z)); // vuelve a haber una
    string w = Photo(d2, 'e'); b.SetPostImage(pb, $"{z},{w}"); c2.Sync(); c1.Sync(); Eq(View(a), View(b)); Eq(true, Has(d1, w)); a.SetPostHidden(p, true); c1.Sync(); c2.Sync(); Eq(1, b.Posts().Count); Eq(1, f.Photos.Count); Eq(false, Has(d2, w) || Has(d2, z)); Eq(false, Sent(f).Contains(w));
    var (c3, e, d3) = Pc(f, "f3"); Enter(c3); Eq("una", e.Posts().Single().Text); foreach (var s in new[] { a, b, e }) s.Dispose();
});
Test("nube: una versión anterior no pierde las fotos de más", () =>
{
    var f = new FakeCloud(); var (c1, a, d1) = Pc(f, "g1"); string x = Photo(d1, 'a'), y = Photo(d1, 'b'); long p = a.AddPost(T, "v", $"{x},{y}"); Enter(c1);
    var row = f.Tables["post"].Values.Single(); row["text"] = "desde la 0.4.3"; row["rev"] = 9000L; c1.Sync(); Eq("desde la 0.4.3", a.Post(p)!.Text); Eq(2, a.Post(p)!.Photos.Length); Eq(true, Has(d1, x) && Has(d1, y)); Eq(2, f.Photos.Count);
    row = f.Tables["post"].Values.Single(); row["image"] = ""; row["rev"] = 9001L; c1.Sync(); Eq(2, a.Post(p)!.Photos.Length); Eq(true, Has(d1, x) && Has(d1, y)); a.Dispose();
});
Test("tu día: avisa una vez, a su hora y sin interrumpir", () =>
{
    DateTime At(int h, int m = 0) => new(2026, 12, 23, h, m, 0); int asked = 0; bool Due(DateTime now, string? hour = null, string? last = null, bool busy = false, long inside = 60 * M, long used = 0) => Recap.Due(hour, last, now, busy, () => { asked++; return (inside, used); });
    Eq(false, Due(At(20, 59))); Eq(0, asked); Eq(true, Due(At(21))); Eq(true, Due(At(23, 59))); Eq(false, Due(At(0, 5))); Eq(false, Due(At(21), last: "2026-12-23")); Eq(true, Due(At(21), last: "2026-12-22")); Eq(false, Due(At(21), busy: true));
    Eq(false, Due(At(23), "off")); Eq(true, Due(At(18), "18")); Eq(false, Due(At(21), "22")); Eq(false, Due(At(21), inside: 0)); Eq(false, Due(At(21), inside: 0, used: 29 * M)); Eq(true, Due(At(21), inside: 0, used: 30 * M));
    foreach (string ok in new[] { "17", "23", "off" }) Eq(true, Recap.Valid(ok)); foreach (string bad in new[] { "", "16", "24", "021", " 21", "x" }) Eq(false, Recap.Valid(bad));
    Eq("5h 20m en sesión", Recap.Say(320 * M, 400 * M)); Eq("2h en sesión", Recap.Say(120 * M, 0)); Eq("45 min en el PC", Recap.Say(0, 45 * M));
});
Test("teléfono: programa la vuelta, la cancela si te saltas el descanso y no repite", () =>
{
    using var s = new Store(Path.Combine(dir, "tel.db")); var f = new FakeNtfy(); long now = T; var p = new Phone(f, ms => now += ms, () => now); string Sync() { f.Log.Clear(); p.Sync(s); return string.Join(" ", f.Log); }
    s.Set("phone_want", $"{T + 5 * M},5"); Eq("", Sync()); // apagado no se conecta
    s.Set("phone_on", "1"); s.Set("phone_topic", "canal"); Eq($"A trabajar@{(T + 5 * M) / 1000} Hora de descansar:Descansa 5 min.", Sync()); Eq("", Sync()); Eq(true, Phone.Planned(s, T + 5 * M));
    now += 1000; s.Set("phone_want", ""); Eq($"DELETE /canal/{T + 5 * M}", Sync()); Eq(true, now >= T + 6000); Eq("", Sync()); // espera a que ntfy pueda cancelarlo
    s.Set("phone_want", $"{now + 10 * M},10"); Sync(); long old = now + 10 * M; now += 20 * S; s.Set("phone_want", $"{old + M},11"); Eq($"DELETE /canal/{old} A trabajar@{(old + M) / 1000}", Sync()); // cambiaron los minutos: no avisa otra vez del descanso
    now = old + 2 * M; s.Set("phone_want", ""); Eq("", Sync()); // ya se entregó
    f.Down = 2; long end = now + 5 * M; s.Set("phone_want", $"{end},5"); Eq(true, Sync().StartsWith("A trabajar@")); f.Down = 9; s.Set("phone_want", $"{end + 9 * M},5"); try { Sync(); Eq(1, 0); } catch (CloudException e) { Eq(503, e.Code); }
    f.Down = 0; s.Set("phone_sent", ""); end = now - S; s.Set("phone_want", $"{end},5"); Eq("A trabajar", Sync()); // sin red al empezar: avisa al acabar
    s.Set("phone_sent", ""); s.Set("phone_want", $"{now - 10 * M},5"); Eq("", Sync()); var t = Phone.NewTopic(); Eq(19, t.Length); Eq(false, t == Phone.NewTopic());
});
Test("nube: sin cuenta no se conecta a nada", () =>
{
    var f = new FakeCloud(); var (c, s, _) = Pc(f, "c0"); s.AddTask("x"); c.Sync(); Eq(0, f.Log.Count); Eq(false, Cloud.On(s));
    s.Dispose();
});
Test("nube: hace falta entrar, salvo si la sesión caducó", () =>
{
    var f = new FakeCloud(); var (c, s, d) = Pc(f, "c14"); bool Goal() { using var doc = JsonDocument.Parse(Summary.Build(s, DateTime.Now)); var x = doc.RootElement.GetProperty("cloud"); Eq(Cloud.Needed(s), x.GetProperty("needed").GetBoolean()); return x.GetProperty("goal").GetBoolean(); }
    Eq(true, Cloud.Needed(s)); Eq(false, Goal()); Enter(c); Eq(false, Cloud.Needed(s)); s.Set("goal", "25"); Eq(true, Goal());
    s.Set("cloud_token", "basura"); Eq(401, Fails(new Cloud(d, _ => { }, f).Sync)); Eq(false, Cloud.On(s)); Eq(false, Cloud.Needed(s)); Goal();
    Enter(c); c.SignOut(); Eq(true, Cloud.Needed(s)); Enter(c); c.DeleteAccount(); Eq(true, Cloud.Needed(s)); s.Dispose();
});
Test("nube: entrar con GitHub, y cuando no sale bien", () =>
{
    var f = new FakeCloud(); var (c, s, _) = Pc(f, "c13");
    Eq(401, Fails(() => Login(c, "error=access_denied"))); Eq(401, Fails(() => Login(c, "code=otro"))); Eq(408, Fails(() => c.SignIn(_ => { }, default, 0))); Eq(410, Fails(() => c.SignIn(_ => { }, new CancellationToken(true))));
    f.GitHub = false; Eq(403, Fails(() => Login(c))); f.GitHub = true; Eq(false, Cloud.On(s)); Login(c); Eq(true, Cloud.On(s)); Eq("@ana", s.Get("cloud_name")); s.Dispose();
});
Test("nube: otro PC recibe todo y los cambios van y vuelven", () =>
{
    var f = new FakeCloud(); var (c1, a, d1) = Pc(f, "c1"); var (c2, b, d2) = Pc(f, "c2");
    long ses = Finished(a, "P", T); Finished(a, "", T + 60 * M); a.AddProject("P", T); a.SetGoal(1, 8); a.AddTask("uno", "P"); a.AddTask("dos \"ñ\" 🙂"); a.FinishTask(2, T + 5, ses);
    string ph = Photo(d1, 'a'); long post = a.AddPost(T, "hola", ph); a.AddPost(T + 1, "coment", parent: post); a.SetPostText(a.SessionPost(ses, T), "de sesión"); a.Set("bio", "yo"); a.Set("goal", "30");
    Finished(b, "Z", T - 90 * M); b.AddTask("propia"); // el segundo PC ya tenía lo suyo, con los mismos números
    Enter(c1, c2); c1.Sync(); Eq(View(a), View(b)); Eq(3, a.Sessions(0).Count); Eq(3, b.Tasks(0, 0).Count); Eq(true, Has(d2, ph));
    int Posted() => f.Log.Count(l => l.StartsWith("POST rest")); int before = Posted(); c1.Sync(); c2.Sync(); c1.Sync(); Eq(before, Posted()); // sin cambios no se sube nada
    a.RenameProject(1, "Q"); a.SetPostText(post, "editado"); b.DeleteTask(b.Tasks(0).Single(t => t.Text == "propia").Id); b.AddPost(T + 2, "otro", parent: b.Posts().Single(p => p.Text == "hola").Id);
    c1.Sync(); c2.Sync(); c1.Sync(); Eq(View(a), View(b)); Eq(true, View(b).Contains("Q:8")); Eq(false, View(b).Contains('P')); Eq(true, View(a).Contains("editado")); Eq(true, View(a).Contains("(coment,otro)")); Eq(false, View(a).Contains("propia"));
    a.Dispose(); b.Dispose();
});
Test("nube: solo sale lo acordado", () =>
{
    var f = new FakeCloud(); var (c, s, _) = Pc(f, "c3"); s.SetEnd(s.Open(new("appsecreta", "App secreta"), "título secreto", T), T + M); s.AddTokens("ruta secreta", 1, [new(1, 20261221, "modelo secreto", "carpeta secreta", 1, 1, 1)]);
    s.Set("window", "ventana secreta"); s.Set("limits", "{\"x\":\"secret\"}"); Finished(s, "P", T); long open = s.Begin("en curso", T + 60 * M); s.EndPart(s.OpenPart(open, T + 60 * M), T + 70 * M); s.AddTask("t"); Enter(c);
    Eq(false, Sent(f).Contains("secret")); Eq(1, f.Tables["session"].Count); // la que sigue en marcha espera a terminar
    string token = s.Get("cloud_token")!; Eq(true, token.Length > 30); Eq(false, token.Contains("refresh")); using var doc = JsonDocument.Parse(Summary.Build(s, DateTime.Now)); Eq(false, doc.RootElement.GetRawText().Contains(token)); Eq(true, doc.RootElement.GetProperty("cloud").GetProperty("on").GetBoolean()); s.Dispose();
});
Test("nube: si ambos cambian lo mismo, acaban iguales", () =>
{
    var f = new FakeCloud(); var (c1, a, d1) = Pc(f, "c4"); var (c2, b, _) = Pc(f, "c5"); string ph = Photo(d1, 'b'); long p = a.AddPost(T, "v0", ph); a.AddTask("t"); Enter(c1, c2);
    a.SetPostImage(p, ""); File.Delete(Path.Combine(d1, "fotos", ph + ".jpg")); b.SetPostText(b.Posts()[0].Id, "v2"); a.DeleteTask(1); b.FinishTask(1, T, 0); // quitar la foto contra editar el texto; borrar la tarea contra completarla
    c1.Sync(); c2.Sync(); c1.Sync(); c2.Sync(); Eq(View(a), View(b)); Eq($"|t::{T}||v2::{ph}:False()|", View(a)); Eq(true, Has(d1, ph)); a.Dispose(); b.Dispose();
});
Test("nube: borrar se lleva el texto y la foto; deshacer los devuelve", () =>
{
    var f = new FakeCloud(); var (c1, a, d1) = Pc(f, "c6"); var (c2, b, d2) = Pc(f, "c7"); string ph = Photo(d1, 'c'); long p = a.AddPost(T, "secreto", ph); a.AddPost(T, "secreto 2", parent: p); Enter(c1, c2); Eq(true, Has(d2, ph));
    a.SetPostHidden(p, true); c1.Sync(); c2.Sync(); Eq(0, b.Posts().Count); Eq(false, Has(d2, ph)); Eq(0, f.Photos.Count); Eq(false, Sent(f).Contains("secreto"));
    c1.Sync(); a.SetPostHidden(p, false); c1.Sync(); c2.Sync(); Eq(View(a), View(b)); Eq(2, b.Posts().Count); Eq(true, Has(d2, ph)); a.Dispose(); b.Dispose();
});
Test("nube: un corte a medias no duplica", () =>
{
    var f = new FakeCloud(); var (c1, a, _) = Pc(f, "c8"); var (c2, b, _) = Pc(f, "c9"); a.AddTask("t"); Finished(a, "P", T); Login(c1); f.LoseAnswer = true; Eq(503, Fails(c1.Sync)); Eq("503", a.Get("cloud_error"));
    f.LoseAnswer = false; f.Offline = true; Eq(503, Fails(c1.Sync)); Eq(true, Cloud.On(a)); f.Offline = false; c1.Sync(); c1.Sync(); Enter(c2); Eq(1, a.Tasks(0).Count); Eq(1, a.Sessions(0).Count); Eq(View(a), View(b)); Eq("", a.Get("cloud_error")); a.Dispose(); b.Dispose();
});
Test("nube: salir, volver, otra cuenta y borrar la cuenta", () =>
{
    var f = new FakeCloud(); var (c, s, d) = Pc(f, "c10"); s.AddTask("t"); string ph = Photo(d, 'd'); s.AddPost(T, "p", ph); Enter(c); c.SignOut(); Eq(false, Cloud.On(s)); int n = f.Log.Count; c.Sync(); Eq(n, f.Log.Count);
    string me = f.User; f.User = "33333333-3333-3333-3333-333333333333"; f.Email = "otro@b.co"; Eq(409, Fails(() => Login(c))); Eq(false, Cloud.On(s)); (f.User, f.Email) = (me, "a@b.co"); Enter(c); Eq(1, f.Tables["task"].Count); Eq(1, s.Tasks(0).Count);
    c.DeleteAccount(); Eq(0, f.Tables.Count); Eq(0, f.Photos.Count); Eq(false, Cloud.On(s)); Eq(null, s.Get("cloud_email")); Eq(1, s.Tasks(0).Count); Eq(true, Has(d, ph)); s.Dispose();
});
Test("nube: seguir una sesión ya subida no la borra en los demás", () =>
{
    var f = new FakeCloud(); var (c1, a, _) = Pc(f, "c17"); var (c2, b, _) = Pc(f, "c18"); long id = Finished(a, "P", T); a.SetPostText(a.SessionPost(id, T), "nota"); a.AddTask("t"); a.FinishTask(1, T, id); Enter(c1, c2); string uid = f.Tables["session"].Keys.Single();
    var x = new Session(a); x.Continue(a.Sessions(0)[0], T + 40 * M); x.Checkpoint(T + 41 * M); b.SetProject(1, "Z"); c2.Sync(); c1.Sync(); c2.Sync(); // el otro PC la cambia mientras sigue aquí
    Eq(1, b.Sessions(0).Count); Eq(1, b.Posts().Count); Eq(3, a.Sessions(0)[0].Parts.Count); Eq(SessionState.Running, a.Sessions(0)[0].State);
    for (long n = T + 41 * M; n <= T + 50 * M; n += 15 * S) x.Tick(n); x.Stop(T + 50 * M); c1.Sync(); c2.Sync(); Eq(View(a), View(b)); Eq(30 * M, b.Sessions(0)[0].Parts.Sum(p => p.end - p.start)); Eq(uid, f.Tables["session"].Keys.Single()); a.Dispose(); b.Dispose();
});
Test("nube: cerrar en todos los PC echa a los demás y, sin conexión, avisa sin cambiar nada", () =>
{
    var f = new FakeCloud(); var (c1, a, _) = Pc(f, "c15"); var (c2, b, d2) = Pc(f, "c16"); a.AddTask("t"); Enter(c1, c2);
    f.Offline = true; Eq(503, Fails(c1.SignOutEverywhere)); Eq(true, Cloud.On(a)); f.Offline = false;
    c1.SignOutEverywhere(); Eq(false, Cloud.On(a)); Eq(true, Cloud.Needed(a)); Eq(401, Fails(new Cloud(d2, _ => { }, f).Sync)); Eq(false, Cloud.On(b)); Eq(1, b.Tasks(0).Count); // conserva lo suyo
    Enter(c1, c2); Eq(true, Cloud.On(b)); Eq(1, b.Tasks(0).Count); a.Dispose(); b.Dispose();
});
Test("nube: la sesión se renueva entre procesos y, si no vale, pide entrar", () =>
{
    var f = new FakeCloud(); var (c, s, d) = Pc(f, "c11"); Enter(c); new Cloud(d, _ => { }, f).Sync(); new Cloud(d, _ => { }, f).Sync(); Eq(true, Cloud.On(s));
    s.Set("cloud_token", "basura"); Eq(401, Fails(new Cloud(d, _ => { }, f).Sync)); Eq(false, Cloud.On(s)); Eq("a@b.co", s.Get("cloud_email")); s.Dispose();
});
Test("nube: un nombre de foto manipulado no llega a una ruta", () =>
{
    var f = new FakeCloud(); var (c, s, _) = Pc(f, "c12"); Enter(c); string id = "22222222-2222-2222-2222-222222222222";
    f.Tables["post"] = new() { [id] = System.Text.Json.Nodes.JsonNode.Parse($$"""{"id":"{{id}}","session_id":null,"at_utc":1,"text":"x","image":"../../rastro","liked":false,"hidden":false,"deleted":false,"rev":999}""")!.AsObject() };
    c.Sync(); Eq("", s.Posts().Single().Image); s.Dispose();
});
Test("commits: solo los tuyos, de las carpetas elegidas, y sin enviarlos", () =>
{
    if (Commits.Git == null) { Console.WriteLine("      (sin git)"); return; }
    string root = Path.Combine(dir, "código"), repo = Path.Combine(root, "web", "tienda-web"); Directory.CreateDirectory(repo); Directory.CreateDirectory(Path.Combine(root, "vacía"));
    long at = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() - 60 * M; string When(int m) => $"@{(at + m * M) / 1000} +0000";
    void Git(string who, int m, params string[] a)
    {
        var i = new System.Diagnostics.ProcessStartInfo(Commits.Git!) { RedirectStandardOutput = true, RedirectStandardError = true }; foreach (string x in (string[])["-C", repo, "-c", "commit.gpgsign=false", "-c", "core.hooksPath=", .. a]) i.ArgumentList.Add(x);
        (i.Environment["GIT_AUTHOR_NAME"], i.Environment["GIT_AUTHOR_EMAIL"], i.Environment["GIT_COMMITTER_NAME"], i.Environment["GIT_COMMITTER_EMAIL"]) = (who, who, who, who); i.Environment["GIT_AUTHOR_DATE"] = i.Environment["GIT_COMMITTER_DATE"] = When(m);
        using var p = System.Diagnostics.Process.Start(i)!; string err = p.StandardError.ReadToEnd(); p.WaitForExit(); if (p.ExitCode != 0) throw new Exception(string.Join(' ', a) + ": " + err);
    }
    void Save(string who, int m, string text, string message) { File.WriteAllText(Path.Combine(repo, "a.txt"), text); Git(who, m, "add", "."); Git(who, m, "commit", "-m", message); }
    Git("yo@x.co", 0, "init", "-q"); Git("yo@x.co", 0, "config", "user.email", "yo@x.co");
    Save("yo@x.co", 5, "1\n2\n3\n", "Añade precios"); Save("otra@x.co", 6, "1\n", "De otra persona"); Save("yo@x.co", 8, "1\nb\n", "Cambia uno");
    using var s = new Store(Path.Combine(dir, "commits.db")); long id = s.Begin("Tienda", at); s.SetEnd(s.Open(A, "x", at), at + 10 * M); s.EndPart(s.OpenPart(id, at), at + 10 * M); s.SetState(id, SessionState.Ended);
    Eq(false, Commits.Add(s, Path.Combine(root, "vacía"))); Eq(null, s.Get("repos")); Eq(true, Commits.Add(s, root)); Eq(true, Commits.Add(s, root)); Eq(1, Commits.Folders(s).Length);
    Eq(repo, Commits.Find(Directory.CreateDirectory(Path.Combine(repo, "src")).FullName).Single()); // elegir una carpeta de dentro también vale
    Commits.Update(s, e => throw e); var c = s.CommitsFrom(0); Eq("Añade precios 3 0, Cambia uno 1 0", string.Join(", ", c.Select(x => $"{x.Subject} {x.Added} {x.Removed}")));
    Git("yo@x.co", 9, "commit", "--amend", "-m", "Cambia dos"); Commits.Update(s, e => throw e); Eq("Añade precios, Cambia dos", string.Join(", ", s.CommitsFrom(0).Select(x => x.Subject))); // rehecho: no queda doble
    using (var doc = JsonDocument.Parse(Summary.Build(s, DateTime.Now))) { var x = doc.RootElement.GetProperty("sessions")[0].GetProperty("commits"); Eq(2, x.GetArrayLength()); Eq("tienda-web", x[0][1].GetString()); }
    Commits.Remove(s, root); Eq(0, s.CommitsFrom(0).Count); Eq("", s.Get("repos")); Commits.Add(s, root); Commits.Update(s, e => throw e); Eq(2, s.CommitsFrom(0).Count);
    var f = new FakeCloud(); var (cloud, mine, _) = Pc(f, "commits"); mine.Set("repos", root); mine.SetCommits(repo, 0, [new("h", repo, at, "mensaje secreto", 1, 1)]); Enter(cloud); Eq(false, string.Join('\n', f.Log).Contains("secreto")); Eq(false, f.Tables.Values.SelectMany(t => t.Values).Any(v => v.ToJsonString().Contains("secreto") || v.ToJsonString().Contains("tienda-web"))); mine.Dispose();
});

Console.WriteLine($"{total - failed}/{total} correctas");
return failed == 0 ? 0 : 1;

/// <summary>Las publicaciones de GitHub en memoria.</summary>
sealed class FakeReleases : HttpMessageHandler
{
    public byte[] Note = [], Installer = []; public bool Offline; public int Downloads;
    public void Publish(string version, string content, System.Security.Cryptography.ECDsa key, string kind = "")
    {
        Installer = System.Text.Encoding.UTF8.GetBytes(content); string hash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(Installer));
        Note = JsonSerializer.SerializeToUtf8Bytes(new { version, size = Installer.Length, sha256 = hash, firma = Convert.ToBase64String(key.SignData(System.Text.Encoding.UTF8.GetBytes($"Rastro|{(kind == "" ? "" : kind + "|")}{version}|{Installer.Length}|{hash}"), System.Security.Cryptography.HashAlgorithmName.SHA256)) });
    }
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage q, CancellationToken c) => Task.FromResult(Send(q, c));
    protected override HttpResponseMessage Send(HttpRequestMessage q, CancellationToken c)
    {
        if (Offline) throw new HttpRequestException("sin red");
        bool note = q.RequestUri!.AbsolutePath.EndsWith(".json"); if (!note) Downloads++;
        return Note.Length == 0 ? new(System.Net.HttpStatusCode.NotFound) : new() { Content = new ByteArrayContent(note ? Note : Installer) };
    }
}

sealed class Fake : ISink
{
    public SortedDictionary<long, (string what, long start, long end)> Segs = [];
    long next;
    public long Open(AppId a, string t, long s) { Segs[++next] = ($"{a.Key}:{t}", s, s); return next; }
    public void SetEnd(long id, long e) => Segs[id] = Segs[id] with { end = e };
    public void Delete(long id) => Segs.Remove(id);
    public string Show(long t0) => string.Join("|", Segs.Values.Select(x => FormattableString.Invariant($"{x.what} {(x.start - t0) / 1000.0}-{(x.end - t0) / 1000.0}")));
}
