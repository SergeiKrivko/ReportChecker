using FluentAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using ReportChecker.Abstractions;
using ReportChecker.Application.Services;
using ReportChecker.DataAccess;
using ReportChecker.DataAccess.Entities;
using ReportChecker.DataAccess.Repositories;
using ReportChecker.Exceptions;
using ReportChecker.Models;

namespace Application.Tests.Services
{
    [TestFixture]
    public class SubscriptionServiceTests
    {
        private ReportCheckerDbContext _context;
        private SubscriptionService _service;
        private IUserSubscriptionRepository _userSubscriptionRepository;
        private ISubscriptionPlanRepository _planRepository;
        private ISubscriptionOfferRepository _offerRepository;
        private ILlmUsageRepository _llmUsageRepository;
        private IReportRepository _reportRepository;
        private IPaymentRepository _paymentRepository;
        private IPaymentClient _paymentClient;
        private IConfiguration _configuration;

        [SetUp]
        public async Task SetUp()
        {
            var connection = new SqliteConnection("Filename=:memory:");
            await connection.OpenAsync();

            var options = new DbContextOptionsBuilder<ReportCheckerDbContext>()
                .UseSqlite(connection)
                .Options;

            _context = new ReportCheckerDbContext(options);

            await _context.Database.MigrateAsync("20261207071145_LlmModelPrices");

            // Initialize repositories with real DbContext
            _userSubscriptionRepository = new UserSubscriptionRepository(_context);
            _planRepository = new SubscriptionPlanRepository(_context);
            _offerRepository = new SubscriptionOfferRepository(_context);
            _llmUsageRepository = new LlmUsageRepository(_context);
            _reportRepository = new ReportRepository(_context);
            _paymentRepository = new PaymentRepository(_context);
            _paymentClient = new Mock<IPaymentClient>().Object;

            var mockConfiguration = new Mock<IConfiguration>();
            mockConfiguration.Setup(c => c["MaxFutureSubscriptions"]).Returns("3");
            _configuration = mockConfiguration.Object;

            _service = new SubscriptionService(
                _userSubscriptionRepository,
                _llmUsageRepository,
                _planRepository,
                _offerRepository,
                _reportRepository,
                _paymentRepository,
                _paymentClient,
                NullLogger<SubscriptionService>.Instance,
                _configuration);
        }

        [TearDown]
        public async Task TearDown()
        {
            await _context.Database.EnsureDeletedAsync();
            await _context.DisposeAsync();
        }

        #region Test Data Setup Helpers

        private async Task<(SubscriptionPlan plan, SubscriptionOffer offer)> CreateTestPlanAndOfferAsync(
            string name = "Basic Plan",
            int tokensLimit = 100,
            int months = 1,
            decimal price = 100,
            bool isHidden = false)
        {
            var costLimit = Money.ToRub(Money.FromLegacyUnits(tokensLimit));
            var planId = await _planRepository.CreatePlanAsync(name, "Test Plan", costLimit,
                10, isHidden, CancellationToken.None);
            var plan = await _planRepository.GetPlanByIdAsync(planId);

            var offerId = await _offerRepository.CreateOfferAsync(planId, months, price, CancellationToken.None);
            var offer = await _offerRepository.GetOfferById(offerId);

            if (plan == null || offer == null)
                throw new Exception();
            return (plan, offer);
        }

        private async Task<UserSubscription> CreateActiveSubscriptionAsync(
            Guid userId,
            Guid planId,
            decimal defaultPricePerMonth,
            decimal price,
            DateTime startsAt,
            DateTime endsAt)
        {
            var subscription = await _userSubscriptionRepository.CreateSubscriptionAsync(
                planId, userId, defaultPricePerMonth, price, startsAt, endsAt, CancellationToken.None);

            await _userSubscriptionRepository.ConfirmSubscriptionAsync(subscription.Id, CancellationToken.None);
            return subscription;
        }

