using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace CodexDock
{
    // Use the Windows-supplied SQLite library. Never migrate, write, or checkpoint a profile database.
    internal sealed class WorkspaceSqlite : IDisposable
    {
        private const string Library = "winsqlite3.dll";
        private const int ReadOnly = 1;
        private const int Ok = 0;
        private const int Row = 100;
        private const int Done = 101;
        private IntPtr db;

        internal WorkspaceSqlite(string path)
        {
            if (sqlite3_open_v2(Utf8(path), out db, ReadOnly, IntPtr.Zero) != Ok)
            {
                Dispose();
                throw new IOException("Dock couldn't read a local Codex index.");
            }
            sqlite3_busy_timeout(db, 200);
        }

        internal List<string[]> Query(string sql, params string[] parameters)
        {
            IntPtr statement = IntPtr.Zero;
            try
            {
                Check(sqlite3_prepare_v2(db, Utf8(sql), -1, out statement, IntPtr.Zero));
                for (var i = 0; i < parameters.Length; i++)
                {
                    var value = parameters[i];
                    Check(value == null ? sqlite3_bind_null(statement, i + 1) :
                        sqlite3_bind_text(statement, i + 1, Utf8(value), -1, new IntPtr(-1)));
                }
                var result = new List<string[]>();
                var columns = sqlite3_column_count(statement);
                int status;
                while ((status = sqlite3_step(statement)) == Row)
                {
                    var row = new string[columns];
                    for (var i = 0; i < columns; i++)
                    {
                        var pointer = sqlite3_column_text(statement, i);
                        if (pointer == IntPtr.Zero) continue;
                        var bytes = new byte[sqlite3_column_bytes(statement, i)];
                        Marshal.Copy(pointer, bytes, 0, bytes.Length);
                        row[i] = Encoding.UTF8.GetString(bytes);
                    }
                    result.Add(row);
                }
                if (status != Done) Check(status);
                return result;
            }
            finally { if (statement != IntPtr.Zero) sqlite3_finalize(statement); }
        }

        private static byte[] Utf8(string value) { return Encoding.UTF8.GetBytes(value + '\0'); }
        private static void Check(int status)
        { if (status != Ok) throw new IOException("The local Codex index is busy or uses a different format (" + status + ")."); }

        public void Dispose()
        {
            if (db == IntPtr.Zero) return;
            sqlite3_close(db);
            db = IntPtr.Zero;
        }

        [DllImport(Library, CallingConvention = CallingConvention.Cdecl)] private static extern int sqlite3_open_v2(byte[] path, out IntPtr db, int flags, IntPtr vfs);
        [DllImport(Library, CallingConvention = CallingConvention.Cdecl)] private static extern int sqlite3_close(IntPtr db);
        [DllImport(Library, CallingConvention = CallingConvention.Cdecl)] private static extern int sqlite3_busy_timeout(IntPtr db, int milliseconds);
        [DllImport(Library, CallingConvention = CallingConvention.Cdecl)] private static extern int sqlite3_prepare_v2(IntPtr db, byte[] sql, int length, out IntPtr statement, IntPtr tail);
        [DllImport(Library, CallingConvention = CallingConvention.Cdecl)] private static extern int sqlite3_bind_null(IntPtr statement, int index);
        [DllImport(Library, CallingConvention = CallingConvention.Cdecl)] private static extern int sqlite3_bind_text(IntPtr statement, int index, byte[] value, int length, IntPtr destroy);
        [DllImport(Library, CallingConvention = CallingConvention.Cdecl)] private static extern int sqlite3_column_count(IntPtr statement);
        [DllImport(Library, CallingConvention = CallingConvention.Cdecl)] private static extern IntPtr sqlite3_column_text(IntPtr statement, int column);
        [DllImport(Library, CallingConvention = CallingConvention.Cdecl)] private static extern int sqlite3_column_bytes(IntPtr statement, int column);
        [DllImport(Library, CallingConvention = CallingConvention.Cdecl)] private static extern int sqlite3_step(IntPtr statement);
        [DllImport(Library, CallingConvention = CallingConvention.Cdecl)] private static extern int sqlite3_finalize(IntPtr statement);
    }
}
