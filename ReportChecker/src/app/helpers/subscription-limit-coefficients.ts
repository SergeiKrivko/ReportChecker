import {FREE_PLAN_ID, SubscriptionPlanEntity} from '../entities/subscription-plan-entity';

/**
 * Коэффициент недельного лимита проверок и комментариев относительно самого дешёвого
 * платного тарифа: он принимается за x1. Бесплатный тариф базовое значение не задаёт,
 * но свой коэффициент получает — он меньше единицы.
 * Считается из стоимости лимита в рублях, чтобы пользовательские экраны не показывали деньги.
 */
export function withLimitCoefficients(
  plans: readonly SubscriptionPlanEntity[],
): SubscriptionPlanEntity[] {
  const baseLimit = plans
    .filter(plan => plan.id !== FREE_PLAN_ID && plan.costLimit > 0)
    .reduce<number | undefined>(
      (minimum, plan) =>
        minimum === undefined || plan.costLimit < minimum ? plan.costLimit : minimum,
      undefined,
    );

  return plans.map(plan => ({
    ...plan,
    limitCoefficient: baseLimit !== undefined && plan.costLimit > 0
      ? plan.costLimit / baseLimit
      : undefined,
  }));
}
