namespace ReportChecker.DataAccess.Entities;

public class SubscriptionPlanEntity
{
    public required Guid Id { get; init; }
    public required string Name { get; init; }
    public string? Description { get; init; }
    /// <summary>Лимит стоимости в микрорублях (1 ₽ = 1 000 000).</summary>
    public long? CostLimitMicroRub { get; init; }

    /// <summary>Исторические единицы по 0,0001 ₽. Оставлено для совместимости при откате.</summary>
    public int TokensLimit { get; init; }
    public int ReportsLimit { get; init; }
    public bool IsHidden { get; init; }

    public required DateTime CreatedAt { get; init; }
    public DateTime? DeletedAt { get; init; }

    public virtual ICollection<SubscriptionOfferEntity> Offers { get; init; } = [];
    public virtual ICollection<UserSubscriptionEntity> UserSubscriptions { get; init; } = [];
}