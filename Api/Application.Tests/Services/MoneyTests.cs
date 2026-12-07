using FluentAssertions;
using NUnit.Framework;
using ReportChecker.Models;

namespace Application.Tests.Services;

[TestFixture]
public class MoneyTests
{
    [TestCase(0, 0)]
    [TestCase(0.0001, 100)]
    [TestCase(5.0954, 5_095_400)]
    [TestCase(57.6789, 57_678_900)]
    [TestCase(1.234567, 1_234_567)]
    public void ToMicroRub_ConvertsRubles(decimal rub, long expected)
    {
        Money.ToMicroRub(rub).Should().Be(expected);
    }

    [TestCase(0, 0)]
    [TestCase(100, 1)]
    [TestCase(1234, 12)]
    [TestCase(57_678_900, 576_789)]
    public void LegacyUnits_Roundtrip(long microRub, int expectedUnits)
    {
        Money.ToLegacyUnits(microRub).Should().Be(expectedUnits);
        Money.FromLegacyUnits(expectedUnits).Should().BeLessThanOrEqualTo(microRub);
    }

    [Test]
    public void ToLegacyUnits_ClampsToIntMax()
    {
        Money.ToLegacyUnits(1_000_000_000_000_000L).Should().Be(int.MaxValue);
        Money.ToLegacyUnits(1_000_000m).Should().Be(int.MaxValue);
    }

    [Test]
    public void ToRub_ConvertsBackExactly()
    {
        Money.ToRub(Money.ToMicroRub(57.6789m)).Should().Be(57.6789m);
        Money.ToRub(Money.ToMicroRub(1.234567m)).Should().Be(1.234567m);
    }

    [Test]
    public void ToCredits_UsesConfiguredRate()
    {
        Money.ToCredits(40m, Money.DefaultRubPerCredit).Should().Be(400_000m);
        Money.ToCredits(5m, 0.01m).Should().Be(500m);
    }

    [Test]
    public void ToCredits_WithZeroRate_ReturnsZero()
    {
        Money.ToCredits(40m, 0m).Should().Be(0);
    }
}
