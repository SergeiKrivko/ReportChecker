using FluentAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using NUnit.Framework;
using ReportChecker.DataAccess;
using ReportChecker.DataAccess.Entities;
using ReportChecker.DataAccess.Repositories;
using ReportChecker.Models;

namespace Application.Tests.Repositories;

[TestFixture]
public class LlmUsageRepositoryTests
{
    private const string LatestMigration = "20261207071145_LlmModelPrices";
    private const string ExpandMigration = "20261207062955_LlmCostStorage";

    private SqliteConnection _connection = null!;
    private ReportCheckerDbContext _context = null!;
    private Guid _userId;
    private Guid _reportId;
    private Guid _modelId;

    [SetUp]
    public async Task SetUp()
    {
        _connection = new SqliteConnection("Filename=:memory:");
        await _connection.OpenAsync();
        _context = new ReportCheckerDbContext(new DbContextOptionsBuilder<ReportCheckerDbContext>()
            .UseSqlite(_connection)
            .Options);
        await _context.Database.MigrateAsync(LatestMigration);

        _userId = Guid.NewGuid();
        _reportId = Guid.NewGuid();
        _modelId = Guid.NewGuid();
        _context.Reports.Add(new ReportEntity
        {
            ReportId = _reportId,
            OwnerId = _userId,
            SourceProvider = "Local",
            Format = "Latex",
            CreatedAt = DateTime.UtcNow,
        });
        _context.LlmModels.Add(new LlmModelEntity
        {
            Id = _modelId,
            DisplayName = "Test model",
            ModelKey = "test/model",
            CreatedAt = DateTime.UtcNow,
        });
        await _context.SaveChangesAsync();
    }

    [TearDown]
    public async Task TearDown()
    {
        await _context.Database.EnsureDeletedAsync();
        await _context.DisposeAsync();
        await _connection.DisposeAsync();
    }

    [Test]
    public async Task GetTotalCostAsync_SumsMicroRubExactly()
    {
        _context.LlmUsages.AddRange(
            new LlmUsageEntity
            {
                Id = Guid.NewGuid(), ModelId = _modelId, ReportId = _reportId,
                Type = LlmUsageType.Other, FinishedAt = DateTime.UtcNow,
                InputTokens = 10, OutputTokens = 5, CostMicroRub = 1_000_000, TotalRequests = 1,
            },
            new LlmUsageEntity
            {
                Id = Guid.NewGuid(), ModelId = _modelId, ReportId = _reportId,
                Type = LlmUsageType.Other, FinishedAt = DateTime.UtcNow,
                InputTokens = 10, OutputTokens = 5, CostMicroRub = 2_500_000, TotalRequests = 1,
            });
        await _context.SaveChangesAsync();
        _context.ChangeTracker.Clear();

        var repository = new LlmUsageRepository(_context);
        var total = await repository.GetTotalCostAsync(_userId, DateTime.UtcNow.AddDays(-1));

        total.Should().Be(3.5m);
    }

    [Test]
    public async Task CreateUsageAsync_WritesExactMicroRub()
    {
        var repository = new LlmUsageRepository(_context);
        var usageId = await repository.CreateUsageAsync(new LlmUsage
        {
            ModelId = _modelId,
            ReportId = _reportId,
            Type = LlmUsageType.Check,
            FinishedAt = DateTime.UtcNow,
            InputTokens = 100,
            OutputTokens = 50,
            CostRub = 1.234567m,
            TotalRequests = 2,
        });
        _context.ChangeTracker.Clear();

        var entity = await _context.LlmUsages.SingleAsync(e => e.Id == usageId);
        entity.CostMicroRub.Should().Be(1_234_567);
        entity.InputTokens.Should().Be(100);
        entity.OutputTokens.Should().Be(50);
        entity.TotalRequests.Should().Be(2);
    }