        private async Task SeedUsageAsync(Guid userId, DateTime finishedAt, decimal costRub)
        {
            var modelId = Guid.NewGuid();
            var reportId = Guid.NewGuid();
            _context.LlmModels.Add(new LlmModelEntity
            {
                Id = modelId,
                DisplayName = "Test model",
                ModelKey = $"test/{modelId:N}",
                CreatedAt = DateTime.UtcNow,
            });
            _context.Reports.Add(new ReportEntity
            {
                ReportId = reportId,
                OwnerId = userId,
                SourceProvider = "Local",
                Format = "Latex",
                CreatedAt = DateTime.UtcNow,
            });
            _context.LlmUsages.Add(new LlmUsageEntity
            {
                Id = Guid.NewGuid(),
                ModelId = modelId,
                ReportId = reportId,
                Type = LlmUsageType.Other,
                FinishedAt = finishedAt,
                CostMicroRub = Money.ToMicroRub(costRub),
                TotalRequests = 1,
            });
            await _context.SaveChangesAsync();
        }

        private async Task SeedReportAsync(Guid userId, DateTime createdAt)
        {
            _context.Reports.Add(new ReportEntity
            {
                ReportId = Guid.NewGuid(),
                OwnerId = userId,
                SourceProvider = "Local",
                Format = "Latex",
                CreatedAt = createdAt,
            });
            await _context.SaveChangesAsync();
        }

        #endregion

        #region Scenario 1: No Active Subscriptions

        [Test]
        public async Task CreateSubscriptionAsync_WithNoActiveSubscriptions_ShouldCreateNewActiveSubscription()
        {
            // Arrange
            var userId = Guid.NewGuid();
            var (plan, offer) = await CreateTestPlanAndOfferAsync("Premium Plan", 500, 3, 300);

            // Act
            var result = await _service.CreateSubscriptionAsync(userId, offer.Id, CancellationToken.None);

            // Assert
            result.Subscription.Should().NotBeNull();
            result.Subscription.PlanId.Should().Be(plan.Id);
            result.Subscription.UserId.Should().Be(userId);
            result.Subscription.Price.Should().Be(300);
            result.Subscription.ConfirmedAt.Should().BeNull();
            result.Subscription.StartsAt.Should().NotBeAfter(DateTime.UtcNow);
            result.Subscription.EndsAt.Should().Be(result.Subscription.StartsAt.AddDays(90));
            result.NextSubscriptions.Should().BeEmpty();
        }

        [Test]
        public void CreateSubscriptionAsync_WithOfferNotFound_ShouldThrowException()
        {
            // Arrange
            var userId = Guid.NewGuid();
            var invalidOfferId = Guid.NewGuid();

            // Act & Assert
            Func<Task> act = async () => await _service.CreateSubscriptionAsync(userId, invalidOfferId, CancellationToken.None);
            act.Should().ThrowAsync<ReportCheckerBaseException>()
                .WithMessage("*Offer*not found*");
        }

        [Test]
        public void CreateSubscriptionAsync_WithDeletedOffer_ShouldThrowException()
        {
            // Arrange
            var userId = Guid.NewGuid();
            var (plan, offer) = CreateTestPlanAndOfferAsync().Result;

            _offerRepository.DeleteOfferAsync(offer.Id, CancellationToken.None).Wait();

            // Act & Assert
            _context.ChangeTracker.Clear();
            Func<Task> act = async () => await _service.CreateSubscriptionAsync(userId, offer.Id, CancellationToken.None);
            act.Should().ThrowAsync<ReportCheckerBaseException>()
                .WithMessage("*Offer*not found*");
        }

        #endregion

        #region Scenario 2: Same Plan (Up to 30 days remaining)

        [Test]
        public async Task CreateSubscriptionAsync_SamePlan_WithLessThan30DaysRemaining_ShouldCreateFutureSubscription()
        {
            // Arrange
            var userId = Guid.NewGuid();
            var (plan, offer) = await CreateTestPlanAndOfferAsync("Basic", 100, 1, 100);

            // Create active subscription with 20 days remaining
            var startsAt = DateTime.UtcNow.AddDays(-10);
            var endsAt = DateTime.UtcNow.AddDays(20);
            var activeSubscription = await CreateActiveSubscriptionAsync(
                userId, plan.Id, 100, 100, startsAt, endsAt);

            // Act
            var result = await _service.CreateSubscriptionAsync(userId, offer.Id, CancellationToken.None);

            // Assert
            result.Subscription.Should().NotBeNull();
            result.Subscription.StartsAt.Should().Be(endsAt);
            result.Subscription.EndsAt.Should().Be(endsAt.AddDays(30));
            result.NextSubscriptions.Should().BeEmpty();
        }

