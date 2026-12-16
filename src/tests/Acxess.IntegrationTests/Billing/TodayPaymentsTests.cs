using System.Globalization;
using Acxess.Billing.Application.Features.Transactions.Queries;
using Acxess.Billing.Domain.Entities;
using Acxess.Billing.Infrastructure.Persistence;
using Acxess.IntegrationTests.Setup;
using Acxess.Membership.Application.Features.Subscriptions.Queries;
using Acxess.Membership.Domain.Entities;
using Acxess.Membership.Infrastructure.Persistence;
using Acxess.Shared.Abstractions;
using Acxess.Shared.Enums;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Moq;

namespace Acxess.IntegrationTests.Billing;

// Spec 002, R16 and AC19. "Now" is 2026-06-15 12:00 in Mexico City (UTC-6).
[Collection("IntegrationTests")]
public class TodayPaymentsTests(CustomWebApplicationFactory factory) : IAsyncLifetime
{
    private static readonly DateTime Now = Utc("2026-06-15T18:00");

    public Task InitializeAsync() => factory.ResetDatabaseAsync();

    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task Only_Todays_Payments_Of_The_Branch_That_Were_Not_Cancelled_Count()
    {
        using var scope = factory.Services.CreateScope();
        var membership = scope.ServiceProvider.GetRequiredService<MembershipModuleContext>();
        var cancelledToday = CancelledMember(Now);
        var cancelledYesterday = CancelledMember(Utc("2026-06-15T05:00"));
        membership.Members.AddRange(cancelledToday, cancelledYesterday);
        await membership.SaveChangesAsync();
        var cancelledTodayId = cancelledToday.OwnedSubscriptions.Single().IdSubscription;

        var billing = scope.ServiceProvider.GetRequiredService<BillingModuleContext>();
        var visit = Payment(1, "Visit at noon", "2026-06-15T17:00");
        visit.AddOnItem(1, "Visita", 1, 100m);
        billing.MemberTransactions.AddRange(
            visit,
            Sale(1, "At midnight", "2026-06-15T06:00", subscriptionId: 9001),
            Sale(1, "Yesterday 23:30", "2026-06-15T05:30", subscriptionId: 9002),
            Sale(2, "Other branch", "2026-06-15T17:00", subscriptionId: 9003),
            Sale(1, "Cancelled", "2026-06-15T17:30", subscriptionId: cancelledTodayId));
        await billing.SaveChangesAsync();

        var clock = Clock();
        var cancelled = (await new GetSubscriptionsCancelledTodayHandler(membership, clock)
            .Handle(new GetSubscriptionsCancelledTodayQuery { IdTenant = 1 }, CancellationToken.None)).Value;
        var today = await new GetTodayPaymentsHandler(billing, clock)
            .Handle(new GetTodayPaymentsQuery(cancelled) { IdTenant = 1 }, CancellationToken.None);

        cancelled.Should().Equal(cancelledTodayId);
        today.Payments.Select(p => p.Member).Should().Equal("Visit at noon", "At midnight");
        today.Payments.Select(p => p.Concept).Should().Equal("Visita", "Mensualidad");
        today.Total.Should().Be(550m);
    }

    private static Member CancelledMember(DateTime cancelledAt)
    {
        var member = Member.Create(1, "Ana", "Prueba", 1, Now);
        member.Subscribe(1, "Mensualidad", 450m, 1, 1, DurationSubscriptionUnit.Months, [], [], Utc("2026-06-10T18:00"));
        member.OwnedSubscriptions.Single().Cancel("Error al cobrar", 1, cancelledAt);
        return member;
    }

    private static MemberTransaction Payment(int tenant, string member, string date)
        => MemberTransaction.Create(tenant, null, member, 1, 0, 1, Utc(date));

    private static MemberTransaction Sale(int tenant, string member, string date, int subscriptionId)
    {
        var payment = Payment(tenant, member, date);
        payment.AddSubscriptionItem(subscriptionId, "Mensualidad", 450m);
        return payment;
    }

    private static ITimeService Clock()
    {
        var clock = new Mock<ITimeService>();
        clock.Setup(t => t.GetLocalTodayAsync(1, It.IsAny<CancellationToken>())).ReturnsAsync(new DateTime(2026, 6, 15));
        clock.Setup(t => t.GetTenantTimeZoneIdAsync(1, It.IsAny<CancellationToken>())).ReturnsAsync("America/Mexico_City");
        clock.Setup(t => t.ConvertDateFromZoneId(It.IsAny<DateTime>(), It.IsAny<string>()))
            .Returns((DateTime utc, string _) => utc.AddHours(-6));
        return clock.Object;
    }

    private static DateTime Utc(string date)
        => DateTime.Parse(date, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal);
}
