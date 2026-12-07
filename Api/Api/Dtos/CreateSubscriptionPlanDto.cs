namespace ReportChecker.Api.Dtos;

public class CreateSubscriptionPlanDto
{
    public required string Name { get; init; }
    public string? Description { get; init; }

    /// <summary>Лимит стоимости в рублях. Имеет приоритет над устаревшим <see cref="TokensLimit"/>.</summary>
    public decimal? CostLimit { get; init; }

    /// <summary>Устаревшее поле: лимит в единицах 0,0001 ₽. Используется, если не задан <see cref="CostLimit"/>.</summary>
    public int? TokensLimit { get; init; }

    public required int ReportsLimit { get; init; }
    public bool IsHidden { get; init; }
}
