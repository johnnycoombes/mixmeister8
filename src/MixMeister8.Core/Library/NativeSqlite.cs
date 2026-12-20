using System.Reflection;
using System.Runtime.InteropServices;

namespace MixMeister8.Core.Library;

/// <summary>
/// Minimal zero-dependency SQLite3 P/Invoke binding.
/// Uses built-in Windows winsqlite3.dll (Windows 10 1803+ / Windows 11) and libsqlite3.so.0 on Linux.
/// </summary>
internal static class NativeSqlite
{
    private const string LogicalName = "mm8_sqlite3";

    public const int SQLITE_OK = 0;
    public const int SQLITE_ROW = 100;
    public const int SQLITE_DONE = 101;
    public const int SQLITE_NULL = 5;
    public const int SQLITE_OPEN_READONLY = 0x00000001;
    public const int SQLITE_OPEN_READWRITE = 0x00000002;

    static NativeSqlite()
    {
        NativeLibrary.SetDllImportResolver(typeof(NativeSqlite).Assembly, ResolveSqlite);
    }

    private static nint ResolveSqlite(string libraryName, Assembly assembly, DllImportSearchPath? searchPath)
    {
        if (libraryName != LogicalName) return 0;
        if (OperatingSystem.IsWindows())
        {
            if (NativeLibrary.TryLoad("winsqlite3.dll", assembly, DllImportSearchPath.System32, out nint h)) return h;
            if (NativeLibrary.TryLoad("sqlite3.dll", assembly, searchPath, out h)) return h;
        }
        else
        {
            if (NativeLibrary.TryLoad("libsqlite3.so.0", assembly, searchPath, out nint h)) return h;
            if (NativeLibrary.TryLoad("libsqlite3.so", assembly, searchPath, out h)) return h;
        }
        return 0;
    }

    [DllImport(LogicalName, CallingConvention = CallingConvention.Cdecl)]
    public static extern int sqlite3_open_v2([MarshalAs(UnmanagedType.LPUTF8Str)] string filename, out nint db, int flags, nint vfs);

    [DllImport(LogicalName, CallingConvention = CallingConvention.Cdecl)]
    public static extern int sqlite3_close(nint db);

    [DllImport(LogicalName, CallingConvention = CallingConvention.Cdecl)]
    public static extern int sqlite3_exec(nint db, [MarshalAs(UnmanagedType.LPUTF8Str)] string sql, nint cb, nint arg, out nint errmsg);

    [DllImport(LogicalName, CallingConvention = CallingConvention.Cdecl)]
    public static extern void sqlite3_free(nint ptr);

    [DllImport(LogicalName, CallingConvention = CallingConvention.Cdecl)]
    public static extern nint sqlite3_errmsg(nint db);

    [DllImport(LogicalName, CallingConvention = CallingConvention.Cdecl)]
    public static extern int sqlite3_prepare_v2(nint db, [MarshalAs(UnmanagedType.LPUTF8Str)] string sql, int nByte, out nint stmt, out nint tail);

    [DllImport(LogicalName, CallingConvention = CallingConvention.Cdecl)]
    public static extern int sqlite3_step(nint stmt);

    [DllImport(LogicalName, CallingConvention = CallingConvention.Cdecl)]
    public static extern int sqlite3_finalize(nint stmt);

    [DllImport(LogicalName, CallingConvention = CallingConvention.Cdecl)]
    public static extern int sqlite3_column_type(nint stmt, int iCol);

    [DllImport(LogicalName, CallingConvention = CallingConvention.Cdecl)]
    public static extern int sqlite3_column_int(nint stmt, int iCol);

    [DllImport(LogicalName, CallingConvention = CallingConvention.Cdecl)]
    public static extern long sqlite3_column_int64(nint stmt, int iCol);

    [DllImport(LogicalName, CallingConvention = CallingConvention.Cdecl)]
    public static extern double sqlite3_column_double(nint stmt, int iCol);

    [DllImport(LogicalName, CallingConvention = CallingConvention.Cdecl)]
    public static extern nint sqlite3_column_text(nint stmt, int iCol);

    [DllImport(LogicalName, CallingConvention = CallingConvention.Cdecl)]
    public static extern nint sqlite3_column_blob(nint stmt, int iCol);

    [DllImport(LogicalName, CallingConvention = CallingConvention.Cdecl)]
    public static extern int sqlite3_column_bytes(nint stmt, int iCol);

    public static string ColumnText(nint stmt, int col)
    {
        nint p = sqlite3_column_text(stmt, col);
        return p == 0 ? "" : (Marshal.PtrToStringUTF8(p) ?? "");
    }

    public static string ErrorMessage(nint db)
    {
        nint p = sqlite3_errmsg(db);
        return p == 0 ? "SQLite error" : (Marshal.PtrToStringUTF8(p) ?? "SQLite error");
    }
}
