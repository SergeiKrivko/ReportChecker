using ReportChecker.Api.Dtos;
using ReportChecker.Models;

namespace ReportChecker.Api.Converters;

public static class LlmUsageConverter
{
    public static LlmUsageGroupDto ToDto(this LlmUsageGroup group)
    {
        return new LlmUsageGroupDto
        {
            ReportId = group.ReportId,
            ModelId = group.ModelId,
            TotalCost = group.TotalCost,
            TotalTokens = Money.ToLegacyUnits(group.TotalCost),
            InputTokens = group.InputTokens,
            OutputTokens = group.OutputTokens,
            TotalRequests = group.TotalRequests,
        };
    }

    public static LlmUsageIntervalDto ToDto(this LlmUsageInterval interval)
    {
        return new LlmUsageIntervalDto
        {
            StartTime = interval.StartTime,
            EndTime = interval.EndTime,
            TotalCost = interval.TotalCost,
            TotalTokens = Money.ToLegacyUnits(interval.TotalCost),
            InputTokens = interval.InputTokens,
            OutputTokens = interval.OutputTokens,
            TotalRequests = interval.TotalRequests,
        };
    }
}