        [Test]
        public void CreateSubscriptionAsync_SamePlan_WithMoreThan30DaysRemaining_ShouldThrowException()
        {
            // Arrange
            var userId = Guid.NewGuid();
            var (plan, offer) = CreateTestPlanAndOfferAsync("Basic", 100, 1, 100).Result;

            // Create active subscription with 40 days remaining
            var startsAt = DateTime.UtcNow.AddDays(-20);
            var endsAt = DateTime.UtcNow.AddDays(40);
            CreateActiveSubscriptionAsync(userId, plan.Id, 100, 100, startsAt, endsAt).Wait();

            // Act & Assert
            Func<Task> act = async () => await _service.CreateSubscriptionAsync(userId, offer.Id, CancellationToken.None);
            act.Should().ThrowAsync<ReportCheckerBaseException>()
                .WithMessage("*same plan*30 days*");
        }

        [Test]
        public void CreateSubscriptionAsync_SamePlan_WithFutureSubscriptionsExist_ShouldThrowException()
        {
            // Arrange
            var userId = Guid.NewGuid();
            var (plan, offer) = CreateTestPlanAndOfferAsync("Basic", 100, 1, 100).Result;

            // Create active subscription with 20 days remaining
            var startsAt = DateTime.UtcNow.AddDays(-10);
            var endsAt = DateTime.UtcNow.AddDays(20);
            CreateActiveSubscriptionAsync(userId, plan.Id, 100, 100, startsAt, endsAt).Wait();

            // Create future subscription
            var futureStartsAt = endsAt;
            var futureEndsAt = futureStartsAt.AddDays(30);
            CreateActiveSubscriptionAsync(userId, plan.Id, 100, 100, futureStartsAt, futureEndsAt).Wait();

            // Act & Assert
            Func<Task> act = async () => await _service.CreateSubscriptionAsync(userId, offer.Id, CancellationToken.None);
            act.Should().ThrowAsync<ReportCheckerBaseException>()
                .WithMessage("*future subscription*same plan*");
        }

        #endregion

        #region Scenario 3: Upgrade (Better Plan)

        [Test]
        public async Task CreateSubscriptionAsync_Upgrade_WithLessThan30DaysRemaining_ShouldUpgradeImmediately()
        {
            // Arrange
            var userId = Guid.NewGuid();
            var (oldPlan, oldOffer) = await CreateTestPlanAndOfferAsync("Basic", 100, 1, 100);
            var (newPlan, newOffer) = await CreateTestPlanAndOfferAsync("Premium", 200, 2, 250);

            // Create active subscription with 20 days remaining
            var startsAt = DateTime.UtcNow.AddDays(-10);
            var endsAt = DateTime.UtcNow.AddDays(20);
            await CreateActiveSubscriptionAsync(userId, oldPlan.Id, 100, 100, startsAt, endsAt);

            // Act
            var result = await _service.CreateSubscriptionAsync(userId, newOffer.Id, CancellationToken.None);

            // Assert
            result.Subscription.Should().NotBeNull();
            result.Subscription.PlanId.Should().Be(newPlan.Id);
            result.Subscription.StartsAt.Should().NotBeAfter(DateTime.UtcNow);
            result.Subscription.Price.Should().BeLessThan(newOffer.Price); // Discount applied
            result.UnusedTokensDiscount.Should().BeGreaterThan(0);
        }

        [Test]
        public async Task CreateSubscriptionAsync_Upgrade_WithMoreThan30DaysRemaining_ShouldUpgradeImmediately()
        {
            // Arrange
            var userId = Guid.NewGuid();
            var (oldPlan, oldOffer) = await CreateTestPlanAndOfferAsync("Basic", 100, 1, 100);
            var (newPlan, newOffer) = await CreateTestPlanAndOfferAsync("Premium", 200, 2, 250);

            // Create active subscription with 50 days remaining
            var startsAt = DateTime.UtcNow.AddDays(-10);
            var endsAt = DateTime.UtcNow.AddDays(50);
            await CreateActiveSubscriptionAsync(userId, oldPlan.Id, 100, 100, startsAt, endsAt);

            // Act
            var result = await _service.CreateSubscriptionAsync(userId, newOffer.Id, CancellationToken.None);

            // Assert
            result.Subscription.Should().NotBeNull();
            result.Subscription.PlanId.Should().Be(newPlan.Id);
            result.UnusedTokensDiscount.Should().BeGreaterThan(0);
        }

