namespace ReportChecker.Api.Dtos;

public class UserSubscriptionsDto
{
    public UserSubscriptionDto? Active { get; init; }
    public IReadOnlyList<UserSubscriptionDto> Future { get; init; } = [];
    public DateTime ResetLimitsAt { get; init; }

    /// <summary>Устаревшее поле: то же ограничение в единицах 0,0001 ₽. Оставлено для старых клиентов.</summary>
    public required LimitDto<int> TokensLimit { get; init; }

    /// <summary>Ограничение в кредитах — единице отображения.</summary>
    public required LimitDto<decimal> CreditsLimit { get; init; }

    /// <summary>Ограничение стоимости в рублях.</summary>
    public required LimitDto<decimal> CostLimit { get; init; }

    public required LimitDto<int> ReportsLimit { get; init; }
}