    [Test]
    public async Task GetUsageStatisticsAsync_GroupsByModelAndReportInRubles()
    {
        _context.LlmUsages.AddRange(
            new LlmUsageEntity
            {
                Id = Guid.NewGuid(), ModelId = _modelId, ReportId = _reportId,
                Type = LlmUsageType.Other, FinishedAt = DateTime.UtcNow,
                InputTokens = 100, OutputTokens = 40, CostMicroRub = 1_000_000, TotalRequests = 1,
            },
            new LlmUsageEntity
            {
                Id = Guid.NewGuid(), ModelId = _modelId, ReportId = _reportId,
                Type = LlmUsageType.Other, FinishedAt = DateTime.UtcNow,
                InputTokens = 20, OutputTokens = 5, CostMicroRub = 250_000, TotalRequests = 3,
            });
        await _context.SaveChangesAsync();
        _context.ChangeTracker.Clear();

        var repository = new LlmUsageRepository(_context);
        var statistics = await repository.GetUsageStatisticsAsync(_userId, DateTime.UtcNow.AddDays(-1),
            DateTime.UtcNow.AddDays(1));

        statistics.Should().ContainSingle();
        statistics[0].ModelId.Should().Be(_modelId);
        statistics[0].ReportId.Should().Be(_reportId);
        statistics[0].TotalCost.Should().Be(1.25m);
        statistics[0].InputTokens.Should().Be(120);
        statistics[0].OutputTokens.Should().Be(45);
        statistics[0].TotalRequests.Should().Be(4);
    }

    [Test]
    public async Task GetTimeUsageAsync_GroupsByLocalDayAndSumsTokens()
    {
        // 10 марта по Москве: 00:00–23:59 (UTC+3, без перехода на летнее время).
        var dayStartUtc = new DateTime(2026, 3, 9, 21, 0, 0, DateTimeKind.Utc);
        var dayEndUtc = new DateTime(2026, 3, 10, 21, 0, 0, DateTimeKind.Utc);
        AddUsage(new DateTime(2026, 3, 10, 7, 0, 0, DateTimeKind.Utc), input: 10, output: 6, microRub: 1_000_000);
        AddUsage(new DateTime(2026, 3, 10, 20, 30, 0, DateTimeKind.Utc), input: 5, output: 3, microRub: 750_000);
        // 00:30 следующего дня по Москве — уже вне промежутка.
        AddUsage(new DateTime(2026, 3, 10, 21, 30, 0, DateTimeKind.Utc), input: 100, output: 100, microRub: 9_000_000);
        await _context.SaveChangesAsync();
        _context.ChangeTracker.Clear();

        var repository = new LlmUsageRepository(_context);
        var intervals = await repository.GetTimeUsageAsync(_userId, dayStartUtc, dayEndUtc,
            grain: LlmUsageIntervalGrain.Day, timeZoneId: "Europe/Moscow");

        intervals.Should().ContainSingle();
        intervals[0].StartTime.Should().Be(dayStartUtc);
        intervals[0].EndTime.Should().Be(dayEndUtc);
        intervals[0].InputTokens.Should().Be(15);
        intervals[0].OutputTokens.Should().Be(9);
        intervals[0].TotalCost.Should().Be(1.75m);
        intervals[0].TotalRequests.Should().Be(2);
    }

