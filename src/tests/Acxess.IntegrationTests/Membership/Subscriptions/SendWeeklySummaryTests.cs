using System.Globalization;
using Acxess.Billing.Domain.Entities;
using Acxess.Billing.Infrastructure.Persistence;
using Acxess.Billing.Infrastructure.Services;
using Acxess.IntegrationTests.Setup;
using Acxess.Membership.Application.Features.Subscriptions.Commands;
using Acxess.Membership.Application.Features.Subscriptions.Queries;
using Acxess.Membership.Domain.Entities;
using Acxess.Membership.Infrastructure.Persistence;
using Acxess.Shared.Abstractions;
using Acxess.Shared.Enums;
using Acxess.Shared.IntegrationServices;
using FluentAssertions;
using MediatR;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

namespace Acxess.IntegrationTests.Membership.Subscriptions;

// Spec 004, AC4 and R3, R4. The week is Saturday 2026-12-12 12:00 to Saturday 2026-12-19 12:00 in Mexico City (UTC-6).
[Collection("IntegrationTests")]
public class SendWeeklySummaryTests(CustomWebApplicationFactory factory) : IAsyncLifetime
{
    private static readonly DateTime From = Utc("2026-12-12T18:00");
    private static readonly DateTime To = Utc("2026-12-19T18:00");

