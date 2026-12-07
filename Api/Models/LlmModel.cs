namespace ReportChecker.Models;

public class LlmModel
{
    public required Guid Id { get; init; }
    public required string DisplayName { get; init; }
    public required string ModelKey { get; init; }

    /// <summary>Цена за 1M входных токенов, ₽.</summary>
    public decimal InputPriceRubPerMillion { get; init; }

    /// <summary>Цена за 1M выходных токенов, ₽.</summary>
    public decimal OutputPriceRubPerMillion { get; init; }

    public LlmReasoningEffort DefaultReasoningLevel { get; init; } = LlmReasoningEffort.Default;
    public bool IsDefault { get; init; }
    public bool IsRecommended { get; init; }
    public required DateTime CreatedAt { get; init; }
    public DateTime? DeletedAt { get; init; }
}
