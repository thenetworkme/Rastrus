using System.Runtime.InteropServices;

namespace Rastro;

static unsafe partial class Native
{
#if LINUX
    const string Sql = "libsqlite3.so.0";
#else
    const string Sql = "winsqlite3"; // incluido en Windows
#endif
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
