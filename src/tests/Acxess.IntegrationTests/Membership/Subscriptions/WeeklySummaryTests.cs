using System.Globalization;
using Acxess.IntegrationTests.Setup;
using Acxess.Membership.Application.Features.Subscriptions.Queries;
using Acxess.Membership.Domain.Entities;
using Acxess.Membership.Infrastructure.Persistence;
using Acxess.Shared.Abstractions;
using Acxess.Shared.Enums;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Moq;

namespace Acxess.IntegrationTests.Membership.Subscriptions;

// Spec 004, AC2 and AC3. The week is Saturday 2026-12-12 12:00 to Saturday 2026-12-19 12:00 in Mexico City (UTC-6).
[Collection("IntegrationTests")]
public class WeeklySummaryTests(CustomWebApplicationFactory factory) : IAsyncLifetime
{
    private static readonly DateTime From = Utc("2026-12-12T18:00");
    private static readonly DateTime To = Utc("2026-12-19T18:00");

    public Task InitializeAsync() => factory.ResetDatabaseAsync();

    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task Renewals_And_New_Members_Count_Only_The_Window_Of_The_Branch_And_Not_Cancelled()
    {
        using var scope = factory.Services.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<MembershipModuleContext>();
        var companion = Member.Create(1, "Companion", "Prueba", 1, Utc("2026-11-01T18:00"));
        context.Members.Add(companion);
        await context.SaveChangesAsync();

        var groupOwner = Old("GroupOwner");
        groupOwner.Subscribe(1, "Grupal", 800m, 1, 1, DurationSubscriptionUnit.Months, [companion.IdMember], [], Utc("2026-12-13T16:00"));
        var cancelledRenewal = Old("CancelledRenewal");
        cancelledRenewal.Subscribe(1, "Mensualidad", 450m, 1, 1, DurationSubscriptionUnit.Months, [], [], Utc("2026-12-14T16:00"));
        cancelledRenewal.OwnedSubscriptions.Single().Cancel("Error al cobrar", 1, Utc("2026-12-14T17:00"));
        var cancelledLongAgo = Old("CancelledLongAgo");
        cancelledLongAgo.Subscribe(1, "Mensualidad", 450m, 1, 1, DurationSubscriptionUnit.Months, [], [], Utc("2026-12-01T16:00"));
        cancelledLongAgo.OwnedSubscriptions.Single().Cancel("Error al cobrar", 1, Utc("2026-12-01T17:00"));

        context.Members.AddRange(
            Old("Renewal", "2026-12-14T16:00"),
            Old("Saturday1230", "2026-12-19T18:30"),
            Old("BeforeTheWindow", "2026-12-12T17:59"),
            Old("OtherBranch", "2026-12-14T16:00", tenant: 2),
            groupOwner, cancelledRenewal, cancelledLongAgo,
            New("NewWithSale", "2026-12-15T16:00", sale: true),
            New("NewWithoutSale", "2026-12-15T16:00", sale: false),
            New("NewDeleted", "2026-12-15T16:00", sale: true, delete: true),
            New("NewSaturday1230", "2026-12-19T18:30", sale: true),
            New("NewOtherBranch", "2026-12-15T16:00", sale: true, tenant: 2));
        await context.SaveChangesAsync();
        var cancelledIds = new[] { cancelledRenewal, cancelledLongAgo }.Select(m => m.OwnedSubscriptions.Single().IdSubscription).ToList();

        var summary = await GetAsync(context);

        summary.Renewals.Should().Be(2); // "Renewal" and the group, once
        summary.NewMembers.Should().Be(1);
        // Only cancelled sales of the window or later matter: older payments are outside the window anyway.
        summary.CancelledSubscriptionIds.Should().Equal(cancelledIds[0]);
    }

    [Fact]
    public async Task The_List_Has_Who_Expired_Between_4_And_30_Days_Ago_Most_Recent_First()
    {
        using var scope = factory.Services.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<MembershipModuleContext>();
        var renewed = Ended("Renewed", "2026-12-10T20:00");
        renewed.Subscribe(1, "Mensualidad", 450m, 1, 1, DurationSubscriptionUnit.Months, [], [], Utc("2026-12-19T17:00"));
        context.Members.AddRange(
            Ended("Ended29DaysAgo", "2026-11-20T20:00"),
            Ended("Ended4DaysAgo", "2026-12-15T20:00"),
            Ended("Ended10DaysAgo", "2026-12-09T20:00"),
            Ended("Ended2DaysAgo", "2026-12-17T20:00"),
            Ended("Ended31DaysAgo", "2026-11-18T20:00"),
            Ended("Cancelled", "2026-12-12T20:00", cancel: true),
            Ended("Deleted", "2026-12-09T20:00", delete: true),
            Ended("OtherBranch", "2026-12-09T20:00", tenant: 2),
            Ended("NeverPaid", null),
            renewed);
        await context.SaveChangesAsync();

        var summary = await GetAsync(context);

        summary.ExpiredNames.Select(n => n.Split(' ')[0]).Should().Equal("Ended4DaysAgo", "Ended10DaysAgo", "Ended29DaysAgo");
    }

    private static async Task<WeeklySummaryDto> GetAsync(MembershipModuleContext context)
        => (await new GetWeeklySummaryHandler(context, Clock())
            .Handle(new GetWeeklySummaryQuery(From, To) { IdTenant = 1 }, CancellationToken.None)).Value;

    // A member registered before the week who bought a month at "soldAt" (or never).
    private static Member Old(string name, string? soldAt = null, int tenant = 1)
    {
        var member = Member.Create(tenant, name, "Prueba", 1, Utc("2026-11-01T18:00"));
        if (soldAt is not null)
            member.Subscribe(1, "Mensualidad", 450m, 1, 1, DurationSubscriptionUnit.Months, [], [], Utc(soldAt));
        return member;
    }

    // A member registered in the week, with or without a sale.
    private static Member New(string name, string registeredAt, bool sale, bool delete = false, int tenant = 1)
    {
        var member = Member.Create(tenant, name, "Prueba", 1, Utc(registeredAt));
        if (sale) member.Subscribe(1, "Mensualidad", 450m, 1, 1, DurationSubscriptionUnit.Months, [], [], Utc(registeredAt));
        if (delete) member.Delete(1);
        return member;
    }

    // A 10-day membership that ends at "end".
    private static Member Ended(string name, string? end, bool cancel = false, bool delete = false, int tenant = 1)
    {
        var member = Member.Create(tenant, name, "Prueba", 1, Utc("2026-10-01T18:00"));
        if (end is not null)
        {
            member.Subscribe(1, "Mensualidad", 450m, 10, 1, DurationSubscriptionUnit.Days, [], [], Utc(end).AddDays(-10));
            if (cancel) member.OwnedSubscriptions.Single().Cancel("Error al cobrar", 1, Utc("2026-12-13T18:00"));
        }
        if (delete) member.Delete(1);
        return member;
    }

    // "Today" is Saturday 2026-12-19 at the gym.
    private static ITimeService Clock()
    {
        var clock = new Mock<ITimeService>();
        clock.Setup(t => t.GetLocalTodayAsync(1, It.IsAny<CancellationToken>())).ReturnsAsync(new DateTime(2026, 12, 19));
        clock.Setup(t => t.GetTenantTimeZoneIdAsync(1, It.IsAny<CancellationToken>())).ReturnsAsync("America/Mexico_City");
        return clock.Object;
    }

    private static DateTime Utc(string date)
        => DateTime.Parse(date, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal);
}