    [Test]
    public async Task GetTimeUsageAsync_GroupsByWeekFromMonday()
    {
        // 4 марта 2026 — среда; столбцы должны начинаться с понедельника 2 марта.
        var rangeStartUtc = new DateTime(2026, 3, 3, 21, 0, 0, DateTimeKind.Utc);
        var rangeEndUtc = new DateTime(2026, 3, 15, 21, 0, 0, DateTimeKind.Utc);
        AddUsage(new DateTime(2026, 3, 4, 7, 0, 0, DateTimeKind.Utc), input: 10, output: 2, microRub: 500_000);
        AddUsage(new DateTime(2026, 3, 8, 20, 0, 0, DateTimeKind.Utc), input: 20, output: 4, microRub: 500_000);
        AddUsage(new DateTime(2026, 3, 8, 21, 10, 0, DateTimeKind.Utc), input: 70, output: 30, microRub: 2_000_000);
        await _context.SaveChangesAsync();
        _context.ChangeTracker.Clear();

        var repository = new LlmUsageRepository(_context);
        var intervals = await repository.GetTimeUsageAsync(_userId, rangeStartUtc, rangeEndUtc,
            grain: LlmUsageIntervalGrain.Week, timeZoneId: "Europe/Moscow");

        intervals.Should().HaveCount(2);
        intervals[0].StartTime.Should().Be(new DateTime(2026, 3, 1, 21, 0, 0, DateTimeKind.Utc));
        intervals[0].InputTokens.Should().Be(30);
        intervals[0].TotalCost.Should().Be(1m);
        intervals[1].StartTime.Should().Be(new DateTime(2026, 3, 8, 21, 0, 0, DateTimeKind.Utc));
        intervals[1].InputTokens.Should().Be(70);
        intervals[1].OutputTokens.Should().Be(30);
    }

    [Test]
    public async Task GetTimeUsageAsync_ResolvesHourGrainForSingleDay()
    {
        var dayStartUtc = new DateTime(2026, 3, 9, 21, 0, 0, DateTimeKind.Utc);
        var dayEndUtc = new DateTime(2026, 3, 10, 21, 0, 0, DateTimeKind.Utc);
        // 14:30 по Москве — четырнадцатый час суток.
        AddUsage(new DateTime(2026, 3, 10, 11, 30, 0, DateTimeKind.Utc), input: 12, output: 8, microRub: 400_000);
        await _context.SaveChangesAsync();
        _context.ChangeTracker.Clear();

        var repository = new LlmUsageRepository(_context);
        var intervals = await repository.GetTimeUsageAsync(_userId, dayStartUtc, dayEndUtc,
            timeZoneId: "Europe/Moscow");

        intervals.Should().HaveCount(24);
        intervals[0].StartTime.Should().Be(dayStartUtc);
        intervals[14].StartTime.Should().Be(new DateTime(2026, 3, 10, 11, 0, 0, DateTimeKind.Utc));
        intervals[14].InputTokens.Should().Be(12);
        intervals.Take(14).Should().OnlyContain(e => e.InputTokens == 0 && e.TotalCost == 0);
    }

    [Test]
    public async Task SubscriptionPlanRepository_StoresCostLimitInMicroRub()
    {
        var plans = new SubscriptionPlanRepository(_context);
        var planId = await plans.CreatePlanAsync("Go", null, 40m, 10, false);
        _context.ChangeTracker.Clear();

        var created = await _context.SubscriptionPlans.SingleAsync(e => e.Id == planId);
        created.CostLimitMicroRub.Should().Be(40_000_000);

        (await plans.UpdatePlanAsync(planId, "Go", null, 55.5m, 10, false)).Should().BeTrue();
        _context.ChangeTracker.Clear();

        var updated = await _context.SubscriptionPlans.SingleAsync(e => e.Id == planId);
        updated.CostLimitMicroRub.Should().Be(55_500_000);
    }

    [Test]
    public async Task Schema_AfterContractMigration_HasNoLegacyColumns()
    {
        var usageColumns = await ReadColumnNamesAsync("LlmUsages");
        var planColumns = await ReadColumnNamesAsync("SubscriptionPlans");

        usageColumns.Should().Contain("CostMicroRub").And.NotContain("TotalTokens");
        planColumns.Should().Contain("CostLimitMicroRub").And.NotContain("TokensLimit");
    }