    public Task InitializeAsync() => factory.ResetDatabaseAsync();

    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task A_Branch_With_Sales_Gets_One_Message_Per_Admin_With_A_Phone()
    {
        using var scope = factory.Services.CreateScope();
        var membership = scope.ServiceProvider.GetRequiredService<MembershipModuleContext>();
        var billing = scope.ServiceProvider.GetRequiredService<BillingModuleContext>();
        membership.Members.Add(Old("Renewal", sold: "2026-12-14T16:00"));
        billing.MemberTransactions.Add(Sale("2026-12-14T16:00", 450m));
        await membership.SaveChangesAsync();
        await billing.SaveChangesAsync();
        var sender = new FakeSender();

        var result = await Handler(membership, billing, sender, Admins(("Ana", "+52 221 111 1111"), ("Sin teléfono", " "), ("Luis", "+52 221 222 2222")))
            .Handle(new SendWeeklySummaryCommand(From, To) { IdTenant = 1 }, CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        sender.Sent.Select(m => m.AdminName).Should().Equal("Ana", "Luis");
        sender.Sent.Should().OnlyContain(m => m.TenantName == "Box Demo" && m.Renewals == 1 && m.NewMembers == 0 && m.Money == 450m && m.ExpiredNames.Count == 0);
    }

    [Fact]
    public async Task A_Branch_With_Only_The_List_Gets_One_Message()
    {
        using var scope = factory.Services.CreateScope();
        var membership = scope.ServiceProvider.GetRequiredService<MembershipModuleContext>();
        var billing = scope.ServiceProvider.GetRequiredService<BillingModuleContext>();
        membership.Members.Add(Old("Ended4DaysAgo", sold: "2026-11-15T16:00", months: 1));
        await membership.SaveChangesAsync();
        var sender = new FakeSender();

        await Handler(membership, billing, sender, Admins(("Ana", "+52 221 111 1111")))
            .Handle(new SendWeeklySummaryCommand(From, To) { IdTenant = 1 }, CancellationToken.None);

        var message = sender.Sent.Should().ContainSingle().Subject;
        (message.Renewals, message.NewMembers, message.Money).Should().Be((0, 0, 0m));
        message.ExpiredNames.Should().Equal("Ended4DaysAgo Prueba");
    }

    [Fact]
    public async Task A_Branch_With_No_Sales_And_Nobody_In_The_List_Gets_No_Message()
    {
        using var scope = factory.Services.CreateScope();
        var membership = scope.ServiceProvider.GetRequiredService<MembershipModuleContext>();
        var billing = scope.ServiceProvider.GetRequiredService<BillingModuleContext>();
        membership.Members.Add(Old("StillActive", sold: "2026-12-05T16:00", months: 2)); // sold before the week, ends in February
        await membership.SaveChangesAsync();
        var sender = new FakeSender();

        var result = await Handler(membership, billing, sender, Admins(("Ana", "+52 221 111 1111")))
            .Handle(new SendWeeklySummaryCommand(From, To) { IdTenant = 1 }, CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        sender.Sent.Should().BeEmpty();
    }

    [Fact]
    public async Task A_Failed_Send_Does_Not_Stop_The_Next_Admin()
    {
        using var scope = factory.Services.CreateScope();
        var membership = scope.ServiceProvider.GetRequiredService<MembershipModuleContext>();
        var billing = scope.ServiceProvider.GetRequiredService<BillingModuleContext>();
        membership.Members.Add(Old("Renewal", sold: "2026-12-14T16:00"));
        await membership.SaveChangesAsync();
        var sender = new FakeSender { FailFor = "Ana" };

        var result = await Handler(membership, billing, sender, Admins(("Ana", "+52 221 111 1111"), ("Luis", "+52 221 222 2222")))
            .Handle(new SendWeeklySummaryCommand(From, To) { IdTenant = 1 }, CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        sender.Sent.Select(m => m.AdminName).Should().Equal("Ana", "Luis");
    }

    private static SendWeeklySummaryHandler Handler(
        MembershipModuleContext membership, BillingModuleContext billing, FakeSender sender, IIdentityIntegrationService identity)
    {
        // The real query on the real database; only the clock, the admins and the WhatsApp sender are replaced.
        var mediator = new Mock<IMediator>();
        mediator.Setup(m => m.Send(It.IsAny<GetWeeklySummaryQuery>(), It.IsAny<CancellationToken>()))
            .Returns((GetWeeklySummaryQuery q, CancellationToken ct) => new GetWeeklySummaryHandler(membership, Clock()).Handle(q, ct));

        return new SendWeeklySummaryHandler(
            mediator.Object,
            new BillingIntegrationService(billing, NullLogger<BillingIntegrationService>.Instance),
            identity,
            sender,
            NullLogger<SendWeeklySummaryHandler>.Instance);
    }

    private static IIdentityIntegrationService Admins(params (string Name, string Phone)[] admins)
    {
        var identity = new Mock<IIdentityIntegrationService>();
        identity.Setup(i => i.GetTenantAdminsContactsAsync(It.IsAny<List<int>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync([new TenantAdminContactIntegrationDto(1, "Box Demo", admins.Select(a => new AdminContactIntegrationDto(a.Name, a.Phone)).ToList())]);
        return identity.Object;
    }

    // A member registered before the week who bought "months" months at "sold".
    private static Member Old(string name, string sold, int months = 1)
    {
        var member = Member.Create(1, name, "Prueba", 1, Utc("2026-11-01T18:00"));
        member.Subscribe(1, "Mensualidad", 450m, months, 1, DurationSubscriptionUnit.Months, [], [], Utc(sold));
        return member;
    }

    private static MemberTransaction Sale(string date, decimal price)
    {
        var payment = MemberTransaction.Create(1, null, "Prueba", 1, 0, 1, Utc(date));
        payment.AddSubscriptionItem(9001, "Mensualidad", price);
        return payment;
    }

    private static ITimeService Clock()
    {
        var clock = new Mock<ITimeService>();
        clock.Setup(t => t.GetLocalTodayAsync(1, It.IsAny<CancellationToken>())).ReturnsAsync(new DateTime(2026, 12, 19));
        clock.Setup(t => t.GetTenantTimeZoneIdAsync(1, It.IsAny<CancellationToken>())).ReturnsAsync("America/Mexico_City");
        return clock.Object;
    }

    private static DateTime Utc(string date)
        => DateTime.Parse(date, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal);

    private sealed class FakeSender : ISendRemindersService
    {
        public List<WeeklySummary> Sent { get; } = [];
        public string? FailFor { get; init; }

        public Task<bool> SendWeeklySummaryAsync(WeeklySummary summary, CancellationToken cancellationToken = default)
        {
            Sent.Add(summary);
            return Task.FromResult(summary.AdminName != FailFor);
        }

        public Task<bool> SendExpirationReportAsync(ExpirationReport report, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();
    }
}
