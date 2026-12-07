using FluentAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Moq;
using NUnit.Framework;
using ReportChecker.DataAccess;
using ReportChecker.DataAccess.Repositories;

namespace Application.Tests.Repositories;

[TestFixture]
public class LlmModelRepositoryTests
{
    private const string PreviousMigration = "20261207064838_LlmCostContract";
    private const string LatestMigration = "20261207071145_LlmModelPrices";

    private SqliteConnection _connection = null!;
    private ReportCheckerDbContext _context = null!;
    private LlmModelRepository _repository = null!;
    private Guid _defaultModelId;

    [SetUp]
    public async Task SetUp()
    {
        _connection = new SqliteConnection("Filename=:memory:");
        await _connection.OpenAsync();
        _context = new ReportCheckerDbContext(new DbContextOptionsBuilder<ReportCheckerDbContext>()
            .UseSqlite(_connection)
            .Options);
        await _context.Database.MigrateAsync(LatestMigration);
        _defaultModelId = Guid.NewGuid();
        _repository = new LlmModelRepository(_context, BuildConfiguration(_defaultModelId));
    }

    [TearDown]
    public async Task TearDown()
    {
        await _context.Database.EnsureDeletedAsync();
        await _context.DisposeAsync();
        await _connection.DisposeAsync();
    }

    [Test]
    public async Task CreateModelAsync_StoresPricesAndLegacyCoefficients()
    {
        var id = await _repository.CreateModelAsync("Model", "test/model", 150m, 600m);
        _context.ChangeTracker.Clear();

        var entity = await _context.LlmModels.SingleAsync(e => e.Id == id);
        entity.InputPriceRubPerMillion.Should().Be(150m);
        entity.OutputPriceRubPerMillion.Should().Be(600m);
        entity.InputCoefficient.Should().Be(1.5);
        entity.OutputCoefficient.Should().Be(6d);
    }

    [Test]
    public async Task UpdateModelAsync_StoresPricesAndKeepsLegacyCoefficientsInSync()
    {
        var id = Guid.NewGuid();
        await _context.Database.ExecuteSqlRawAsync("""
            INSERT INTO "LlmModels" ("Id", "DisplayName", "ModelKey", "InputCoefficient", "OutputCoefficient",
                                     "DefaultReasoningLevel", "IsRecommended", "CreatedAt", "DeletedAt")
            VALUES ({0}, 'Model', 'test/model', 1, 1, 0, 0, {1}, NULL)
            """, id, DateTime.UtcNow);

        var updated = await _repository.UpdateModelAsync(id, "Model", "test/model", 42.5m, 7m);
        updated.Should().BeTrue();
        _context.ChangeTracker.Clear();

        var entity = await _context.LlmModels.SingleAsync(e => e.Id == id);
        entity.InputPriceRubPerMillion.Should().Be(42.5m);
        entity.OutputPriceRubPerMillion.Should().Be(7m);
        entity.InputCoefficient.Should().Be(0.425);
        entity.OutputCoefficient.Should().Be(0.07);
    }

    [Test]
    public async Task GetModelByIdAsync_WithNullPrice_FallsBackToLegacyCoefficient()
    {
        var id = Guid.NewGuid();
        // Строка, записанная образом API до фазы 3: цены в рублях ещё нет.
        await _context.Database.ExecuteSqlRawAsync("""
            INSERT INTO "LlmModels" ("Id", "DisplayName", "ModelKey", "InputCoefficient", "OutputCoefficient",
                                     "DefaultReasoningLevel", "IsRecommended", "CreatedAt", "DeletedAt")
            VALUES ({0}, 'Legacy', 'legacy/model', 0.15, 0.6, 0, 0, {1}, NULL)
            """, id, DateTime.UtcNow);
        _context.ChangeTracker.Clear();

        var model = await _repository.GetModelByIdAsync(id);

        model.Should().NotBeNull();
        model!.InputPriceRubPerMillion.Should().Be(15m);
        model.OutputPriceRubPerMillion.Should().Be(60m);
    }

    [Test]
    public async Task GetDefaultModelAsync_ReturnsDomainPricesWithFallback()
    {
        await _context.Database.ExecuteSqlRawAsync("""
            INSERT INTO "LlmModels" ("Id", "DisplayName", "ModelKey", "InputCoefficient", "OutputCoefficient",
                                     "DefaultReasoningLevel", "IsRecommended", "CreatedAt", "DeletedAt")
            VALUES ({0}, 'Default', 'default/model', 300, 250, 0, 1, {1}, NULL)
            """, _defaultModelId, DateTime.UtcNow);
        _context.ChangeTracker.Clear();

        var model = await _repository.GetDefaultModelAsync();

        model.Id.Should().Be(_defaultModelId);
        model.IsDefault.Should().BeTrue();
        model.InputPriceRubPerMillion.Should().Be(30_000m);
        model.OutputPriceRubPerMillion.Should().Be(25_000m);
    }

    [Test]
    public async Task Migration_BackfillsPricesFromCoefficientsAndKeepsLegacyColumns()
    {
        await using var connection = new SqliteConnection("Filename=:memory:");
        await connection.OpenAsync();
        await using var context = new ReportCheckerDbContext(new DbContextOptionsBuilder<ReportCheckerDbContext>()
            .UseSqlite(connection)
            .Options);

        var modelId = Guid.NewGuid();

        // Схема до фазы 3: только коэффициенты (коэффициент = цена_за_1M / 100).
        await context.Database.MigrateAsync(PreviousMigration);
        await context.Database.ExecuteSqlRawAsync("""
            INSERT INTO "LlmModels" ("Id", "DisplayName", "ModelKey", "InputCoefficient", "OutputCoefficient",
                                     "DefaultReasoningLevel", "IsRecommended", "CreatedAt", "DeletedAt")
            VALUES ({0}, 'Model', 'test/model', 1.5, 6, 0, 0, {1}, NULL)
            """, modelId, DateTime.UtcNow);

        await context.Database.MigrateAsync(LatestMigration);
        context.ChangeTracker.Clear();

        var entity = await context.LlmModels.SingleAsync(e => e.Id == modelId);
        entity.InputPriceRubPerMillion.Should().Be(150m);
        entity.OutputPriceRubPerMillion.Should().Be(600m);
        // Устаревшие колонки остаются до отдельной миграции сжатия (откат образа API).
        entity.InputCoefficient.Should().Be(1.5);
        entity.OutputCoefficient.Should().Be(6d);

        var columns = await ReadColumnNamesAsync("LlmModels", connection);
        columns.Should().Contain("InputPriceRubPerMillion").And.Contain("OutputPriceRubPerMillion");
        columns.Should().Contain("InputCoefficient").And.Contain("OutputCoefficient");
    }

    private static IConfiguration BuildConfiguration(Guid defaultModelId)
    {
        var configuration = new Mock<IConfiguration>();
        configuration.Setup(c => c["Ai:DefaultModelId"]).Returns(defaultModelId.ToString());
        return configuration.Object;
    }

    private static async Task<List<string>> ReadColumnNamesAsync(string table, SqliteConnection connection)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = $"SELECT name FROM pragma_table_info('{table}')";
        var columns = new List<string>();
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync())
            columns.Add(reader.GetString(0));
        return columns;
    }
}
