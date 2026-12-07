using Microsoft.EntityFrameworkCore;
using ReportChecker.Abstractions;
using ReportChecker.DataAccess.Converters;
using ReportChecker.DataAccess.Entities;
using ReportChecker.DataAccess.Extensions;
using ReportChecker.Models;

namespace ReportChecker.DataAccess.Repositories;

public class LlmUsageRepository(ReportCheckerDbContext dbContext) : ILlmUsageRepository
{
    public async Task<IReadOnlyList<LlmUsage>> GetAllUsagesForReportAsync(Guid reportId, CancellationToken ct = default)
    {
        var entities = await dbContext.LlmUsages
            .Where(e => e.ReportId == reportId)
            .ToListAsync(ct);
        return entities.Select(e => e.ToDomain()).ToList();
    }

    public async Task<IReadOnlyList<LlmUsage>> GetAllUsagesOfModelAsync(Guid modelId, CancellationToken ct = default)
    {
        var entities = await dbContext.LlmUsages
            .Where(e => e.ModelId == modelId)
            .ToListAsync(ct);
        return entities.Select(e => e.ToDomain()).ToList();
    }

    public async Task<decimal> GetTotalCostAsync(Guid userId, DateTime startsAt, CancellationToken ct = default)
    {
        var totalMicroRub = await dbContext.LlmUsages
            .Where(e => e.FinishedAt > startsAt)
            .Include(e => e.Report)
            .Where(e => e.Report.OwnerId == userId)
            .SumAsync(e => e.CostMicroRub ?? e.TotalTokens * 100L, ct);
        return Money.ToRub(totalMicroRub);
    }

    public async Task<Guid> CreateUsageAsync(LlmUsage usage, CancellationToken ct = default)
    {
        var id = Guid.NewGuid();
        var costMicroRub = Money.ToMicroRub(usage.CostRub);
        var entity = new LlmUsageEntity
        {
            Id = id,
            ModelId = usage.ModelId,
            ReportId = usage.ReportId,
            Type = usage.Type,
            FinishedAt = usage.FinishedAt,
            InputTokens = usage.InputTokens,
            OutputTokens = usage.OutputTokens,
            CostMicroRub = costMicroRub,
            // Пишем и старую колонку: при откате API на предыдущий образ расход не потеряется.
            TotalTokens = Money.ToLegacyUnits(costMicroRub),
            TotalRequests = usage.TotalRequests,
        };
        await dbContext.LlmUsages.AddAsync(entity, ct);
        await dbContext.SaveChangesAsync(ct);
        return id;
    }

    public async Task<IReadOnlyDictionary<Guid, decimal>> GetModelsCostAsync(Guid userId, DateTime timeFrom,
        DateTime timeTo, CancellationToken ct = default)
    {
        var rows = await dbContext.LlmUsages
            .Where(e => e.FinishedAt > timeFrom && e.FinishedAt < timeTo)
            .Include(e => e.Report)
            .Where(e => e.Report.OwnerId == userId)
            .GroupBy(e => e.ModelId)
            .Select(e => new
            {
                ModelId = e.Key,
                MicroRub = e.Sum(u => u.CostMicroRub ?? u.TotalTokens * 100L),
            })
            .ToListAsync(ct);
        return rows.ToDictionary(e => e.ModelId, e => Money.ToRub(e.MicroRub));
    }

    public async Task<IReadOnlyDictionary<Guid, decimal>> GetReportsCostAsync(Guid userId, DateTime timeFrom,
        DateTime timeTo, CancellationToken ct = default)
    {
        var rows = await dbContext.LlmUsages
            .Where(e => e.FinishedAt > timeFrom && e.FinishedAt < timeTo)
            .Include(e => e.Report)
            .Where(e => e.Report.OwnerId == userId)
            .GroupBy(e => e.ReportId)
            .Select(e => new
            {
                ReportId = e.Key,
                MicroRub = e.Sum(u => u.CostMicroRub ?? u.TotalTokens * 100L),
            })
            .ToListAsync(ct);
        return rows.ToDictionary(e => e.ReportId, e => Money.ToRub(e.MicroRub));
    }

    public async Task<IReadOnlyList<LlmUsageGroup>> GetUsageStatisticsAsync(Guid userId, DateTime timeFrom,
        DateTime timeTo, CancellationToken ct = default)
    {
        var rows = await dbContext.LlmUsages
            .Where(e => e.FinishedAt > timeFrom && e.FinishedAt < timeTo)
            .Include(e => e.Report)
            .Where(e => e.Report.OwnerId == userId)
            .GroupBy(e => new { e.ModelId, e.ReportId })
            .Select(e => new
            {
                e.Key.ModelId,
                e.Key.ReportId,
                MicroRub = e.Sum(u => u.CostMicroRub ?? u.TotalTokens * 100L),
                TotalRequests = e.Sum(u => u.TotalRequests),
            })
            .ToListAsync(ct);
        return rows.Select(e => new LlmUsageGroup
        {
            ModelId = e.ModelId,
            ReportId = e.ReportId,
            TotalCost = Money.ToRub(e.MicroRub),
            TotalRequests = e.TotalRequests,
        }).ToList();
    }

    public async Task<IReadOnlyList<LlmUsageInterval>> GetTimeUsageAsync(Guid userId, DateTime timeFrom,
        DateTime timeTo, Guid? modelId = null, Guid? reportId = null, int? numberOfIntervals = null,
        CancellationToken ct = default)
    {
        var query = dbContext.LlmUsages
            .Where(e => e.FinishedAt > timeFrom && e.FinishedAt < timeTo)
            .Include(e => e.Report)
            .Where(e => e.Report.OwnerId == userId);

        if (modelId != null)
            query = query.Where(e => e.ModelId == modelId.Value);
        if (reportId != null)
            query = query.Where(e => e.ReportId == reportId.Value);

        numberOfIntervals ??= (int)(timeTo - timeFrom).TotalDays;
        var entities = await query.ToListAsync(ct);
        return entities.GroupByIntervals(e => e.FinishedAt, timeFrom, timeTo, numberOfIntervals.Value)
            .Select(e => new LlmUsageInterval
            {
                StartTime = e.IntervalStart,
                EndTime = e.IntervalEnd,
                TotalCost = Money.ToRub(e.Items.Sum(u => u.CostMicroRub ?? u.TotalTokens * 100L)),
                TotalRequests = e.Items.Sum(u => u.TotalRequests),
            })
            .ToList();
    }
}
