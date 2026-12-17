using Acxess.Membership.Infrastructure.BackgroundJobs;
using FluentAssertions;

namespace Acxess.UnitTests.Membership.BackgroundJobs;

// Spec 004, R1 and R5. Mexico City is UTC-6 all year, so Saturday 12:00 there is 18:00 UTC.
public class WeeklySummaryWorkerTests
{
    private const string Mexico = "America/Mexico_City";

    [Theory]
    [InlineData("2026-12-18T16:00:00Z", "2026-12-19T18:00:00Z")] // Friday: tomorrow
    [InlineData("2026-12-19T17:59:00Z", "2026-12-19T18:00:00Z")] // Saturday 11:59: today
    [InlineData("2026-12-19T18:00:00Z", "2026-12-26T18:00:00Z")] // Saturday 12:00: it already ran, next week
    [InlineData("2026-12-20T16:00:00Z", "2026-12-26T18:00:00Z")] // Sunday: next Saturday
    [InlineData("2026-12-20T03:00:00Z", "2026-12-26T18:00:00Z")] // Saturday 21:00 in Mexico, already Sunday in UTC
    public void NextRunUtc_IsTheNextSaturdayAtNoonOfTheGym(string now, string expected)
    {
        WeeklySummaryWorker.NextRunUtc(Utc(now), Mexico).Should().Be(Utc(expected));
    }

    [Fact]
    public void FromUtc_IsOneWeekEarlier()
    {
        WeeklySummaryWorker.FromUtc(Utc("2026-12-19T18:00:00Z"), Mexico).Should().Be(Utc("2026-12-12T18:00:00Z"));
    }

    [Fact]
    public void FromUtc_KeepsTheGymNoonAcrossAClockChange()
    {
        // New York changes to summer time on Sunday 2027-03-14: noon is 17:00 UTC before, 16:00 UTC after.
        WeeklySummaryWorker.FromUtc(Utc("2027-03-20T16:00:00Z"), "America/New_York").Should().Be(Utc("2027-03-13T17:00:00Z"));
    }

    private static DateTime Utc(string value) => DateTime.Parse(value, null, System.Globalization.DateTimeStyles.AdjustToUniversal);
}
