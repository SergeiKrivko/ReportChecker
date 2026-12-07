using ReportChecker.Models;

namespace ReportChecker.Api.Dtos;

public class LlmModelDto
{
    public required Guid Id { get; init; }
    public required string DisplayName { get; init; }
    public required string ModelKey { get; init; }

    /// <summary>Цена за 1M входных токенов, ₽.</summary>
    public decimal InputPriceRubPerMillion { get; init; }

    /// <summary>Цена за 1M выходных токенов, ₽.</summary>
    public decimal OutputPriceRubPerMillion { get; init; }

    /// <summary>
    /// Устаревшее поле: «коэффициент токенов» = цена за 1M / 100, производная единицы 0,0001 ₽.
    /// Считается из цены; оставлено для старых клиентов.
    /// </summary>
    public double InputCoefficient { get; init; }

    /// <inheritdoc cref="InputCoefficient"/>
    public double OutputCoefficient { get; init; }

    public LlmReasoningEffort DefaultReasoningLevel { get; init; } = LlmReasoningEffort.Default;
    public bool IsDefault { get; init; }
    public bool IsRecommended { get; init; }
    public required DateTime CreatedAt { get; init; }
    public DateTime? DeletedAt { get; init; }
}
