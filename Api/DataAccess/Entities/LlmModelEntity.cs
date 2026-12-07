using System.ComponentModel.DataAnnotations;
using ReportChecker.Models;

namespace ReportChecker.DataAccess.Entities;

public class LlmModelEntity
{
    public required Guid Id { get; init; }
    [MaxLength(64)] public required string DisplayName { get; init; }
    [MaxLength(64)] public required string ModelKey { get; init; }

    /// <summary>Цена за 1M входных токенов, ₽. NULL — строка записана образом API до фазы 3.</summary>
    public decimal? InputPriceRubPerMillion { get; init; }

    /// <summary>Цена за 1M выходных токенов, ₽. NULL — строка записана образом API до фазы 3.</summary>
    public decimal? OutputPriceRubPerMillion { get; init; }

    // Устаревшие коэффициенты: производная цена_за_1M / 100. Пишутся для совместимости
    // с образом API до фазы 3 (откат контейнера); удаляются отдельной миграцией позже.
    public double InputCoefficient { get; init; }
    public double OutputCoefficient { get; init; }

    public LlmReasoningEffort DefaultReasoningLevel { get; init; } = LlmReasoningEffort.Default;
    public bool IsRecommended { get; init; }
    public required DateTime CreatedAt { get; init; }
    public DateTime? DeletedAt { get; init; }

    public virtual ICollection<ReportEntity> Reports { get; init; } = [];
    public virtual ICollection<LlmUsageEntity> Usages { get; init; } = [];
}
