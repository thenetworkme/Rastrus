using System.Runtime.InteropServices;

namespace Rastro;

/// <summary>La ventana de la píldora en Windows: transparente, siempre encima y sin tomar el foco.</summary>
sealed unsafe partial class Pill
{
    const string Class = "RastroPildora";

    nint before; // ventana que tenía el foco antes de escribir
    nint pressed = -1; // dónde se presionó el botón del mouse
    bool tracking;

    [LibraryImport("user32")] private static partial nint SetCapture(nint h);
    [LibraryImport("user32")] private static partial int ScreenToClient(nint h, Native.POINT* p);

    static nint Create()
    {
        nint inst = Native.GetModuleHandleW(0);
        fixed (char* cls = Class)
        {
            var c = new Native.WNDCLASSEX { cbSize = (uint)sizeof(Native.WNDCLASSEX), wndProc = &WndProc, instance = inst, className = cls, cursor = Native.LoadCursorW(0, 32649) };
            Native.RegisterClassExW(&c);
        }
        // LAYERED | TOPMOST | TOOLWINDOW | NOACTIVATE
        return Native.CreateWindowExW(0x80000 | 8 | 0x80 | 0x8000000, Class, "Rastro: sesión", 0x80000000, 0, 0, 0, 0, 0, 0, inst, 0);
    }

    float Scale => Native.GetDpiForWindow(hwnd) / 96f;
    void Timer(int id, int ms) => Native.SetTimer(hwnd, id, (uint)ms, 0);
    void StopTimer(int id) => Native.KillTimer(hwnd, id);
    void Show(bool on) => Native.ShowWindow(hwnd, on ? 8 : 0); // mostrar sin activar

    void TakeFocus()
    {
        before = Native.GetForegroundWindow();
        Native.SetForegroundWindow(hwnd);
    }

    void ReturnFocus() { if (Native.GetForegroundWindow() == hwnd && before != 0) Native.SetForegroundWindow(before); }

    bool MouseInside()
    {
        Native.POINT m;
        Native.RECT r;
        Native.GetCursorPos(&m);
        Native.GetWindowRect(hwnd, &r);
        return m.x >= r.left && m.x < r.right && m.y >= r.top && m.y < r.bottom;
    }

    string Clipboard()
    {
        if (Native.OpenClipboard(hwnd) == 0) return "";
        try
        {
            nint data = Native.GetClipboardData(13 /* texto Unicode */), p = data == 0 ? 0 : Native.GlobalLock(data);
            if (p == 0) return "";
            string s = new((char*)p);
            Native.GlobalUnlock(data);
            return string.Concat(s.Take(Program.MaxTask).Select(c => char.IsControl(c) ? ' ' : c));
        }
        finally { Native.CloseClipboard(); }
    }

    (int x, int y) Place()
    {
        if (place is { } p) return p;
        Native.RECT r;
        Native.SystemParametersInfoW(0x30 /* área de trabajo */, 0, &r, 0);
        return ((r.left + r.right) / 2, r.top);
    }

    int Find(nint l)
    {
        float s = Scale;
        return Find((short)(l & 0xFFFF) / s, (short)(l >> 16 & 0xFFFF) / s);
    }

    [UnmanagedCallersOnly]
    static nint WndProc(nint h, uint msg, nint w, nint l)
    {
        try
        {
            var p = self;
            switch (msg)
            {
                case Native.WM_TIMER:
                    p.OnTimer((int)w);
                    return 0;
                case 0x2A1 when p.hidden: p.Reveal(); return 0; // WM_MOUSEHOVER: el mouse se detuvo en la barra, no solo pasó
                case 0x21: return 3; // WM_MOUSEACTIVATE: no tomar el foco
                case 0x200: // WM_MOUSEMOVE
                    if (!p.tracking)
                    {
                        var t = new Native.TRACKMOUSEEVENT { cbSize = (uint)sizeof(Native.TRACKMOUSEEVENT), flags = 3 /* salir y detenerse */, hwnd = h, hover = 120 };
                        p.tracking = Native.TrackMouseEvent(&t) != 0;
                    }
                    if ((w & 1) != 0 && p.pull != null) { p.PullTo((short)(l >> 16 & 0xFFFF) / p.Scale); return 0; }
                    if ((w & 1) != 0 && p.pressed != -1 && Math.Abs((short)l - (short)p.pressed) + Math.Abs((short)(l >> 16) - (short)(p.pressed >> 16)) > 5)
                    {
                        p.pressed = -1; // se arrastra desde cualquier punto; un clic quieto pulsa el botón
                        Native.ReleaseCapture();
                        Native.SendMessageW(h, 0xA1, 2, 0);
                        return 0;
                    }
                    if (p.hidden) return 0;
                    p.Hover(p.Find(l));
                    return 0;
                case 0x2A3:
                    p.tracking = false;
                    if (p.hidden) return 0;
                    p.Timer(Hide, HideAfter); // los 6 s cuentan desde que sale el mouse
                    p.Hover(-1);
                    return 0; // WM_MOUSELEAVE
                case 0x201: // WM_LBUTTONDOWN
                    p.pressed = l;
                    if (!p.hidden && p.Pull(p.Find(l), (short)(l >> 16 & 0xFFFF) / p.Scale)) SetCapture(h);
                    return 0;
                case 0x20A when !p.hidden: // WM_MOUSEWHEEL: llega en coordenadas de la pantalla
                    var at = new Native.POINT { x = (short)(l & 0xFFFF), y = (short)(l >> 16 & 0xFFFF) };
                    ScreenToClient(h, &at);
                    p.Wheel(p.Find(at.x / p.Scale, at.y / p.Scale), Math.Sign((short)(w >> 16 & 0xFFFF)));
                    return 0;
                case 0x102 when p.typing: p.Key((char)w); return 0; // WM_CHAR
                case 6 when (w & 0xFFFF) == 0: p.StopTyping(); return 0; // WM_ACTIVATE: se fue a otra ventana; lo escrito queda
                case 0x232: // WM_EXITSIZEMOVE
                    Native.RECT r;
                    Native.GetWindowRect(h, &r);
                    var mi = new Native.MONITORINFO { cbSize = (uint)sizeof(Native.MONITORINFO) };
                    Native.GetMonitorInfoW(Native.MonitorFromWindow(h, 2), &mi);
                    p.place = ((r.left + r.right) / 2, mi.work.top); // siempre vuelve al borde superior
                    p.Update();
                    return 0;
                case 0x7E or 0x2E0: // cambió la pantalla o su escala
                    if (msg == 0x7E) p.place = null;
                    p.Update();
                    return 0;
                case 0x215: p.Drop(); return 0; // WM_CAPTURECHANGED
                case Native.WM_LBUTTONUP:
                    if (p.pull != null)
                    {
                        bool moved = p.Drop();
                        Native.ReleaseCapture();
                        if (moved) { p.pressed = -1; return 0; }
                    }
                    if (p.hidden) { p.pressed = -1; p.Reveal(); return 0; }
                    int i = p.pressed == -1 ? -1 : p.Find(l);
                    p.pressed = -1;
                    if (i < 0) return 0;
                    p.Click(i);
                    return 0;
            }
        }
        catch (Exception e) { self?.log(e); }
        return Native.DefWindowProcW(h, msg, w, l);
    }
}
