using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using PristonTale.Application.Settings;
using PristonTale.Persistence.Abstractions;
using PristonTale.Persistence.Abstractions.Settings;
using PristonTale.Persistence.Sqlite;

namespace PristonTale.Tests;

internal static class SqliteThreadTests
{
    public static IEnumerable<(string, Func<Task>)> Cases()
    {
        yield return ("SQLite calls run on their read or write thread, in the caller's context, and the caller continues on the thread pool", LanesAsync);
        yield return ("writes behind the database's lock wait on the write thread while reads go on", LockAsync);
    }

    private static readonly AsyncLocal<string?> Flowed = new();

    private static async Task LanesAsync()
    {
        var traced = (ITraced)SqliteRepositoryProxy.Wrap(typeof(ITraced), new Traced());
        await Task.Run(async () =>
        {
            Flowed.Value = "caller";
            var (read, readContext) = await traced.ReadAsync();
            Assert.True(read?.StartsWith("SQLite read", StringComparison.Ordinal) == true && readContext == "caller" && Thread.CurrentThread.IsThreadPoolThread,
                $"a read ran on {read} with {readContext}, or returned off the thread pool");
            var (write, _) = await traced.WriteAsync();
            Assert.True(write?.StartsWith("SQLite write", StringComparison.Ordinal) == true && Thread.CurrentThread.IsThreadPoolThread,
                $"a write ran on {write}, or returned off the thread pool");
        });

        // A write held on the write thread holds back the next write, not the reads.
        using var gate = new ManualResetEventSlim();
        var held = traced.HoldAsync(gate);
        var queued = traced.WriteAsync();
        var (beside, _) = await traced.ReadAsync().WaitAsync(TimeSpan.FromSeconds(5));
        Assert.True(beside is not null && !held.IsCompleted && !queued.IsCompleted, "a read waited for a held write, or the writes did not queue");
        gate.Set();
        await Task.WhenAll(held, queued).WaitAsync(TimeSpan.FromSeconds(5));

        var many = await Assert.ThrowsAsync<InvalidDataException>(() => traced.FailManyAsync(), "a failed call did not fail");
        Assert.True(traced.FailManyAsync().ContinueWith(static task => task.Exception!.InnerExceptions.Count).Result == 2 && many.Message == "first",
            "a call failing twice lost one of its failures");
        Assert.True(traced.CancelAsync(new CancellationToken(true)).ContinueWith(static task => task.IsCanceled).Result,
            "a call cancelled before it ran was not cancelled");
        await Assert.ThrowsAsync<InvalidOperationException>(() => traced.NothingAsync(), "a method returning no task did not fail its call");
        await traced.ReadAsync().WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Throws<InvalidOperationException>(() => SqliteRepositoryProxy.Wrap(typeof(ISynchronous), new Synchronous()),
            "a repository method that returns no task was accepted");
        Assert.Throws<InvalidOperationException>(() => SqliteRepositoryProxy.Wrap(typeof(IByReference), new ByReference()),
            "a repository method with an out parameter was accepted");
    }

    private static async Task LockAsync()
    {
        var directory = Path.Combine(Path.GetTempPath(), $"priston-sqlite-threads-{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, "threads.db");
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddPristonSqlite(path);
        try
        {
            await using var provider = services.BuildServiceProvider();
            await provider.GetRequiredService<IDatabaseMigrator>().MigrateAsync();
            var repository = provider.GetRequiredService<IServerSettingsRepository>();
            await Task.Run(async () =>
            {
                await repository.SeedAsync(ServerSettingCatalog.Seeds);
                Assert.True(Thread.CurrentThread.IsThreadPoolThread, "a repository call left its caller off the thread pool");
            });

            Task<bool>[] writes;
            await using (var holder = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Pooling = false }.ToString()))
            {
                await holder.OpenAsync();
                await using (var begin = holder.CreateCommand())
                {
                    begin.CommandText = "BEGIN IMMEDIATE";
                    await begin.ExecuteNonQueryAsync();
                }

                writes = Enumerable.Range(0, 3).Select(_ => repository.SetAsync("experience.multiplier", "2")).ToArray();
                try
                {
                    var rows = await repository.LoadAsync().WaitAsync(TimeSpan.FromSeconds(5));
                    Assert.True(rows.Count > 0 && writes.All(static write => !write.IsCompleted), "a read waited behind the writes held by the lock");
                }
                finally
                {
                    await using var commit = holder.CreateCommand();
                    commit.CommandText = "COMMIT";
                    await commit.ExecuteNonQueryAsync();
                }
            }

            Assert.True((await Task.WhenAll(writes)).All(static written => written), "the writes behind the lock were lost");
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            Directory.Delete(directory, true);
        }
    }

    public interface ITraced
    {
        [DatabaseRead]
        Task<(string? Thread, string? Context)> ReadAsync();

        Task<(string? Thread, string? Context)> WriteAsync();

        Task HoldAsync(ManualResetEventSlim gate);

        Task FailManyAsync();

        Task<int> CancelAsync(CancellationToken ct);

        Task<int> NothingAsync();
    }

    private sealed class Traced : ITraced
    {
        public Task<(string? Thread, string? Context)> ReadAsync() => Task.FromResult((Thread.CurrentThread.Name, Flowed.Value));

        public Task<(string? Thread, string? Context)> WriteAsync() => Task.FromResult((Thread.CurrentThread.Name, Flowed.Value));

        public Task HoldAsync(ManualResetEventSlim gate)
        {
            gate.Wait();
            return Task.CompletedTask;
        }

        public Task FailManyAsync() => Task.WhenAll(Task.FromException(new InvalidDataException("first")), Task.FromException(new InvalidDataException("second")));

        public Task<int> CancelAsync(CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            return Task.FromResult(0);
        }

        public Task<int> NothingAsync() => null!;
    }

    public interface ISynchronous
    {
        int Count();
    }

    private sealed class Synchronous : ISynchronous
    {
        public int Count() => 0;
    }

    public interface IByReference
    {
        Task FindAsync(out int count);
    }

    private sealed class ByReference : IByReference
    {
        public Task FindAsync(out int count)
        {
            count = 0;
            return Task.CompletedTask;
        }
    }
}
