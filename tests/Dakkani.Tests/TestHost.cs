using Dakkani.Application.Abstractions;
using Dakkani.Infrastructure;
using Microsoft.Extensions.DependencyInjection;

namespace Dakkani.Tests;

/// <summary>
/// Provides an isolated temporary SQLite environment per test class/method so tests
/// never pollute user data or each other.
/// </summary>
public sealed class TestHost : IAsyncDisposable
{
    public string TempRoot { get; }
    public ServiceProvider Services { get; }

    private TestHost(string tempRoot, ServiceProvider services)
    {
        TempRoot = tempRoot;
        Services = services;
    }

    public static async Task<TestHost> CreateAsync()
    {
        var tempRoot = Path.Combine(Path.GetTempPath(), "dakkani_tests_" + Guid.NewGuid().ToString("N"));
        var sc = new ServiceCollection();
        sc.AddDakkaniServices(tempRoot);
        var provider = sc.BuildServiceProvider();

        var init = provider.GetRequiredService<IDatabaseInitializer>();
        await init.InitializeAsync();

        return new TestHost(tempRoot, provider);
    }

    public ValueTask DisposeAsync()
    {
        Services.Dispose();
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        try
        {
            if (Directory.Exists(TempRoot))
                Directory.Delete(TempRoot, recursive: true);
        }
        catch
        {
            // Ignore temp cleanup locks on aggressive parallel runs.
        }
        return ValueTask.CompletedTask;
    }
}
