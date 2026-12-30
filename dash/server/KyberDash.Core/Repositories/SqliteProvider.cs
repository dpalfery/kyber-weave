using KyberDash.Core.Exceptions;
using Microsoft.Data.Sqlite;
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

    // The engine's reads use window functions.
    private const int MinimumLibraryVersion = 3_025_000;

    /// <summary>Ensures the system SQLite library provider is registered once.</summary>
    /// <exception cref="SqliteExecutionException">
    /// The system SQLite library cannot be loaded, is older than 3.25, or has no JSON functions.
    /// </exception>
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
                RequireSupportedVersion(raw.sqlite3_libversion_number());
                RequireJsonFunctions();
                initialized = true;
            }
            catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or TypeInitializationException or InvalidOperationException or BadImageFormatException)
            {
                throw new SqliteExecutionException("The system SQLite library is unavailable.", ex);
            }
        }
    }

    internal static void RequireSupportedVersion(int libraryVersion)
    {
        if (libraryVersion < MinimumLibraryVersion)
        {
            throw new SqliteExecutionException(
                $"KyberDash needs SQLite 3.25 or newer; the system library is {libraryVersion / 1_000_000}.{libraryVersion / 1_000 % 1_000}.");
        }
    }

    // Built in since SQLite 3.38, and a compile-time option before that, so no version number settles it.
    private static void RequireJsonFunctions()
    {
        try
        {
            using SqliteConnection connection = new("Data Source=:memory:;Pooling=False");
            connection.Open();
            using SqliteCommand command = connection.CreateCommand();
            command.CommandText = "SELECT count(*) FROM json_each('[1]');";
            command.ExecuteScalar();
        }
        catch (SqliteException ex)
        {
            throw new SqliteExecutionException("The system SQLite library lacks the JSON functions KyberDash needs.", ex);
        }
    }
}
