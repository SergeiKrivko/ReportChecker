namespace ReportChecker.Models;

public class LlmUsageInterval
{
    public required DateTime StartTime { get; init; }
    public required DateTime EndTime { get; init; }

    /// <summary>Стоимость в рублях.</summary>
    public required decimal TotalCost { get; init; }

    public required int TotalRequests { get; init; }
}
