using ReportChecker.Models;

namespace ReportChecker.Api.Dtos;

public class CreateLlmModelDto
{
    public required string DisplayName { get; init; }
    public required string ModelKey { get; init; }

    /// <summary>Цена за 1M входных токенов, ₽. Имеет приоритет над устаревшим <see cref="InputCoefficient"/>.</summary>
    public decimal? InputPriceRubPerMillion { get; init; }

    /// <summary>Цена за 1M выходных токенов, ₽. Имеет приоритет над устаревшим <see cref="OutputCoefficient"/>.</summary>
    public decimal? OutputPriceRubPerMillion { get; init; }

    /// <summary>
    /// Устаревшее поле: «коэффициент токенов» (цена за 1M / 100). Используется, только если
    /// цена в рублях не задана.
    /// </summary>
    public double? InputCoefficient { get; init; }

    /// <inheritdoc cref="InputCoefficient"/>
    public double? OutputCoefficient { get; init; }

    public LlmReasoningEffort DefaultReasoningLevel { get; init; } = LlmReasoningEffort.Default;
    public bool IsRecommended { get; init; }

    /// <summary>Итоговая цена входа: новые рубли в приоритете, иначе перевод из устаревшего коэффициента.</summary>
    public decimal GetInputPriceRubPerMillion() =>
        InputPriceRubPerMillion ?? Money.PriceRubPerMillionFromLegacyCoefficient(InputCoefficient ?? 0);

    /// <summary>Итоговая цена выхода: новые рубли в приоритете, иначе перевод из устаревшего коэффициента.</summary>
    public decimal GetOutputPriceRubPerMillion() =>
        OutputPriceRubPerMillion ?? Money.PriceRubPerMillionFromLegacyCoefficient(OutputCoefficient ?? 0);
}
