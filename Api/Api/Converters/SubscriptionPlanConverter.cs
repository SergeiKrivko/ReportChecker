using ReportChecker.Api.Dtos;
using ReportChecker.Models;

namespace ReportChecker.Api.Converters;

public static class SubscriptionPlanConverter
{
    public static SubscriptionPlanDto ToDto(this SubscriptionPlan plan, decimal rubPerCredit)
    {
        var costLimitMicroRub = Money.ToMicroRub(plan.CostLimit);
        return new SubscriptionPlanDto
        {
            Id = plan.Id,
            Name = plan.Name,
            Description = plan.Description,
            CostLimit = plan.CostLimit,
            CreditsLimit = Money.ToCredits(costLimitMicroRub, rubPerCredit),
            TokensLimit = Money.ToLegacyUnits(costLimitMicroRub),
            ReportsLimit = plan.ReportsLimit,
            IsHidden = plan.IsHidden,
            Offers = plan.Offers.Select(e => e.ToDto()).ToList(),
            CreatedAt = plan.CreatedAt,
            DeletedAt = plan.DeletedAt,
        };
    }
}
