using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using ReportChecker.Abstractions;
using ReportChecker.Exceptions;
using ReportChecker.Models;

namespace ReportChecker.Application.Services;

public class SubscriptionService(
    IUserSubscriptionRepository userSubscriptionRepository,
    ILlmUsageRepository llmUsageRepository,
    ISubscriptionPlanRepository subscriptionPlanRepository,
    ISubscriptionOfferRepository subscriptionOfferRepository,
    IReportRepository reportRepository,
    IPaymentRepository paymentRepository,
    IPaymentClient paymentClient,
    ILogger<SubscriptionService> logger,
    IConfiguration configuration) : ISubscriptionService
{
    private const int DaysPerMonth = 30;

    public async Task<UserSubscription?> GetActiveSubscription(Guid userId, CancellationToken ct = default)
    {
        return await userSubscriptionRepository.GetActiveSubscriptionAsync(userId, ct);
    }

    public async Task<Limit<decimal>> GetCostLimitAsync(Guid userId, CancellationToken ct = default)
    {
        var subscription = await userSubscriptionRepository.GetActiveSubscriptionAsync(userId, ct);
        var monthStart = await GetMonthStart(userId, ct);
        decimal maxCost;
        if (subscription == null)
        {
            maxCost = SubscriptionLimitConfiguration.GetFreeCostLimit(configuration);
        }
        else
        {
            var plan = await subscriptionPlanRepository.GetPlanByIdAsync(subscription.PlanId, ct);
            if (plan == null)
                throw new NotFoundException($"Plan '{subscription.PlanId}' not found");
            maxCost = plan.CostLimit;
        }

        var usedCost = await llmUsageRepository.GetTotalCostAsync(userId, monthStart, ct);
        return new Limit<decimal>
        {
            Current = usedCost,
            Maximum = maxCost,
        };
    }

    public async Task<DateTime> GetResetLimitsTime(Guid userId, CancellationToken ct = default)
    {
        var monthStart = await GetMonthStart(userId, ct);
        return monthStart.AddDays(30);
    }

    private async Task<DateTime> GetMonthStart(Guid userId, CancellationToken ct = default)
    {
        var subscription = await userSubscriptionRepository.GetActiveSubscriptionAsync(userId, ct);
        DateTime monthStart;
        if (subscription == null)
        {
            var lastSubscription = await userSubscriptionRepository.GetLastSubscriptionAsync(userId, ct);
            monthStart = lastSubscription?.EndsAt ?? DateTime.UnixEpoch;
        }
        else
        {
            monthStart = subscription.StartsAt;
        }

        return monthStart.AddDays(double.Floor((DateTime.UtcNow - monthStart).TotalDays / DaysPerMonth) * DaysPerMonth);
    }

    public async Task<Limit<int>> GetReportsLimitAsync(Guid userId, CancellationToken ct = default)
    {
        var active = await userSubscriptionRepository.GetActiveSubscriptionAsync(userId, ct);
        var maxReports = int.Parse(configuration["Subscriptions:Free:Reports"] ?? "0");
        if (active != null)
        {
            var plan = await subscriptionPlanRepository.GetPlanByIdAsync(active.PlanId, ct);
            if (plan != null)
                maxReports = plan.ReportsLimit;
        }

        var count = await reportRepository.CountReportsAsync(userId);
        return new Limit<int>
        {
            Current = count,
            Maximum = maxReports,
        };
    }

    public async Task<bool> CheckCostLimitAsync(Guid userId, CancellationToken ct = default)
    {
        var limit = await GetCostLimitAsync(userId, ct);
        return limit.Current < limit.Maximum;
    }

    public async Task<bool> CheckReportsLimitAsync(Guid userId, CancellationToken ct = default)
    {
        var count = await reportRepository.CountReportsAsync(userId);
        var maxReports = int.Parse(configuration["Subscriptions:Free:Reports"] ?? "0");
        if (count < maxReports)
            return true;
        var active = await userSubscriptionRepository.GetActiveSubscriptionAsync(userId, ct);
        if (active != null)
        {
            var plan = await subscriptionPlanRepository.GetPlanByIdAsync(active.PlanId, ct);
            if (plan != null)
                maxReports = plan.ReportsLimit;
        }

        return count < maxReports;
    }

    public async Task<CreatedSubscription> CreateSubscriptionAsync(Guid userId, Guid offerId,
        CancellationToken ct = default)
    {
        var offer = await subscriptionOfferRepository.GetOfferById(offerId, ct);
        if (offer == null)
            throw new NotFoundException($"Offer {offerId} not found");
        if (offer.DeletedAt != null)
            throw new SubscriptionException("Предложение удалено");
        if (offer.Months <= 0)
            throw new BadRequestException("Количество месяцев должно быть натуральным числом");
        var plan = await subscriptionPlanRepository.GetPlanByIdAsync(offer.PlanId, ct);
        if (plan == null)
            throw new NotFoundException($"Plan {offer.PlanId} not found");
        if (plan.DeletedAt != null)
            throw new NotFoundException("Подписка удалена");

        var now = DateTime.UtcNow;
        var defaultPricePerMonth = offer.Price / offer.Months;
        var activeSubscription = await userSubscriptionRepository.GetActiveSubscriptionAsync(userId, ct);
        var futureSubscriptions = await userSubscriptionRepository.GetFutureSubscriptionsAsync(userId, ct);

        // Покупка новой подписки отменяет все прежние неподтверждённые подписки.
        // Очистка выполняется ровно перед созданием новой подписки, чтобы не потерять черновики,
        // если покупка завершится ошибкой валидации.
        var unconfirmedDeleted = false;

        async Task<UserSubscription> CreateNewSubscriptionAsync(decimal price, DateTime startsAt, DateTime endsAt)
        {
            if (!unconfirmedDeleted)
            {
                await userSubscriptionRepository.DeleteUnconfirmedSubscriptionsAsync(userId, ct);
                unconfirmedDeleted = true;
            }

            return await userSubscriptionRepository.CreateSubscriptionAsync(plan.Id, userId, defaultPricePerMonth,
                price, startsAt, endsAt, ct);
        }

        UserSubscription? subscription = null;
        if (activeSubscription == null)
        {
            if (futureSubscriptions.Any())
                throw new SubscriptionException("Обнаружены будущие подписки при отсутствии текущей. " +
                                                "Покупка подписки невозможна. Обратитесь в поддержку.");
            subscription = await CreateNewSubscriptionAsync(offer.Price, now, now.AddDays(offer.Months * DaysPerMonth));
            return new CreatedSubscription
            {
                Subscription = subscription,
            };
        }

        var activePlan = await subscriptionPlanRepository.GetPlanByIdAsync(activeSubscription.PlanId, ct);
        if (activePlan == null)
            throw new NotFoundException("Active plan not found");
        if (plan.CostLimit <= activePlan.CostLimit)
        {
            if ((activeSubscription.EndsAt - now).TotalDays >= DaysPerMonth ||
                futureSubscriptions.Any())
                throw new SubscriptionException("Невозможно купить новую подписку: осталось больше месяца.");
            subscription = await CreateNewSubscriptionAsync(offer.Price, activeSubscription.EndsAt,
                activeSubscription.EndsAt.AddDays(offer.Months * DaysPerMonth));
            return new CreatedSubscription
            {
                Subscription = subscription,
            };
        }

        var newSubscriptionMonths = offer.Months - 1;
        var limit = await GetCostLimitAsync(userId, ct);
        var unusedLimitFraction = limit.Maximum > 0
            ? 1 - limit.Current / limit.Maximum
            : 0;
        var unusedCostDiscount = decimal.Max(0,
            decimal.Round(unusedLimitFraction * activeSubscription.DefaultPricePerMonth, 2));
        var endsAt = now.AddDays(offer.Months * DaysPerMonth);
        decimal monthsDiscount = 0;
        var nextSubscriptions = new List<UserSubscription>();
        if (newSubscriptionMonths == 0)
            subscription = await CreateNewSubscriptionAsync(offer.Price - unusedCostDiscount - monthsDiscount, now, endsAt);
        foreach (var futureSubscription in
                 new List<UserSubscription> { activeSubscription }.Concat(futureSubscriptions))
        {
            var futurePlan = await subscriptionPlanRepository.GetPlanByIdAsync(futureSubscription.PlanId, ct);
            if (futurePlan == null)
                throw new NotFoundException("Future plan not found");
            if (futurePlan.CostLimit > plan.CostLimit)
                throw new SubscriptionException("Апгрейд невозможен. В будущем есть более дорогие подписки.");
            var monthsRemaining = futureSubscription.StartsAt > now
                ? (int)((futureSubscription.EndsAt - futureSubscription.StartsAt).TotalDays / DaysPerMonth)
                : (int)((futureSubscription.EndsAt - now).TotalDays / DaysPerMonth);
            if (monthsRemaining < newSubscriptionMonths)
            {
                monthsDiscount += futureSubscription.DefaultPricePerMonth * monthsRemaining;
                newSubscriptionMonths -= monthsRemaining;
            }
            else
            {
                if (newSubscriptionMonths > 0)
                {
                    monthsDiscount += futureSubscription.DefaultPricePerMonth * monthsRemaining;
                    monthsRemaining -= newSubscriptionMonths;
                    subscription = await CreateNewSubscriptionAsync(offer.Price - unusedCostDiscount - monthsDiscount,
                        now, endsAt);
                    newSubscriptionMonths = 0;
                }

                if (monthsRemaining > 0)
                {
                    var next = await userSubscriptionRepository.CloneSubscriptionAsync(futureSubscription,
                        subscription!.Id, endsAt,
                        endsAt.AddDays(monthsRemaining * DaysPerMonth), ct);
                    nextSubscriptions.Add(next);
                }
            }
        }

        if (newSubscriptionMonths > 0)
            subscription = await CreateNewSubscriptionAsync(offer.Price - unusedCostDiscount - monthsDiscount, now, endsAt);

        return new CreatedSubscription
        {
            Subscription = subscription,
            MonthsDiscount = monthsDiscount,
            UnusedTokensDiscount = unusedCostDiscount,
            NextSubscriptions = nextSubscriptions,
        };
    }

    public async Task ConfirmSubscriptionAsync(Guid subscriptionId, CancellationToken ct = default)
    {
        await userSubscriptionRepository.ConfirmSubscriptionAsync(subscriptionId, ct);
    }

    public async Task<string> CreatePaymentAsync(Guid subscriptionId, Guid userId, CancellationToken ct = default)
    {
        var subscription = await userSubscriptionRepository.GetSubscriptionByIdAsync(subscriptionId, ct);
        if (subscription == null)
            throw new Exception("Subscription not found");
        if (subscription.UserId != userId)
            throw new Exception("Subscription not found");
        if (subscription.DeletedAt != null)
            throw new Exception("Subscription is deleted");
        if (subscription.ConfirmedAt != null)
            throw new Exception("Subscription is already confirmed");
        if (subscription.PaymentId != null)
            throw new Exception("Subscription has payment");

        var paymentId = await paymentRepository.CreatePaymentAsync(subscription.Price, ct);
        await userSubscriptionRepository.SetPaymentAsync(subscriptionId, paymentId, ct);
        return await paymentClient.CreatePaymentAsync(subscription.Price, paymentId, ct);
    }

    public async Task<UserSubscription?> CheckPaymentsAsync(Guid userId, CancellationToken ct = default)
    {
        var flag = false;
        UserSubscription? subscription = null;
        var payments = await userSubscriptionRepository.GetPaymentsAsync(userId, ct);
        foreach (var (subscriptionId, payment) in payments)
        {
            var isSuccessful = false;
            if (payment.Status == PaymentStatus.Succeeded)
            {
                isSuccessful = true;
            }
            else if (await paymentClient.IsPaymentSuccessfulAsync(payment.Id, payment.Amount, ct))
            {
                await paymentRepository.SetPaymentStatusAsync(payment.Id, PaymentStatus.Succeeded, ct);
                isSuccessful = true;
            }

            if (!isSuccessful)
                continue;
            if (flag)
            {
                logger.LogWarning("More then 1 successful payment: '{paymentId}'", payment.Id);
                await paymentRepository.SetPaymentStatusAsync(payment.Id, PaymentStatus.RequireRefund, ct);
            }
            else
            {
                await ConfirmSubscriptionAsync(subscriptionId, ct);
                subscription = await userSubscriptionRepository.GetSubscriptionByIdAsync(subscriptionId, ct);
                flag = true;
            }
        }

        return subscription;
    }
}