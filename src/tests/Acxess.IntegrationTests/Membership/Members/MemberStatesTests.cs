using System.Globalization;
using Acxess.IntegrationTests.Setup;
using Acxess.Membership.Application.Features.Dashboard.Queries;
using Acxess.Membership.Application.Features.Members.Queries;
using Acxess.Membership.Domain.Entities;
using Acxess.Membership.Infrastructure.Persistence;
using Acxess.Shared.Abstractions;
using Acxess.Shared.Enums;
using FluentAssertions;
using MediatR;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

namespace Acxess.IntegrationTests.Membership.Members;

// Spec 002, R11 and R12: one rule for Al corriente, Por vencer, Vencido and Inactivo.
// "Now" is 2026-06-15 12:00 in Mexico City (UTC-6), so the gym's day starts at 06:00 UTC.
[Collection("IntegrationTests")]
public class MemberStatesTests(CustomWebApplicationFactory factory) : IAsyncLifetime
{
    private static readonly DateTime Now = Utc("2026-06-15T18:00");

    public async Task InitializeAsync()
    {
        await factory.ResetDatabaseAsync();
        using var scope = factory.Services.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<MembershipModuleContext>();
        context.Members.AddRange(
            WithEnd("EndsNextMonth", "2026-07-15T20:00"),
            WithEnd("EndsToday", "2026-06-15T23:00"),
            WithEnd("EndsInSevenDays", "2026-06-22T20:00"),
            WithEnd("EndsInEightDays", "2026-06-23T20:00"),
            WithEnd("EndedThisMorning", "2026-06-15T10:00"),
            WithEnd("Ended30DaysAgo", "2026-05-16T20:00"),
            WithEnd("Ended31DaysAgo", "2026-05-15T20:00"),
            WithEnd("Cancelled", "2026-06-10T20:00", cancel: true),
            WithEnd("Deleted", "2026-07-15T20:00", delete: true),
            WithEnd("NeverPaid", null));
        await context.SaveChangesAsync();
    }

    public Task DisposeAsync() => Task.CompletedTask;

    [Theory]
    [InlineData("active", "EndsNextMonth", "EndsToday", "EndsInSevenDays", "EndsInEightDays")]
    [InlineData("expiring", "EndsToday", "EndsInSevenDays")]
    [InlineData("expired", "EndedThisMorning", "Ended30DaysAgo")]
    [InlineData("inactive", "Ended31DaysAgo", "Cancelled", "NeverPaid")]
    [InlineData("deleted", "Deleted")]
    [InlineData("all", "EndsNextMonth", "EndsToday", "EndsInSevenDays", "EndsInEightDays", "EndedThisMorning",
        "Ended30DaysAgo", "Ended31DaysAgo", "Cancelled", "NeverPaid")]
    public async Task Each_Filter_Lists_Its_Members_And_Each_Counter_Matches_Its_List(string filter, params string[] expected)
    {
        var response = await GetAsync(filter);

        response.Members.Select(m => m.FullName.Split(' ')[0]).Should().BeEquivalentTo(expected);
        (response.ActiveCount, response.ExpiringCount, response.ExpiredCount, response.InactiveCount, response.DeletedCount)
            .Should().Be((4, 2, 2, 3, 1));
    }

    [Fact]
    public async Task An_Inactive_Member_Is_Found_To_Renew()
    {
        using var scope = factory.Services.CreateScope();
        var result = await scope.ServiceProvider.GetRequiredService<IMediator>().Send(new GetMemberToRenewQuery("Ended31DaysAgo"));

        result.Value.Select(m => m.FirstName).Should().Equal("Ended31DaysAgo");
    }

    // AC11: the home and the list count the same.
    [Fact]
    public async Task The_Home_Indicators_Match_The_List()
    {
        using var scope = factory.Services.CreateScope();
        var handler = new GetDashboardStatsHandler(scope.ServiceProvider.GetRequiredService<MembershipModuleContext>(), Clock());

        var home = (await handler.Handle(new GetDashboardStatsQuery { IdTenant = 1 }, CancellationToken.None)).Value;

        (home.ActiveMembers, home.ExpiringSoon, home.ExpiredMembers).Should().Be((4, 2, 2));
    }

    // AC15: today, then the last 7 days (most recent first), then the next 7 (soonest first).
    [Fact]
    public async Task The_Home_List_Follows_The_Order_To_Renew()
    {
        using var scope = factory.Services.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<MembershipModuleContext>();
        var renewed = WithEnd("Renewed", "2026-06-14T20:00");
        renewed.Subscribe(1, "Mensualidad", 450m, 1, 1, DurationSubscriptionUnit.Months, [], [], Now);
        context.Members.AddRange(
            renewed,
            WithEnd("Ended7DaysAgo", "2026-06-08T06:00"),
            WithEnd("Ended8DaysAgo", "2026-06-08T05:00"),
            WithEnd("Ended1DayAgo", "2026-06-14T20:00"),
            WithEnd("EndsTomorrow", "2026-06-16T20:00"));
        await context.SaveChangesAsync();

        var home = (await new GetDashboardStatsHandler(context, Clock())
            .Handle(new GetDashboardStatsQuery { IdTenant = 1 }, CancellationToken.None)).Value;

        home.ToRenew.Select(m => (m.FullName.Split(' ')[0], m.DaysLeft)).Should().Equal(
            ("EndedThisMorning", 0), ("EndsToday", 0),
            ("Ended1DayAgo", -1), ("Ended7DaysAgo", -7),
            ("EndsTomorrow", 1), ("EndsInSevenDays", 7));
        home.InactiveMembers.Should().Be(3);
    }

    private static ITimeService Clock()
    {
        var clock = new Mock<ITimeService>();
        clock.Setup(t => t.GetUtcNow()).Returns(Now);
        clock.Setup(t => t.GetLocalTodayAsync(1, It.IsAny<CancellationToken>())).ReturnsAsync(new DateTime(2026, 6, 15));
        clock.Setup(t => t.GetTenantTimeZoneIdAsync(1, It.IsAny<CancellationToken>())).ReturnsAsync("America/Mexico_City");
        clock.Setup(t => t.ConvertDateFromZoneId(It.IsAny<DateTime>(), It.IsAny<string>()))
            .Returns((DateTime utc, string _) => utc.AddHours(-6));
        return clock.Object;
    }

    private async Task<Acxess.Membership.Application.Features.Members.DTOs.MembersResponse> GetAsync(string filter)
    {
        using var scope = factory.Services.CreateScope();
        var handler = new GetMembersHandler(
            scope.ServiceProvider.GetRequiredService<MembershipModuleContext>(),
            scope.ServiceProvider.GetRequiredService<ICurrentTenant>(),
            NullLogger<GetMembersHandler>.Instance,
            Clock());
        var result = await handler.Handle(new GetMembersQuery(null, 1, 50, filter) { IdTenant = 1 }, CancellationToken.None);
        return result.Value;
    }

    // A 10-day membership that ends at "end"; cancelled or not.
    private static Member WithEnd(string name, string? end, bool cancel = false, bool delete = false)
    {
        var member = Member.Create(1, name, "Prueba", 1, Now);
        if (end is not null)
        {
            member.Subscribe(1, "Mensualidad", 450m, 10, 1, DurationSubscriptionUnit.Days, [], [], Utc(end).AddDays(-10));
            if (cancel) member.OwnedSubscriptions.Single().Cancel("Error al cobrar", 1, Now);
        }
        if (delete) member.Delete(1);
        return member;
    }

    private static DateTime Utc(string date)
        => DateTime.Parse(date, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal);
}
