using BiSheng.Client.Core.Data;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace BiSheng.Latte.Tests.Services;

/// <summary>
/// 本地库迁移：迁移类随 LocalDbContext 位于 BiSheng.Client.Core，
/// 须能被 EF 发现并在空库上完整执行（防止程序集拆分后迁移丢失、启动时建库失败）。
/// </summary>
public sealed class LocalDbMigrationTests : IDisposable
{
    private readonly SqliteConnection _connection;

    public LocalDbMigrationTests()
    {
        _connection = new SqliteConnection("DataSource=:memory:");
        _connection.Open();
        LocalDbContext.TestConnection = _connection;
    }

    /// <summary>空库执行迁移后，全部迁移均已应用且核心表存在</summary>
    [Fact]
    public async Task ApplyAsync_OnEmptyDatabase_AppliesAllMigrationsFromCoreAssembly()
    {
        await using var db = new LocalDbContext();

        var known = db.Database.GetMigrations().ToList();
        Assert.Contains(MigrationIds.Initial, known);

        await DatabaseMigration.ApplyAsync(db, MigrationIds.Initial);

        var applied = (await db.Database.GetAppliedMigrationsAsync()).ToList();
        Assert.Equal(known, applied);

        // 迁移后的表结构应能承载实体查询
        Assert.Equal(0, await db.Notes.CountAsync());
        Assert.Equal(0, await db.PendingChanges.CountAsync());
    }

    public void Dispose()
    {
        LocalDbContext.TestConnection = null;
        _connection.Dispose();
    }
}
