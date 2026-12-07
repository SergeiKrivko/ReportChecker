namespace ReportChecker.Models;

public class LlmUsageGroup
{
    public required Guid ReportId { get; init; }
    public required Guid ModelId { get; init; }

    /// <summary>Стоимость в рублях.</summary>
    public decimal TotalCost { get; init; }

    /// <summary>Сумма входных токенов.</summary>
    public int InputTokens { get; init; }

    /// <summary>Сумма выходных токенов.</summary>
    public int OutputTokens { get; init; }

    public int TotalRequests { get; init; }
}