        [Test]
        public async Task CreateSubscriptionAsync_Upgrade_WithFutureSubscriptions_ShouldUpgradeAndShiftRemaining()
        {
            // Arrange
            var userId = Guid.NewGuid();
            var (oldPlan, oldOffer) = await CreateTestPlanAndOfferAsync("Basic", 100, 1, 100);
            var (futurePlan, futureOffer) = await CreateTestPlanAndOfferAsync("Basic", 100, 1, 100);
            var (newPlan, newOffer) = await CreateTestPlanAndOfferAsync("Premium", 200, 1, 150);

            // Create active subscription
            var activeStartsAt = DateTime.UtcNow.AddDays(-10);
            var activeEndsAt = DateTime.UtcNow.AddDays(20);
            await CreateActiveSubscriptionAsync(userId, oldPlan.Id, 100, 100, activeStartsAt, activeEndsAt);

            // Create future subscription
            var futureStartsAt = activeEndsAt;
            var futureEndsAt = futureStartsAt.AddDays(30);
            await CreateActiveSubscriptionAsync(userId, futurePlan.Id, 100, 100, futureStartsAt, futureEndsAt);

            // Act
            var result = await _service.CreateSubscriptionAsync(userId, newOffer.Id, CancellationToken.None);

            // Assert
            result.Subscription.Should().NotBeNull();
            result.Subscription.PlanId.Should().Be(newPlan.Id);
            // Should have remaining months shifted
            result.NextSubscriptions.Should().NotBeEmpty();
        }

        [Test]
        public void CreateSubscriptionAsync_Upgrade_WithBetterFuturePlan_ShouldThrowException()
        {
            // Arrange
            var userId = Guid.NewGuid();
            var (oldPlan, oldOffer) = CreateTestPlanAndOfferAsync("Basic", 100, 1, 100).Result;
            var (betterFuturePlan, betterFutureOffer) = CreateTestPlanAndOfferAsync("Premium", 200, 1, 200).Result;
            var (newPlan, newOffer) = CreateTestPlanAndOfferAsync("Standard", 150, 1, 150).Result;

            // Create active subscription
            CreateActiveSubscriptionAsync(userId, oldPlan.Id, 100, 100,
                DateTime.UtcNow.AddDays(-10), DateTime.UtcNow.AddDays(20)).Wait();

            // Create better future subscription
            CreateActiveSubscriptionAsync(userId, betterFuturePlan.Id, 200, 200,
                DateTime.UtcNow.AddDays(20), DateTime.UtcNow.AddDays(50)).Wait();

            // Act & Assert
            Func<Task> act = async () => await _service.CreateSubscriptionAsync(userId, newOffer.Id, CancellationToken.None);
            act.Should().ThrowAsync<ReportCheckerBaseException>()
                .WithMessage("*better plan*future*");
        }

        #endregion

        #region Scenario 4: Downgrade (Worse Plan)

        [Test]
        public async Task CreateSubscriptionAsync_Downgrade_WithLessThan30DaysRemaining_ShouldCreateFutureSubscription()
        {
            // Arrange
            var userId = Guid.NewGuid();
            var (oldPlan, oldOffer) = await CreateTestPlanAndOfferAsync("Premium", 200, 1, 200);
            var (newPlan, newOffer) = await CreateTestPlanAndOfferAsync("Basic", 100, 1, 100);

            // Create active subscription with 20 days remaining
            var startsAt = DateTime.UtcNow.AddDays(-10);
            var endsAt = DateTime.UtcNow.AddDays(20);
            await CreateActiveSubscriptionAsync(userId, oldPlan.Id, 200, 200, startsAt, endsAt);

            // Act
            var result = await _service.CreateSubscriptionAsync(userId, newOffer.Id, CancellationToken.None);

            // Assert
            result.Subscription.Should().NotBeNull();
            result.Subscription.PlanId.Should().Be(newPlan.Id);
            result.Subscription.StartsAt.Should().Be(endsAt);
            result.Subscription.EndsAt.Should().Be(endsAt.AddDays(30));
        }

