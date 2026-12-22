using System.Runtime.InteropServices;

namespace Rastro;

static unsafe partial class Native
{
    public const uint WM_DESTROY = 2, WM_CLOSE = 0x10, WM_ENDSESSION = 0x16, WM_COPYDATA = 0x4A, WM_TIMER = 0x113, WM_POWERBROADCAST = 0x218,
        WM_WTSSESSION_CHANGE = 0x2B1, WM_LBUTTONUP = 0x202, WM_RBUTTONUP = 0x205, WM_APP = 0x8000;

    [StructLayout(LayoutKind.Sequential)]
    public struct MSG { public nint hwnd; public uint message; public nint wParam, lParam; public uint time; public int x, y; }

    [StructLayout(LayoutKind.Sequential)]
    public struct WNDCLASSEX
    {
        public uint cbSize, style;
        public delegate* unmanaged<nint, uint, nint, nint, nint> wndProc;
        public int clsExtra, wndExtra;
        public nint instance, icon, cursor, background;
        public char* menuName, className;
        public nint iconSm;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    public struct NOTIFYICONDATA
    {
        public uint cbSize;
        public nint hWnd;
        public uint uID, uFlags, uCallbackMessage;
        public nint hIcon;
        public fixed char szTip[128];
        public uint dwState, dwStateMask;
        public fixed char szInfo[256];
        public uint uVersion;
        public fixed char szInfoTitle[64];
        public uint dwInfoFlags;
        public Guid guidItem;
        public nint hBalloonIcon;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct LASTINPUTINFO { public uint cbSize, dwTime; }

    [StructLayout(LayoutKind.Sequential)]
    public struct POINT { public int x, y; }

    [StructLayout(LayoutKind.Sequential)]
    public struct RECT { public int left, top, right, bottom; }

    [StructLayout(LayoutKind.Sequential)]
    public struct MONITORINFO { public uint cbSize; public RECT monitor, work; public uint flags; }

    [StructLayout(LayoutKind.Sequential)]
    public struct COPYDATASTRUCT { public nint data; public uint size; public nint ptr; }

    [StructLayout(LayoutKind.Sequential)]
    public struct TRACKMOUSEEVENT { public uint cbSize, flags; public nint hwnd; public uint hover; }

    [LibraryImport("user32")] public static partial int ShowWindow(nint h, int cmd);
    [LibraryImport("user32")] public static partial int IsIconic(nint h);
    [LibraryImport("user32")] public static partial int MessageBeep(uint type);
    [LibraryImport("user32")] public static partial uint GetDpiForWindow(nint h);
    [LibraryImport("user32")] public static partial nint LoadCursorW(nint inst, nint name);
    [LibraryImport("user32")] public static partial int GetWindowRect(nint h, RECT* r);
    [LibraryImport("user32")] public static partial nint MonitorFromWindow(nint h, uint flags);
    [LibraryImport("user32")] public static partial int GetMonitorInfoW(nint m, MONITORINFO* i);
    [LibraryImport("user32")] public static partial int SystemParametersInfoW(uint a, uint b, void* p, uint c);
    [LibraryImport("user32")] public static partial int TrackMouseEvent(TRACKMOUSEEVENT* t);
    [LibraryImport("user32")] public static partial int ReleaseCapture();
    [LibraryImport("user32")] public static partial nint SendMessageW(nint h, uint m, nint w, nint l);
    [LibraryImport("user32")] public static partial nint SendMessageTimeoutW(nint h, uint m, nint w, nint l, uint flags, uint ms, nint* result);
    [LibraryImport("user32")] public static partial ushort RegisterClassExW(WNDCLASSEX* c);
    [LibraryImport("user32", StringMarshalling = StringMarshalling.Utf16)]
    public static partial nint CreateWindowExW(uint ex, string cls, string name, uint style, int x, int y, int w, int h, nint parent, nint menu, nint inst, nint p);
    [LibraryImport("user32")] public static partial nint DefWindowProcW(nint h, uint m, nint w, nint l);
    [LibraryImport("user32")] public static partial int DestroyWindow(nint h);
    [LibraryImport("user32")] public static partial int GetMessageW(MSG* m, nint h, uint a, uint b);
    [LibraryImport("user32")] public static partial nint DispatchMessageW(MSG* m);
    [LibraryImport("user32")] public static partial int TranslateMessage(MSG* m);
    [LibraryImport("user32")] public static partial int OpenClipboard(nint h);
    [LibraryImport("user32")] public static partial int CloseClipboard();
    [LibraryImport("user32")] public static partial nint GetClipboardData(uint format);
    [LibraryImport("kernel32")] public static partial nint GlobalLock(nint h);
    [LibraryImport("kernel32")] public static partial int GlobalUnlock(nint h);
    [LibraryImport("user32")] public static partial void PostQuitMessage(int code);
    [LibraryImport("user32")] public static partial int PostMessageW(nint h, uint m, nint w, nint l);
    [LibraryImport("user32", StringMarshalling = StringMarshalling.Utf16)] public static partial nint FindWindowW(string cls, string name);
    [LibraryImport("user32", StringMarshalling = StringMarshalling.Utf16)] public static partial uint RegisterWindowMessageW(string s);
    [LibraryImport("user32")] public static partial nint SetTimer(nint h, nint id, uint ms, nint fn);
    [LibraryImport("user32")] public static partial int KillTimer(nint h, nint id);
    [LibraryImport("user32")] public static partial nint SetWinEventHook(uint min, uint max, nint mod, delegate* unmanaged<nint, uint, nint, int, int, uint, uint, void> fn, uint pid, uint tid, uint flags);
    [LibraryImport("user32")] public static partial int UnhookWinEvent(nint h);
    [LibraryImport("user32")] public static partial nint GetForegroundWindow();
    [LibraryImport("user32")] public static partial uint GetWindowThreadProcessId(nint h, uint* pid);
    [LibraryImport("user32")] public static partial int GetWindowTextW(nint h, char* s, int n);
    [LibraryImport("user32")] public static partial int GetWindowTextLengthW(nint h);
    [LibraryImport("user32")] public static partial int GetClassNameW(nint h, char* s, int n);
    [LibraryImport("user32")] public static partial int IsWindowVisible(nint h);
    [LibraryImport("user32")] public static partial nint GetWindow(nint h, uint cmd);
    [LibraryImport("user32")] public static partial nint GetWindowLongPtrW(nint h, int i);
    [LibraryImport("user32")] public static partial int EnumWindows(delegate* unmanaged<nint, nint, int> fn, nint p);
    [LibraryImport("user32", StringMarshalling = StringMarshalling.Utf16)] public static partial nint FindWindowExW(nint parent, nint after, string? cls, string? name);
    [LibraryImport("user32")] public static partial int GetLastInputInfo(LASTINPUTINFO* i);
    [LibraryImport("user32")] public static partial nint LoadImageW(nint inst, nint name, uint type, int cx, int cy, uint flags);
    [LibraryImport("user32")] public static partial nint CreateIconFromResourceEx(byte* bits, uint size, int icon, uint version, int cx, int cy, uint flags);
    [LibraryImport("user32")] public static partial int GetSystemMetrics(int i);
    [LibraryImport("user32")] public static partial nint CreatePopupMenu();
    [LibraryImport("user32", StringMarshalling = StringMarshalling.Utf16)] public static partial int AppendMenuW(nint m, uint flags, nint id, string? text);
    [LibraryImport("user32")] public static partial int TrackPopupMenu(nint m, uint flags, int x, int y, int r, nint h, nint rect);
    [LibraryImport("user32")] public static partial int DestroyMenu(nint m);
    [LibraryImport("user32")] public static partial int SetForegroundWindow(nint h);
    [LibraryImport("user32")] public static partial int GetCursorPos(POINT* p);
    [LibraryImport("shell32")] public static partial int Shell_NotifyIconW(uint msg, NOTIFYICONDATA* d);
    [LibraryImport("shell32", StringMarshalling = StringMarshalling.Utf16)] public static partial nint ShellExecuteW(nint h, string verb, string file, string? args, string? dir, int show);
    [LibraryImport("dwmapi")] public static partial int DwmGetWindowAttribute(nint h, uint attr, uint* v, uint n);
    [LibraryImport("wtsapi32")] public static partial int WTSRegisterSessionNotification(nint h, uint flags);
    [LibraryImport("powrprof")] public static partial int CallNtPowerInformation(int level, nint i, uint il, uint* o, uint ol);
    [LibraryImport("kernel32")] public static partial nint GetModuleHandleW(nint name);
    [LibraryImport("kernel32")] public static partial uint GetTickCount();
    [LibraryImport("kernel32")] public static partial nint OpenProcess(uint access, int inherit, uint pid);
    [LibraryImport("kernel32")] public static partial int CloseHandle(nint h);
    [LibraryImport("kernel32")] public static partial int QueryFullProcessImageNameW(nint h, uint flags, char* s, uint* n);

    // SQLite incluido en Windows
    const string Sql = "winsqlite3";
    [LibraryImport(Sql, StringMarshalling = StringMarshalling.Utf8)] public static partial int sqlite3_open_v2(string file, nint* db, int flags, nint vfs);
    [LibraryImport(Sql)] public static partial int sqlite3_close_v2(nint db);
    [LibraryImport(Sql)] public static partial int sqlite3_busy_timeout(nint db, int ms);
    [LibraryImport(Sql, StringMarshalling = StringMarshalling.Utf8)] public static partial int sqlite3_prepare_v2(nint db, string sql, int n, nint* st, nint tail);
    [LibraryImport(Sql, StringMarshalling = StringMarshalling.Utf16)] public static partial int sqlite3_bind_text16(nint st, int i, string s, int bytes, nint free);
    [LibraryImport(Sql)] public static partial int sqlite3_bind_int64(nint st, int i, long v);
    [LibraryImport(Sql)] public static partial int sqlite3_step(nint st);
    [LibraryImport(Sql)] public static partial int sqlite3_finalize(nint st);
    [LibraryImport(Sql)] public static partial long sqlite3_column_int64(nint st, int i);
    [LibraryImport(Sql)] public static partial char* sqlite3_column_text16(nint st, int i);
    [LibraryImport(Sql)] public static partial long sqlite3_last_insert_rowid(nint db);
    [LibraryImport(Sql)] public static partial char* sqlite3_errmsg16(nint db);
}
