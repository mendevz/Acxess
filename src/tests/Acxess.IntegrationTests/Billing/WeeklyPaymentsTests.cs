using System.Globalization;
using Acxess.Billing.Domain.Entities;
using Acxess.Billing.Infrastructure.Persistence;
using Acxess.Billing.Infrastructure.Services;
using Acxess.IntegrationTests.Setup;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace Acxess.IntegrationTests.Billing;

// Spec 004, AC2. The week is Saturday 2026-12-12 12:00 to Saturday 2026-12-19 12:00 in Mexico City (UTC-6).
[Collection("IntegrationTests")]
public class WeeklyPaymentsTests(CustomWebApplicationFactory factory) : IAsyncLifetime
{
    private static readonly DateTime From = Utc("2026-12-12T18:00");
    private static readonly DateTime To = Utc("2026-12-19T18:00");

    public Task InitializeAsync() => factory.ResetDatabaseAsync();

    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task The_Total_Counts_Only_The_Window_Of_The_Branch_Without_Cancelled_Sales()
    {
        using var scope = factory.Services.CreateScope();
        var billing = scope.ServiceProvider.GetRequiredService<BillingModuleContext>();
        billing.MemberTransactions.AddRange(
            Sale(1, "2026-12-12T18:00", 450m, subscriptionId: 1),   // the start counts
            Sale(1, "2026-12-15T17:00", 500m, subscriptionId: 2),
            Sale(1, "2026-12-19T17:59", 50m, subscriptionId: 3),
            Sale(1, "2026-12-19T18:00", 999m, subscriptionId: 4),   // the end belongs to the next week
            Sale(1, "2026-12-19T18:30", 999m, subscriptionId: 5),   // Saturday 12:30
            Sale(1, "2026-12-12T17:59", 999m, subscriptionId: 6),
            Sale(2, "2026-12-15T17:00", 999m, subscriptionId: 7),   // other branch
            Sale(1, "2026-12-15T17:00", 999m, subscriptionId: 700)); // cancelled
        await billing.SaveChangesAsync();

        var total = await new BillingIntegrationService(billing, NullLogger<BillingIntegrationService>.Instance)
            .GetPaymentsTotalAsync(1, From, To, [700]);

        total.Should().Be(1000m);
    }

    [Fact]
    public async Task A_Week_Without_Payments_Is_Zero()
    {
        using var scope = factory.Services.CreateScope();
        var billing = scope.ServiceProvider.GetRequiredService<BillingModuleContext>();

        var total = await new BillingIntegrationService(billing, NullLogger<BillingIntegrationService>.Instance)
            .GetPaymentsTotalAsync(1, From, To, []);

        total.Should().Be(0m);
    }

    private static MemberTransaction Sale(int tenant, string date, decimal price, int subscriptionId)
    {
        var payment = MemberTransaction.Create(tenant, null, "Prueba", 1, 0, 1, Utc(date));
        payment.AddSubscriptionItem(subscriptionId, "Mensualidad", price);
        return payment;
    }

    private static DateTime Utc(string date)
        => DateTime.Parse(date, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal);
}
