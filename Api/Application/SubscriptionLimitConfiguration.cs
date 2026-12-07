using System.Globalization;
using Microsoft.Extensions.Configuration;
using ReportChecker.Models;

namespace ReportChecker.Application;

/// <summary>
/// Чтение настроек лимитов подписки. Новые ключи задаются в рублях, старые — в исторических
/// единицах (0,0001 ₽); на время перехода поддерживаются оба варианта.
/// </summary>
public static class SubscriptionLimitConfiguration
{
    public static decimal GetFreeCostLimit(IConfiguration configuration)
    {
        var costRub = configuration["Subscriptions:Free:CostRub"];
        if (decimal.TryParse(costRub, NumberStyles.Number, CultureInfo.InvariantCulture, out var rub) && rub >= 0)
            return rub;

        var legacyTokens = configuration["Subscriptions:Free:Tokens"];
        if (int.TryParse(legacyTokens, NumberStyles.Integer, CultureInfo.InvariantCulture, out var units))
            return Money.ToRub(Money.FromLegacyUnits(units));

        return 0;
    }

    public static decimal GetRubPerCredit(IConfiguration configuration)
    {
        var value = configuration["Subscriptions:Credits:RubPerCredit"];
        if (decimal.TryParse(value, NumberStyles.Number, CultureInfo.InvariantCulture, out var rate) && rate > 0)
            return rate;

        return Money.DefaultRubPerCredit;
    }
}
