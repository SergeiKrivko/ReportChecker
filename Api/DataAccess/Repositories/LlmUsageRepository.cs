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
            .SumAsync(e => e.CostMicroRub, ct);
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
                MicroRub = e.Sum(u => u.CostMicroRub),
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
                MicroRub = e.Sum(u => u.CostMicroRub),
            })
            .ToListAsync(ct);
        return rows.ToDictionary(e => e.ReportId, e => Money.ToRub(e.MicroRub));
    }

    public async Task<IReadOnlyList<LlmUsageGroup>> GetUsageStatisticsAsync(Guid userId, DateTime timeFrom,
        DateTime timeTo, CancellationToken ct = default)
    {
        var rows = await dbContext.LlmUsages
            .Where(e => e.FinishedAt >= timeFrom && e.FinishedAt < timeTo)
            .Include(e => e.Report)
            .Where(e => e.Report.OwnerId == userId)
            .GroupBy(e => new { e.ModelId, e.ReportId })
            .Select(e => new
            {
                e.Key.ModelId,
                e.Key.ReportId,
                MicroRub = e.Sum(u => u.CostMicroRub),
                InputTokens = e.Sum(u => u.InputTokens),
                OutputTokens = e.Sum(u => u.OutputTokens),
                TotalRequests = e.Sum(u => u.TotalRequests),
            })
            .ToListAsync(ct);
        return rows.Select(e => new LlmUsageGroup
        {
            ModelId = e.ModelId,
            ReportId = e.ReportId,
            TotalCost = Money.ToRub(e.MicroRub),
            InputTokens = e.InputTokens,
            OutputTokens = e.OutputTokens,
            TotalRequests = e.TotalRequests,
        }).ToList();
    }

    public async Task<IReadOnlyList<LlmUsageInterval>> GetTimeUsageAsync(Guid userId, DateTime timeFrom,
        DateTime timeTo, Guid? modelId = null, Guid? reportId = null,
        LlmUsageIntervalGrain? grain = null, string? timeZoneId = null, CancellationToken ct = default)
    {
        var query = dbContext.LlmUsages
            .Where(e => e.FinishedAt >= timeFrom && e.FinishedAt < timeTo)
            .Include(e => e.Report)
            .Where(e => e.Report.OwnerId == userId);

        if (modelId != null)
            query = query.Where(e => e.ModelId == modelId.Value);
        if (reportId != null)
            query = query.Where(e => e.ReportId == reportId.Value);

        var timeZone = CalendarIntervals.ResolveTimeZone(timeZoneId);
        var resolvedGrain = CalendarIntervals.ResolveGrain(timeFrom, timeTo, grain);
        var entities = await query.ToListAsync(ct);
        return entities.GroupByCalendarIntervals(e => e.FinishedAt, timeFrom, timeTo, resolvedGrain, timeZone)
            .Select(e => new LlmUsageInterval
            {
                StartTime = e.StartTime,
                EndTime = e.EndTime,
                TotalCost = Money.ToRub(e.Items.Sum(u => u.CostMicroRub)),
                InputTokens = e.Items.Sum(u => u.InputTokens),
                OutputTokens = e.Items.Sum(u => u.OutputTokens),
                TotalRequests = e.Items.Sum(u => u.TotalRequests),
            })
            .ToList();
    }
}
