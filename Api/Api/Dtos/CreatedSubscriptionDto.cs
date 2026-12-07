namespace ReportChecker.Api.Dtos;

public class CreatedSubscriptionDto
{
    public UserSubscriptionDto? Subscription { get; init; }

    /// <summary>Скидка за неиспользованный лимит стоимости текущей недели, в рублях.</summary>
    public decimal UnusedCostDiscount { get; init; }

    /// <summary>Устаревшее имя той же скидки (в рублях). Оставлено для старых клиентов.</summary>
    public decimal UnusedTokensDiscount { get; init; }

    public decimal MonthsDiscount { get; init; }
    public IReadOnlyList<UserSubscriptionDto> NextSubscriptions { get; init; } = [];
}
