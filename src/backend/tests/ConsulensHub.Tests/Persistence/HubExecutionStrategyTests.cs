using ConsulensHub.Core.Persistence;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace ConsulensHub.Tests.Persistence;

/// <summary>
/// The Hub's retrying strategy must let code save inside a transaction it opened itself (HubDbContext.SaveChangesAsync does, for a change and
/// its automation event): EF's own retrying strategy refuses that, which broke the AC import and case creation on SQL Server.
/// </summary>
public sealed class HubExecutionStrategyTests : IDisposable
{
    private readonly SqliteConnection _connection = new("Data Source=:memory:");

    public HubExecutionStrategyTests() => _connection.Open();

    public void Dispose() => _connection.Dispose();

    private sealed class Row
    {
        public int Id { get; set; }
        public string Name { get; set; } = "";
    }

    private sealed class TestContext(DbContextOptions<TestContext> options) : DbContext(options)
    {
        public DbSet<Row> Rows => Set<Row>();
    }

    private TestContext Create(Func<ExecutionStrategyDependencies, IExecutionStrategy> strategy)
    {
        var db = new TestContext(new DbContextOptionsBuilder<TestContext>()
            .UseSqlite(_connection, o => o.ExecutionStrategy(strategy)).Options);
        db.Database.EnsureCreated();
        return db;
    }

    [Fact]
    public async Task Saves_inside_a_user_transaction()
    {
        await using var db = Create(d => new HubExecutionStrategy(d));
        await using (var tx = await db.Database.BeginTransactionAsync())
        {
            db.Rows.Add(new Row { Name = "a" });
            await db.SaveChangesAsync();
            db.Rows.Add(new Row { Name = "b" });
            await db.SaveChangesAsync();
            await tx.CommitAsync();
        }
        Assert.Equal(2, await db.Rows.CountAsync());
    }

    [Fact]
    public async Task Ef_retrying_strategy_refuses_the_same_save()
    {
        // Shows the test above exercises the real failure, not a provider quirk.
        await using var db = Create(d => new SqlServerRetryingExecutionStrategy(d));
        await using var tx = await db.Database.BeginTransactionAsync();
        db.Rows.Add(new Row { Name = "a" });
        await Assert.ThrowsAsync<InvalidOperationException>(() => db.SaveChangesAsync());
    }

    [Fact]
    public async Task Still_saves_outside_a_transaction()
    {
        await using var db = Create(d => new HubExecutionStrategy(d));
        db.Rows.Add(new Row { Name = "a" });
        await db.SaveChangesAsync();
        Assert.Equal(1, await db.Rows.CountAsync());
    }
}
