using KyberDash.Application;
using KyberDash.Application.Tests.Fakes;
using KyberDash.Contracts.Repositories;
using KyberDash.Contracts.Services;
using KyberDash.Data.Repositories;
using KyberDash.Data.Tests.Repositories;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace KyberDash.Data.Tests;

/// <summary>
/// Which store <see cref="ServiceCollectionExtensions.AddDashDataServices"/> opens, checked without disk
/// access: the database comes from a substitute <see cref="StoreDatabaseFactory"/>.
/// </summary>
public sealed class ServiceCollectionStoreWiringTests
{
    [Fact]
    public void AddDashDataServices_ReadsOnlyFromTheDatabaseTheLifecycleOpened()
    {
        DashOptions options = new() { DatabasePath = Path.Combine("wiring", "opened.db") };
        FakeRelationalStoreFileSystem files = new();
        ScriptedStoreDatabase hosts = new(Path.Combine("wiring", "unopened.db"), files);
        ScriptedStoreDatabase opened = new(options.DatabasePath, files);
        ServiceCollection services = new();
        services.AddSingleton<IStoreDatabase>(hosts);
        using ServiceProvider provider = BuildScriptedProvider(services, options, opened, files);

        Assert.Same(opened, provider.GetRequiredService<IStoreDatabase>());
        Assert.Empty(hosts.ExecutedSql);
    }

    [Fact]
    public void ResolvingOnlyTheReaderCreatesAMissingStore()
    {
        DashOptions options = new() { DatabasePath = Path.Combine("wiring", "reader-only", "canon.db") };
        FakeRelationalStoreFileSystem files = new();
        ScriptedStoreDatabase database = new(options.DatabasePath, files);
        using ServiceProvider provider = BuildScriptedProvider(new ServiceCollection(), options, database, files);

        Assert.Empty(provider.GetRequiredService<IRelationalStoreReader>().Harnesses());

        Assert.Contains(database.ExecutedSql, static sql => sql.Contains("INSERT OR IGNORE INTO store_state", StringComparison.Ordinal));
        Assert.Null(provider.GetRequiredService<IStoreMaintenance>().LastRebuildInfo);
    }

    [Fact]
    public void ResolvingOnlyTheReaderRebuildsAnOlderStoreAndArmsOneReimport()
    {
        DashOptions options = new() { DatabasePath = Path.Combine("wiring", "older.db") };
        FakeRelationalStoreFileSystem files = FakeRelationalStoreFileSystem.WithDatabaseSet(options.DatabasePath);
        ScriptedStoreDatabase older = new(options.DatabasePath, files);
        older.EnqueueResponse("store_state");
        older.EnqueueResponse("24\t5");
        using ServiceProvider provider = BuildScriptedProvider(new ServiceCollection(), options, older, files);

        Assert.Empty(provider.GetRequiredService<IRelationalStoreReader>().Harnesses());

        IStoreMaintenance maintenance = provider.GetRequiredService<IStoreMaintenance>();
        Assert.Equal(Path.GetFullPath(options.DatabasePath), maintenance.DatabasePath);
        Assert.Equal(24, maintenance.LastRebuildInfo?.OldSchemaVersion);
        Assert.True(maintenance.TryTakePendingRebuildReingest());
        Assert.False(maintenance.TryTakePendingRebuildReingest());
    }

    [Fact]
    public void OperatorServicesOpenNoStoreFileWhenTheHostBringsItsOwnStore()
    {
        DashOptions options = new()
        {
            DatabasePath = Path.Combine("wiring", "unused", "canon.db"),
            StateDirectory = Path.Combine("wiring", "own-store-state"),
        };
        InMemoryRelationalStore customStore = new();
        ServiceCollection services = RefusingToOpenAStore();
        services.AddSingleton<IOperationalStore>(customStore);
        services.AddSingleton<ITextRetentionStore>(customStore);
        services.AddSingleton<IRelationalStoreReader>(customStore);
        services.AddSingleton<IRelationalStoreWriter>(customStore);
        services.AddSingleton<IProjectionStore>(customStore);
        services.AddSingleton<IRequestContentStore>(customStore);
        using ServiceProvider provider = services.AddDashApplication(options).BuildServiceProvider();

        Assert.False(provider.GetRequiredService<IDoctorService>().RunVacuum());
        Assert.Empty(provider.GetRequiredService<IDoctorService>().RunDiagnostics().DatabasePath);
        Assert.NotNull(provider.GetRequiredService<IJobSchedulerService>());
    }

    [Fact]
    public void NarrowReadersAnswerFromTheHostsWideReader()
    {
        DashOptions options = new() { DatabasePath = Path.Combine("wiring", "unused-reader", "canon.db") };
        InMemoryRelationalStore hostReader = new();
        InMemoryRelationalStore hostToolReader = new();
        ServiceCollection services = RefusingToOpenAStore();
        services.AddSingleton<IRelationalStoreReader>(hostReader);
        services.AddSingleton<ISessionToolReader>(hostToolReader);
        using ServiceProvider provider = services.AddDashDataServices(options).BuildServiceProvider();

        Assert.Same(hostReader, provider.GetRequiredService<ISessionRecordReader>());
        Assert.Same(hostReader, provider.GetRequiredService<IRecordDetailReader>());
        Assert.Same(hostReader, provider.GetRequiredService<IStoredFieldsReader>());
        Assert.Same(hostReader, provider.GetRequiredService<ISessionSectionReader>());
        Assert.Same(hostReader, provider.GetRequiredService<ISessionFigureReader>());
        Assert.Same(hostReader, provider.GetRequiredService<IModelUsageReader>());
        Assert.Same(hostToolReader, provider.GetRequiredService<ISessionToolReader>());
    }

    private static ServiceProvider BuildScriptedProvider(
        ServiceCollection services,
        DashOptions options,
        ScriptedStoreDatabase database,
        FakeRelationalStoreFileSystem files)
    {
        services.AddSingleton<IRelationalStoreFileSystem>(files);
        services.AddSingleton<StoreDatabaseFactory>((path, _, _) =>
        {
            Assert.Equal(database.DatabasePath, Path.GetFullPath(path));
            return database;
        });
        return services.AddDashDataServices(options).BuildServiceProvider();
    }

    private static ServiceCollection RefusingToOpenAStore()
    {
        ServiceCollection services = new();
        services.AddSingleton<IRelationalStoreFileSystem>(new FakeRelationalStoreFileSystem());
        services.AddSingleton<StoreDatabaseFactory>(static (path, _, _) =>
            throw new InvalidOperationException($"The built-in store was opened at '{path}'."));
        return services;
    }
}
