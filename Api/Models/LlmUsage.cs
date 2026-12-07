namespace ReportChecker.Models;

public class LlmUsage
{
    public required Guid ModelId { get; init; }
    public required Guid ReportId { get; init; }
    public required LlmUsageType Type { get; init; }
    public required DateTime FinishedAt { get; init; }

    public int InputTokens { get; init; }
    public int OutputTokens { get; init; }

    /// <summary>Стоимость операции в рублях.</summary>
    public decimal CostRub { get; init; }

    public int TotalRequests { get; init; }
}
