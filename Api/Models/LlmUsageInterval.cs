namespace ReportChecker.Models;

public class LlmUsageInterval
{
    public required DateTime StartTime { get; init; }
    public required DateTime EndTime { get; init; }

    /// <summary>Стоимость в рублях.</summary>
    public required decimal TotalCost { get; init; }

    /// <summary>Сумма входных токенов.</summary>
    public int InputTokens { get; init; }

    /// <summary>Сумма выходных токенов.</summary>
    public int OutputTokens { get; init; }

    public required int TotalRequests { get; init; }
}
