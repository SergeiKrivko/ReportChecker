namespace ReportChecker.Api.Dtos;

public class SubscriptionPlanDto
{
    public required Guid Id { get; init; }
    public required string Name { get; init; }
    public string? Description { get; init; }

    /// <summary>Лимит стоимости в рублях.</summary>
    public decimal CostLimit { get; init; }

    /// <summary>Лимит в кредитах — единице отображения (по умолчанию 1 кредит = 0,0001 ₽).</summary>
    public decimal CreditsLimit { get; init; }

    /// <summary>Устаревшее поле: лимит в единицах 0,0001 ₽. Оставлено для старых клиентов.</summary>
    public int TokensLimit { get; init; }

    public int ReportsLimit { get; init; }
    public bool IsHidden { get; init; }
    public IReadOnlyList<SubscriptionOfferDto> Offers { get; init; } = [];

    public required DateTime CreatedAt { get; init; }
    public DateTime? DeletedAt { get; init; }
}
