using KyberDash.Core.Exceptions;
using SQLitePCL;

namespace KyberDash.Core.Repositories;

/// <summary>Registers the system SQLite library with <c>Microsoft.Data.Sqlite</c> once per process.</summary>
/// <remarks>
/// <c>Microsoft.Data.Sqlite.Core</c> ships no native SQLite, so every in-process reader and writer
/// (the canonical store and the harness SQLite readers alike) must register a provider for the
/// operating system's own library before opening a connection. Windows names that library
/// <c>winsqlite3</c>; it has no <c>sqlite3</c>, and asking for one loads whatever another program
/// left on the path. One shared gate keeps the registration to a single call however many of them
/// start first.
/// </remarks>
public static class SqliteProvider
{
    private static readonly Lock Gate = new();
    private static volatile bool initialized;

    /// <summary>Ensures the system SQLite library provider is registered once.</summary>
    /// <exception cref="SqliteExecutionException">The system SQLite library cannot be loaded.</exception>
    public static void EnsureInitialized()
    {
        if (initialized) return;
        lock (Gate)
        {
            if (initialized) return;
            try
            {
                raw.SetProvider(OperatingSystem.IsWindows()
                    ? new SQLite3Provider_winsqlite3()
                    : new SQLite3Provider_sqlite3());
                initialized = true;
            }
            catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or TypeInitializationException or InvalidOperationException or BadImageFormatException)
            {
                throw new SqliteExecutionException("The system SQLite library is unavailable.", ex);
            }
        }
    }
}