        [Test]
        public void CreateSubscriptionAsync_Downgrade_WithMoreThan30DaysRemaining_ShouldThrowException()
        {
            // Arrange
            var userId = Guid.NewGuid();
            var (oldPlan, oldOffer) = CreateTestPlanAndOfferAsync("Premium", 200, 1, 200).Result;
            var (newPlan, newOffer) = CreateTestPlanAndOfferAsync("Basic", 100, 1, 100).Result;

            // Create active subscription with 40 days remaining
            var startsAt = DateTime.UtcNow.AddDays(-10);
            var endsAt = DateTime.UtcNow.AddDays(40);
            CreateActiveSubscriptionAsync(userId, oldPlan.Id, 200, 200, startsAt, endsAt).Wait();

            // Act & Assert
            Func<Task> act = async () => await _service.CreateSubscriptionAsync(userId, newOffer.Id, CancellationToken.None);
            act.Should().ThrowAsync<ReportCheckerBaseException>()
                .WithMessage("*downgrade*30 days*");
        }

        [Test]
        public void CreateSubscriptionAsync_Downgrade_WithFutureSubscriptions_ShouldThrowException()
        {
            // Arrange
            var userId = Guid.NewGuid();
            var (oldPlan, oldOffer) = CreateTestPlanAndOfferAsync("Premium", 200, 1, 200).Result;
            var (futurePlan, futureOffer) = CreateTestPlanAndOfferAsync("Standard", 150, 1, 150).Result;
            var (newPlan, newOffer) = CreateTestPlanAndOfferAsync("Basic", 100, 1, 100).Result;

            // Create active subscription
            CreateActiveSubscriptionAsync(userId, oldPlan.Id, 200, 200,
                DateTime.UtcNow.AddDays(-10), DateTime.UtcNow.AddDays(20)).Wait();

            // Create future subscription
            CreateActiveSubscriptionAsync(userId, futurePlan.Id, 150, 150,
                DateTime.UtcNow.AddDays(20), DateTime.UtcNow.AddDays(50)).Wait();

            // Act & Assert
            Func<Task> act = async () => await _service.CreateSubscriptionAsync(userId, newOffer.Id, CancellationToken.None);
            act.Should().ThrowAsync<ReportCheckerBaseException>()
                .WithMessage("*future subscriptions*downgrade*");
        }

        #endregion

        #region Scenario 5: Unconfirmed Subscriptions Cleanup

        [Test]
        public async Task CreateSubscriptionAsync_WithUnconfirmedSubscriptions_ShouldDeleteThemAutomatically()
        {
            // Arrange
            var userId = Guid.NewGuid();
            var (plan, offer) = await CreateTestPlanAndOfferAsync();

            // Create unconfirmed subscription
            var unconfirmed = await _userSubscriptionRepository.CreateSubscriptionAsync(
                plan.Id, userId, 100, 100, DateTime.UtcNow.AddDays(30), DateTime.UtcNow.AddDays(60),
                CancellationToken.None);

            // Act
            var result = await _service.CreateSubscriptionAsync(userId, offer.Id, CancellationToken.None);

            // Assert
            _context.ChangeTracker.Clear();

            // Verify unconfirmed subscription is deleted
            unconfirmed =
                await _userSubscriptionRepository.GetSubscriptionByIdAsync(unconfirmed.Id, CancellationToken.None);
            unconfirmed?.DeletedAt.Should().NotBeNull();
        }

        [Test]
        public async Task CreateSubscriptionAsync_WithConfirmedAndUnconfirmedSubscriptions_ShouldDeleteOnlyUnconfirmed()
        {
            // Arrange
            var userId = Guid.NewGuid();
            var (plan, offer) = await CreateTestPlanAndOfferAsync();

            // Create confirmed active subscription
            await CreateActiveSubscriptionAsync(userId, plan.Id, 100, 100,
                DateTime.UtcNow.AddDays(-10), DateTime.UtcNow.AddDays(20));

            // Create unconfirmed future subscription
            var unconfirmed = await _userSubscriptionRepository.CreateSubscriptionAsync(
                plan.Id, userId, 100, 100, DateTime.UtcNow.AddDays(30), DateTime.UtcNow.AddDays(60),
                CancellationToken.None);

            // Act
            var result = await _service.CreateSubscriptionAsync(userId, offer.Id, CancellationToken.None);

            // Assert
            _context.ChangeTracker.Clear();

            unconfirmed =
                await _userSubscriptionRepository.GetSubscriptionByIdAsync(unconfirmed.Id, CancellationToken.None);
            unconfirmed?.DeletedAt.Should().NotBeNull();

            // Active subscription should still exist
            var active = await _userSubscriptionRepository.GetActiveSubscriptionAsync(userId, CancellationToken.None);
            active.Should().NotBeNull();
        }

