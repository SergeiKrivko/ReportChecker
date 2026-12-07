using FluentAssertions;
using NUnit.Framework;
using ReportChecker.DataAccess.Extensions;
using ReportChecker.Models;

namespace Application.Tests.Repositories;

[TestFixture]
public class CalendarIntervalsTests
{
    private static readonly DateTime Start = new(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);

    [Test]
    public void ResolveGrain_PicksHourDayWeekBySpan()
    {
        CalendarIntervals.ResolveGrain(Start, Start.AddDays(1)).Should().Be(LlmUsageIntervalGrain.Hour);
        CalendarIntervals.ResolveGrain(Start, Start.AddDays(30)).Should().Be(LlmUsageIntervalGrain.Day);
        CalendarIntervals.ResolveGrain(Start, Start.AddDays(200)).Should().Be(LlmUsageIntervalGrain.Week);
    }

    [Test]
    public void ResolveGrain_KeepsExplicitGrain()
    {
        CalendarIntervals.ResolveGrain(Start, Start.AddDays(1), LlmUsageIntervalGrain.Day)
            .Should().Be(LlmUsageIntervalGrain.Day);
    }

    [Test]
    public void ResolveGrain_CoarsensHourlyGrainForLongSpan()
    {
        CalendarIntervals.ResolveGrain(Start, Start.AddDays(100), LlmUsageIntervalGrain.Hour)
            .Should().Be(LlmUsageIntervalGrain.Day);
    }

    [Test]
    public void ResolveTimeZone_FallsBackToUtc()
    {
        CalendarIntervals.ResolveTimeZone(null).Should().Be(TimeZoneInfo.Utc);
        CalendarIntervals.ResolveTimeZone("Not/AZone").Should().Be(TimeZoneInfo.Utc);
    }
}
