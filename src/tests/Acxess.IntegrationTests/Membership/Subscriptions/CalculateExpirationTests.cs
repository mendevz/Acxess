using System.Globalization;
using Acxess.IntegrationTests.Setup;
using Acxess.Membership.Application.Features.Subscriptions.Queries;
using Acxess.Membership.Domain.Entities;
using Acxess.Membership.Infrastructure.Persistence;
using Acxess.Shared.Abstractions;
using Acxess.Shared.Enums;
using Acxess.Shared.IntegrationServices;
using Acxess.Shared.ResultManager;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Moq;

namespace Acxess.IntegrationTests.Membership.Subscriptions;

// The dates shown before charging must be the ones that are saved.
[Collection("IntegrationTests")]
public class CalculateExpirationTests(CustomWebApplicationFactory factory) : IAsyncLifetime
{
    public Task InitializeAsync() => factory.ResetDatabaseAsync();

    public Task DisposeAsync() => Task.CompletedTask;

    [Theory]
    [InlineData("still active", "2026-05-01T18:00", "2026-05-20T18:00", "2026-06-01", "2026-07-01", true)]
    [InlineData("expired 2 days ago", "2026-05-01T18:00", "2026-06-03T18:00", "2026-06-01", "2026-07-01", true)]
    [InlineData("expired 5 days ago", "2026-05-01T18:00", "2026-06-06T18:00", "2026-06-06", "2026-07-06", false)]
    [InlineData("sold on the night of January 30", "2025-05-01T18:00", "2026-01-31T01:00", "2026-01-30", "2026-02-27", false)]
    public async Task Preview_Should_Match_What_Is_Saved(
        string scenario, string previousPurchase, string now, string expectedStart, string expectedEnd, bool isRenewal)
    {
        var utcNow = Utc(now);
        var member = Member.Create(1, "Ana", "Prueba", 1, utcNow);
        Subscribe(member, Utc(previousPurchase));
        await SaveAsync(member);

        var preview = await PreviewAsync(member.IdMember, utcNow);

        Subscribe(member, utcNow);
        var saved = member.OwnedSubscriptions.Last();
        preview.StartDate.Should().Be(ToLocal(saved.StartDate), scenario);
        preview.EndDate.Should().Be(ToLocal(saved.EndDate), scenario);
        preview.StartDate.ToString("yyyy-MM-dd").Should().Be(expectedStart, scenario);
        preview.EndDate.ToString("yyyy-MM-dd").Should().Be(expectedEnd, scenario);
        preview.IsRenewal.Should().Be(isRenewal, scenario);
    }

    [Fact]
    public async Task A_New_Member_Should_Start_Today()
    {
        var preview = await PreviewAsync(memberId: null, Utc("2026-06-03T18:00"));

        preview.StartDate.ToString("yyyy-MM-dd").Should().Be("2026-06-03");
        preview.EndDate.ToString("yyyy-MM-dd").Should().Be("2026-07-03");
        preview.IsRenewal.Should().BeFalse();
    }

    private static DateTime Utc(string date)
        => DateTime.Parse(date, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal);

    // Mexico City, UTC-6 all year.
    private static DateTime ToLocal(DateTime utc) => utc.AddHours(-6);

    private static void Subscribe(Member member, DateTime date)
        => member.Subscribe(1, "Mensualidad", 450m, 1, 1, DurationSubscriptionUnit.Months, [], [], date);

    private async Task SaveAsync(Member member)
    {
        using var scope = factory.Services.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<MembershipModuleContext>();
        context.Members.Add(member);
        await context.SaveChangesAsync();
    }

    private async Task<SubscriptionExpirationDto> PreviewAsync(int? memberId, DateTime utcNow)
    {
        var catalog = new Mock<ICatalogIntegrationService>();
        catalog.Setup(c => c.GetPlanInfoAsync(It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<PlanIntegrationDto>.Success(
                new PlanIntegrationDto(1, "Mensualidad", 450m, 1, DurationSubscriptionUnit.Months, 1)));
        var clock = new Mock<ITimeService>();
        clock.Setup(t => t.GetUtcNow()).Returns(utcNow);
        clock.Setup(t => t.ConvertUtcToLocalAsync(It.IsAny<DateTime>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((DateTime utc, int _, CancellationToken _) => ToLocal(utc));

        using var scope = factory.Services.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<MembershipModuleContext>();
        var handler = new CalculateExpirationHandler(context, catalog.Object, clock.Object);
        return (await handler.Handle(new CalculateExpirationQuery(1, memberId) { IdTenant = 1 }, CancellationToken.None)).Value;
    }
}