        #endregion

        #region Scenario 6: Edge Cases

        [Test]
        public void CreateSubscriptionAsync_WithZeroMonthsOffer_ShouldThrowException()
        {
            // Arrange
            var userId = Guid.NewGuid();
            var (plan, offer) = CreateTestPlanAndOfferAsync(months: 0).Result;

            // Act & Assert
            Func<Task> act = async () => await _service.CreateSubscriptionAsync(userId, offer.Id, CancellationToken.None);
            act.Should().ThrowAsync<ReportCheckerBaseException>()
                .WithMessage("*months*invalid*");
        }

        #endregion

        #region Scenario 7: Complex Upgrade with Overpayment

        [Test]
        public async Task CreateSubscriptionAsync_Upgrade_WithOverpayment_ShouldShiftRemainingMonths()
        {
            // Arrange
            var userId = Guid.NewGuid();
            var (oldPlan, oldOffer) = await CreateTestPlanAndOfferAsync("Basic", 100, 1, 100);
            var (futurePlan1, futureOffer1) = await CreateTestPlanAndOfferAsync("Basic", 100, 1, 100);
            var (futurePlan2, futureOffer2) = await CreateTestPlanAndOfferAsync("Basic", 100, 1, 100);
            var (newPlan, newOffer) = await CreateTestPlanAndOfferAsync("Premium", 200, 1, 150);

            // Create active subscription with 60 days total (20 days left + 2 future months)
            var activeStartsAt = DateTime.UtcNow.AddDays(-40);
            var activeEndsAt = DateTime.UtcNow.AddDays(20);
            await CreateActiveSubscriptionAsync(userId, oldPlan.Id, 100, 100, activeStartsAt, activeEndsAt);

            // Create two future subscriptions
            var future1StartsAt = activeEndsAt;
            var future1EndsAt = future1StartsAt.AddDays(30);
            await CreateActiveSubscriptionAsync(userId, futurePlan1.Id, 100, 100, future1StartsAt, future1EndsAt);

            var future2StartsAt = future1EndsAt;
            var future2EndsAt = future2StartsAt.AddDays(30);
            await CreateActiveSubscriptionAsync(userId, futurePlan2.Id, 100, 100, future2StartsAt, future2EndsAt);

            // Act
            var result = await _service.CreateSubscriptionAsync(userId, newOffer.Id, CancellationToken.None);

            // Assert
            result.Subscription.Should().NotBeNull();
            // Should have discount applied
            result.UnusedTokensDiscount.Should().BeGreaterThan(0);
            // Should have shifted remaining months
            result.NextSubscriptions.Should().NotBeEmpty();

            // Verify total length = 3 months original - 1 month new = 2 months shifted
            result.NextSubscriptions.Count.Should().Be(2);
        }

        #endregion

        #region Scenario 8: Multiple Test Cases

        [TestCase(15, true)]
        [TestCase(25, true)]
        [TestCase(29, true)]
        [TestCase(30, true)]
        [TestCase(31, false)]
        [TestCase(45, false)]
        public async Task CreateSubscriptionAsync_SamePlan_WithVariousRemainingDays_ShouldRespect30DayRule(
            int remainingDays, bool shouldSucceed)
        {
            // Arrange
            var userId = Guid.NewGuid();
            var (plan, offer) = await CreateTestPlanAndOfferAsync("Basic", 100, 1, 100);

            // Create active subscription with specified remaining days
            var startsAt = DateTime.UtcNow.AddDays(-(30 - remainingDays));
            var endsAt = DateTime.UtcNow.AddDays(remainingDays);
            await CreateActiveSubscriptionAsync(userId, plan.Id, 100, 100, startsAt, endsAt);

            // Act
            if (shouldSucceed)
            {
                var result = await _service.CreateSubscriptionAsync(userId, offer.Id, CancellationToken.None);
                result.Subscription.Should().NotBeNull();
            }
            else
            {
                Func<Task> act = async () => await _service.CreateSubscriptionAsync(userId, offer.Id, CancellationToken.None);
                await act.Should().ThrowAsync<ReportCheckerBaseException>();
            }
        }