    [Test]
    public async Task Migration_ContractBackfillsCostFromLegacyUnitsAndDropsColumns()
    {
        await using var connection = new SqliteConnection("Filename=:memory:");
        await connection.OpenAsync();
        await using var context = new ReportCheckerDbContext(new DbContextOptionsBuilder<ReportCheckerDbContext>()
            .UseSqlite(connection)
            .Options);

        var reportId = Guid.NewGuid();
        var modelId = Guid.NewGuid();
        var usageId = Guid.NewGuid();
        var planId = Guid.NewGuid();

        // Схема фазы 1 (расширение), затем данные «как их пишет старый образ API»:
        // деньги только в исторических единицах, CostMicroRub ещё NULL.
        await context.Database.MigrateAsync(ExpandMigration);
        context.Reports.Add(new ReportEntity
        {
            ReportId = reportId,
            OwnerId = Guid.NewGuid(),
            SourceProvider = "Local",
            Format = "Latex",
            CreatedAt = DateTime.UtcNow,
        });
        // Модель вставляем сырым SQL: EF-модель уже содержит колонки фазы 3, которых на этом
        // шаге миграций ещё нет.
        await context.Database.ExecuteSqlRawAsync("""
            INSERT INTO "LlmModels" ("Id", "DisplayName", "ModelKey", "InputCoefficient", "OutputCoefficient",
                                     "DefaultReasoningLevel", "IsRecommended", "CreatedAt", "DeletedAt")
            VALUES ({0}, 'Test model', 'test/model', 1, 1, 0, 0, {1}, NULL)
            """, modelId, DateTime.UtcNow);
        await context.SaveChangesAsync();
        context.ChangeTracker.Clear();
        await context.Database.ExecuteSqlRawAsync("""
            INSERT INTO "SubscriptionPlans" ("Id", "Name", "Description", "TokensLimit", "ReportsLimit", "IsHidden", "CreatedAt", "DeletedAt")
            VALUES ({0}, 'Go', NULL, 400000, 10, 0, {1}, NULL)
            """, planId, DateTime.UtcNow);
        await context.Database.ExecuteSqlRawAsync("""
            INSERT INTO "LlmUsages" ("Id", "ModelId", "ReportId", "Type", "FinishedAt", "InputTokens", "OutputTokens", "TotalTokens", "TotalRequests", "CostMicroRub")
            VALUES ({0}, {1}, {2}, 0, {3}, 10, 5, 576789, 1, NULL)
            """, usageId, modelId, reportId, DateTime.UtcNow);

        await context.Database.MigrateAsync(LatestMigration);
        context.ChangeTracker.Clear();

        var usage = await context.LlmUsages.SingleAsync(e => e.Id == usageId);
        usage.CostMicroRub.Should().Be(57_678_900);

        var plan = await context.SubscriptionPlans.SingleAsync(e => e.Id == planId);
        plan.CostLimitMicroRub.Should().Be(40_000_000);

        (await ReadColumnNamesAsync("LlmUsages", connection)).Should().NotContain("TotalTokens");
        (await ReadColumnNamesAsync("SubscriptionPlans", connection)).Should().NotContain("TokensLimit");
    }

    private void AddUsage(DateTime finishedAt, int input, int output, long microRub, int requests = 1)
    {
        _context.LlmUsages.Add(new LlmUsageEntity
        {
            Id = Guid.NewGuid(),
            ModelId = _modelId,
            ReportId = _reportId,
            Type = LlmUsageType.Other,
            FinishedAt = finishedAt,
            InputTokens = input,
            OutputTokens = output,
            CostMicroRub = microRub,
            TotalRequests = requests,
        });
    }

    private async Task<List<string>> ReadColumnNamesAsync(string table, SqliteConnection? connection = null)
    {
        var conn = connection ?? _connection;
        await using var command = conn.CreateCommand();
        command.CommandText = $"SELECT name FROM pragma_table_info('{table}')";
        var columns = new List<string>();
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync())
            columns.Add(reader.GetString(0));
        return columns;
    }
}
