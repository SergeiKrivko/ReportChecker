using ReportChecker.Api.Dtos;
using ReportChecker.Models;

namespace ReportChecker.Api.Converters;

public static class LimitConverter
{
    public static LimitDto<T> ToDto<T>(this Limit<T> limit) where T : IComparable<T>, IEquatable<T>
    {
        return new LimitDto<T>
        {
            Current = limit.Current,
            Maximum = limit.Maximum,
        };
    }

    /// <summary>Устаревшее представление денежного лимита в единицах 0,0001 ₽.</summary>
    public static LimitDto<int> ToLegacyUnitsDto(this Limit<decimal> limit)
    {
        return new LimitDto<int>
        {
            Current = Money.ToLegacyUnits(limit.Current),
            Maximum = Money.ToLegacyUnits(limit.Maximum),
        };
    }

    public static LimitDto<decimal> ToCreditsDto(this Limit<decimal> limit, decimal rubPerCredit)
    {
        return new LimitDto<decimal>
        {
            Current = Money.ToCredits(limit.Current, rubPerCredit),
            Maximum = Money.ToCredits(limit.Maximum, rubPerCredit),
        };
    }
}