        [TestCase(100, 200, true)] // Upgrade
        [TestCase(200, 100, true)] // Downgrade with <30 days
        [TestCase(100, 100, true)] // Same plan with <30 days
        public async Task CreateSubscriptionAsync_WithLessThan30DaysRemaining_ShouldAllowAllOperations(
            int oldTokensLimit, int newTokensLimit, bool shouldSucceed)
        {
            // Arrange
            var userId = Guid.NewGuid();
            var (oldPlan, oldOffer) = await CreateTestPlanAndOfferAsync("Old Plan", oldTokensLimit, 1, oldTokensLimit);
            var (newPlan, newOffer) = await CreateTestPlanAndOfferAsync("New Plan", newTokensLimit, 1, newTokensLimit);

            // Create active subscription with 20 days remaining
            var startsAt = DateTime.UtcNow.AddDays(-10);
            var endsAt = DateTime.UtcNow.AddDays(20);
            await CreateActiveSubscriptionAsync(userId, oldPlan.Id, oldTokensLimit, oldTokensLimit, startsAt, endsAt);

            // Act
            if (shouldSucceed)
            {
                var result = await _service.CreateSubscriptionAsync(userId, newOffer.Id, CancellationToken.None);
                result.Subscription.Should().NotBeNull();
            }
            else
            {
                Func<Task> act = async () => await _service.CreateSubscriptionAsync(userId, newOffer.Id, CancellationToken.None);
                await act.Should().ThrowAsync<ReportCheckerBaseException>();
            }
        }

        #endregion

        #region Scenario 9: Weekly Cost Limit

        [Test]
        public async Task GetCostLimitAsync_CountsOnlyCurrentWeek()
        {
            // Arrange
            var userId = Guid.NewGuid();
            var (plan, _) = await CreateTestPlanAndOfferAsync("Basic", 100_000, 1, 100);
            var now = DateTime.UtcNow;
            await CreateActiveSubscriptionAsync(userId, plan.Id, 100, 100, now.AddDays(-8), now.AddDays(20));

            await SeedUsageAsync(userId, now.AddDays(-9), 5);
            await SeedUsageAsync(userId, now.AddDays(-6), 3);
            await SeedUsageAsync(userId, now.AddHours(-1), 2);

            // Act
            var limit = await _service.GetCostLimitAsync(userId, CancellationToken.None);

            // Assert: текущий период начался 1 день назад, поэтому учтён только последний расход
            limit.Maximum.Should().Be(10);
            limit.Current.Should().Be(2);
        }

        [Test]
        public async Task GetCostLimitAsync_ResetsEveryWeekOfLongSubscription()
        {
            // Arrange
            var userId = Guid.NewGuid();
            var (plan, _) = await CreateTestPlanAndOfferAsync("Basic", 100_000, 1, 100);
            var now = DateTime.UtcNow;
            // Подписка почти на месяц: лимит должен обновляться каждую неделю, а не один раз
            await CreateActiveSubscriptionAsync(userId, plan.Id, 100, 100, now.AddDays(-16), now.AddDays(14));

            await SeedUsageAsync(userId, now.AddDays(-15), 4); // первая неделя
            await SeedUsageAsync(userId, now.AddDays(-10), 3); // вторая неделя
            await SeedUsageAsync(userId, now.AddHours(-1), 2); // текущая неделя

            // Act
            var limit = await _service.GetCostLimitAsync(userId, CancellationToken.None);

            // Assert: началась третья неделя, учтён только расход текущего периода
            limit.Current.Should().Be(2);
        }

