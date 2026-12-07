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
    private const string LatestMigration = "20261207062955_LlmCostStorage";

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
    public async Task GetTotalCostAsync_ReadsLegacyRowsThroughFallback()
    {
        _context.LlmUsages.AddRange(
            // Строка, записанная старым образом: CostMicroRub ещё NULL, деньги лежат в TotalTokens.
            new LlmUsageEntity
            {
                Id = Guid.NewGuid(), ModelId = _modelId, ReportId = _reportId,
                Type = LlmUsageType.Other, FinishedAt = DateTime.UtcNow,
                InputTokens = 10, OutputTokens = 5, TotalTokens = 1234, TotalRequests = 1,
            },
            // Строка, записанная новым образом: 2,5 ₽.
            new LlmUsageEntity
            {
                Id = Guid.NewGuid(), ModelId = _modelId, ReportId = _reportId,
                Type = LlmUsageType.Other, FinishedAt = DateTime.UtcNow,
                InputTokens = 10, OutputTokens = 5, TotalTokens = 25000, TotalRequests = 1,
                CostMicroRub = 2_500_000,
            });
        await _context.SaveChangesAsync();
        _context.ChangeTracker.Clear();

        var repository = new LlmUsageRepository(_context);
        var total = await repository.GetTotalCostAsync(_userId, DateTime.UtcNow.AddDays(-1));

        total.Should().Be(0.1234m + 2.5m);
    }

    [Test]
    public async Task CreateUsageAsync_WritesBothLegacyAndCostColumns()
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
        entity.TotalTokens.Should().Be(12_345);
        entity.InputTokens.Should().Be(100);
        entity.OutputTokens.Should().Be(50);
    }

    [Test]
    public async Task GetUsageStatisticsAsync_GroupsByModelAndReportInRubles()
    {
        _context.LlmUsages.AddRange(
            new LlmUsageEntity
            {
                Id = Guid.NewGuid(), ModelId = _modelId, ReportId = _reportId,
                Type = LlmUsageType.Other, FinishedAt = DateTime.UtcNow,
                CostMicroRub = 1_000_000, TotalTokens = 10000, TotalRequests = 1,
            },
            new LlmUsageEntity
            {
                Id = Guid.NewGuid(), ModelId = _modelId, ReportId = _reportId,
                Type = LlmUsageType.Other, FinishedAt = DateTime.UtcNow,
                CostMicroRub = 250_000, TotalTokens = 2500, TotalRequests = 3,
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
        statistics[0].TotalRequests.Should().Be(4);
    }

    [Test]
    public async Task SubscriptionPlanRepository_WritesBothCostAndLegacyLimits()
    {
        var plans = new SubscriptionPlanRepository(_context);
        var planId = await plans.CreatePlanAsync("Go", null, 40m, 10, false);
        _context.ChangeTracker.Clear();

        var created = await _context.SubscriptionPlans.SingleAsync(e => e.Id == planId);
        created.CostLimitMicroRub.Should().Be(40_000_000);
        created.TokensLimit.Should().Be(400_000);

        (await plans.UpdatePlanAsync(planId, "Go", null, 55.5m, 10, false)).Should().BeTrue();
        _context.ChangeTracker.Clear();

        var updated = await _context.SubscriptionPlans.SingleAsync(e => e.Id == planId);
        updated.CostLimitMicroRub.Should().Be(55_500_000);
        updated.TokensLimit.Should().Be(555_000);
    }

    [Test]
    public async Task Migration_BackfillsPlanCostLimitFromLegacyUnits()
    {
        await using var connection = new SqliteConnection("Filename=:memory:");
        await connection.OpenAsync();
        await using var context = new ReportCheckerDbContext(new DbContextOptionsBuilder<ReportCheckerDbContext>()
            .UseSqlite(connection)
            .Options);

        // Сначала — схема до миграции, затем строка в исторических единицах и миграция.
        await context.Database.MigrateAsync("20260430100526_Payments");
        var planId = Guid.NewGuid();
        await context.Database.ExecuteSqlRawAsync("""
            INSERT INTO "SubscriptionPlans" ("Id", "Name", "Description", "TokensLimit", "ReportsLimit", "IsHidden", "CreatedAt", "DeletedAt")
            VALUES ({0}, 'Go', NULL, 400000, 10, 0, {1}, NULL)
            """, planId, DateTime.UtcNow);
        await context.Database.MigrateAsync(LatestMigration);

        context.ChangeTracker.Clear();
        var plan = await context.SubscriptionPlans.SingleAsync(e => e.Id == planId);
        plan.CostLimitMicroRub.Should().Be(40_000_000);
        plan.TokensLimit.Should().Be(400_000);
    }
}
