namespace ReportChecker.Models;

/// <summary>
/// Денежные единицы. Деньги в БД хранятся целым числом микрорублей:
/// 1 ₽ = 1 000 000 micro-rub. Историческая единица «токенов» (0,0001 ₽) равна 100 micro-rub.
/// </summary>
public static class Money
{
    public const long MicroRubPerRub = 1_000_000;

    /// <summary>Курс по умолчанию для единицы отображения: 1 кредит = 0,0001 ₽.</summary>
    public const decimal DefaultRubPerCredit = 0.0001m;

    /// <summary>Историческая единица, в которой раньше хранились деньги: 1 ₽ = 10 000 единиц.</summary>
    public const decimal LegacyUnitsPerRub = 10_000m;

    public static long ToMicroRub(decimal rub) =>
        (long)decimal.Round(rub * MicroRubPerRub, MidpointRounding.AwayFromZero);

    public static decimal ToRub(long microRub) => microRub / (decimal)MicroRubPerRub;

    public static long FromLegacyUnits(int units) => units * 100L;

    /// <summary>
    /// legacy-единицы из микрорублей с тем же отбрасыванием дробной части, что и раньше.
    /// Значение насыщается по <see cref="int.MaxValue"/>: старая колонка уже не вмещала такие суммы,
    /// а новая (bigint) хранит их точно.
    /// </summary>
    public static int ToLegacyUnits(long microRub)
    {
        var units = microRub / 100L;
        return units > int.MaxValue ? int.MaxValue : (int)units;
    }

    /// <summary>legacy-единицы из рублей (для API-полей обратной совместимости).</summary>
    public static int ToLegacyUnits(decimal rub)
    {
        var units = decimal.Truncate(rub * LegacyUnitsPerRub);
        return units > int.MaxValue ? int.MaxValue : (int)units;
    }

    public static decimal ToCredits(long microRub, decimal rubPerCredit) =>
        rubPerCredit <= 0 ? 0 : ToRub(microRub) / rubPerCredit;

    public static decimal ToCredits(decimal rub, decimal rubPerCredit) =>
        rubPerCredit <= 0 ? 0 : rub / rubPerCredit;

    /// <summary>
    /// Устаревший «коэффициент модели» был производной той же единицы 0,0001 ₽:
    /// <c>коэффициент = цена_за_1M / 100</c>. Оставлен только для обратной совместимости API.
    /// </summary>
    public static decimal PriceRubPerMillionFromLegacyCoefficient(double coefficient) =>
        decimal.Round((decimal)(coefficient * 100d), 6);

    /// <summary>Устаревший «коэффициент модели» из цены за 1M токенов (см. обратную функцию).</summary>
    public static double LegacyCoefficientFromPriceRubPerMillion(decimal priceRubPerMillion) =>
        (double)(priceRubPerMillion / 100m);
}