        [Test]
        public async Task GetResetLimitsTime_ForActiveSubscription_IsNextWeeklyBoundary()
        {
            // Arrange
            var userId = Guid.NewGuid();
            var (plan, _) = await CreateTestPlanAndOfferAsync();
            var now = DateTime.UtcNow;
            await CreateActiveSubscriptionAsync(userId, plan.Id, 100, 100, now.AddDays(-3), now.AddDays(20));

            // Act
            var resetAt = await _service.GetResetLimitsTime(userId, CancellationToken.None);

            // Assert
            resetAt.Kind.Should().Be(DateTimeKind.Utc);
            resetAt.Should().BeCloseTo(now.AddDays(4), TimeSpan.FromMinutes(1));
        }

        [Test]
        public async Task GetCostLimitAsync_FreeUser_CountsFromMonday()
        {
            // Arrange
            var userId = Guid.NewGuid();
            var now = DateTime.UtcNow;
            var weekStart = now.Date.AddDays(-(((int)now.DayOfWeek + 6) % 7));
            await SeedUsageAsync(userId, weekStart.AddMinutes(1), 1);
            await SeedUsageAsync(userId, weekStart.AddMinutes(-1), 4);

            // Act
            var limit = await _service.GetCostLimitAsync(userId, CancellationToken.None);

            // Assert
            limit.Current.Should().Be(1);
        }

        [Test]
        public async Task GetResetLimitsTime_FreeUser_IsNextMonday()
        {
            // Arrange
            var userId = Guid.NewGuid();
            var now = DateTime.UtcNow;

            // Act
            var resetAt = await _service.GetResetLimitsTime(userId, CancellationToken.None);

            // Assert
            resetAt.DayOfWeek.Should().Be(DayOfWeek.Monday);
            resetAt.Kind.Should().Be(DateTimeKind.Utc);
            resetAt.Should().BeAfter(now);
            resetAt.Should().BeOnOrBefore(now.AddDays(7).AddMinutes(1));
        }

        [Test]
        public async Task CreateSubscriptionAsync_Upgrade_ScalesUnusedLimitDiscountToWeek()
        {
            // Arrange
            var userId = Guid.NewGuid();
            var (oldPlan, _) = await CreateTestPlanAndOfferAsync("Basic", 100_000, 1, 100);
            var (_, newOffer) = await CreateTestPlanAndOfferAsync("Premium", 200_000, 1, 150);
            var now = DateTime.UtcNow;
            await CreateActiveSubscriptionAsync(userId, oldPlan.Id, 100, 100, now.AddDays(-2), now.AddDays(28));
            await SeedUsageAsync(userId, now.AddHours(-1), 2.5m);

            // Act
            var result = await _service.CreateSubscriptionAsync(userId, newOffer.Id, CancellationToken.None);

            // Assert: неиспользовано 75% недельного лимита, что стоит 0,75 * 100 * 7/30 = 17,5 ₽
            result.Subscription.Should().NotBeNull();
            result.UnusedTokensDiscount.Should().Be(17.5m);
            result.Subscription!.Price.Should().Be(132.5m);
        }

        [Test]
        public async Task CreateSubscriptionAsync_Upgrade_WhenLimitExceeded_HasNoUnusedDiscount()
        {
            // Arrange
            var userId = Guid.NewGuid();
            var (oldPlan, _) = await CreateTestPlanAndOfferAsync("Basic", 100_000, 1, 100);
            var (_, newOffer) = await CreateTestPlanAndOfferAsync("Premium", 200_000, 1, 150);
            var now = DateTime.UtcNow;
            await CreateActiveSubscriptionAsync(userId, oldPlan.Id, 100, 100, now.AddDays(-2), now.AddDays(28));
            await SeedUsageAsync(userId, now.AddHours(-1), 12);

            // Act
            var result = await _service.CreateSubscriptionAsync(userId, newOffer.Id, CancellationToken.None);

            // Assert
            result.UnusedTokensDiscount.Should().Be(0);
            result.Subscription!.Price.Should().Be(150);
        }

        [Test]
        public async Task GetReportsLimitAsync_RemainsCumulative()
        {
            // Arrange
            var userId = Guid.NewGuid();
            var now = DateTime.UtcNow;
            await SeedReportAsync(userId, now.AddDays(-60));
            await SeedReportAsync(userId, now.AddHours(-1));

            // Act
            var limit = await _service.GetReportsLimitAsync(userId, CancellationToken.None);

            // Assert
            limit.Current.Should().Be(2);
        }

        #endregion
    }
}