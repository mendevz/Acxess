using Acxess.IntegrationTests.Setup;
using Acxess.Membership.Application.Features.Members.DTOs;
using Acxess.Membership.Application.Features.Members.Queries;
using Acxess.Membership.Application.Features.Subscriptions.Commands;
using Acxess.Membership.Domain.Entities;
using Acxess.Membership.Infrastructure.Persistence;
using Acxess.Shared.Abstractions;
using Acxess.Shared.Enums;
using Acxess.Shared.IntegrationServices;
using Acxess.Shared.ResultManager;
using FluentAssertions;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Moq;

namespace Acxess.IntegrationTests.Membership.Subscriptions;

[Collection("IntegrationTests")]
public class CancelSubscriptionTests(CustomWebApplicationFactory factory) : IAsyncLifetime
{
    private static readonly DateTime Now = DateTime.UtcNow;

    public Task InitializeAsync() => factory.ResetDatabaseAsync();

    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task Cancel_Should_Keep_The_Month_Paid_In_Advance()
    {
        var member = await SaveMemberAsync(m => { Subscribe(m, plan: 1); Subscribe(m, plan: 1); });
        var current = member.OwnedSubscriptions.OrderBy(s => s.StartDate).First();

        var result = await CancelAsync(current.IdSubscription);

        result.IsSuccess.Should().BeTrue();
        (await CancelledIdsAsync()).Should().Equal(current.IdSubscription);
    }

    [Fact]
    public async Task Cancel_Twice_Should_Fail_And_Keep_The_First_Reason()
    {
        var member = await SaveMemberAsync(m => Subscribe(m, plan: 1));
        var id = member.OwnedSubscriptions.Single().IdSubscription;
        await CancelAsync(id, "first");

        var result = await CancelAsync(id, "second");

        result.IsFailure.Should().BeTrue();
        using var scope = factory.Services.CreateScope();
        (await Db(scope).Subscriptions.SingleAsync()).CancellationReason.Should().Be("first");
    }

    [Fact]
    public async Task A_Reason_That_Does_Not_Fit_Should_Fail_With_A_Message()
    {
        var member = await SaveMemberAsync(m => Subscribe(m, plan: 1));

        var result = await CancelAsync(member.OwnedSubscriptions.Single().IdSubscription, new string('x', 201));

        result.IsFailure.Should().BeTrue();
        result.Error.Description.Should().NotBeNullOrWhiteSpace();
        (await CancelledIdsAsync()).Should().BeEmpty();
    }

    [Fact]
    public async Task The_File_Should_Show_The_New_Membership_After_Cancel_And_Buy_Again()
    {
        var member = await SaveMemberAsync(m =>
        {
            Subscribe(m, plan: 1);
            m.OwnedSubscriptions.Single().Cancel("wrong plan", 1, Now);
            Subscribe(m, plan: 2);
        });

        var file = await ReadFileAsync(member.IdMember);

        file.IsSubscriptionCancelled.Should().BeFalse();
        file.HasActiveSubscription.Should().BeTrue();
        file.PlanName.Should().Be("Plan 2");
        file.CurrentSubscriptionId.Should().Be(member.OwnedSubscriptions.Single(s => s.IdSellingPlan == 2).IdSubscription);
    }

    [Fact]
    public async Task The_File_Should_Show_Cancelled_When_Nothing_Else_Is_Active()
    {
        var member = await SaveMemberAsync(m =>
        {
            Subscribe(m, plan: 1);
            m.OwnedSubscriptions.Single().Cancel("left", 1, Now);
        });

        var file = await ReadFileAsync(member.IdMember);

        file.IsSubscriptionCancelled.Should().BeTrue();
        file.HasActiveSubscription.Should().BeFalse();
    }

    private static void Subscribe(Member member, int plan)
        => member.Subscribe(plan, $"Plan {plan}", 450m, 1, 1, DurationSubscriptionUnit.Months, [], [], Now.AddMinutes(-1));

    private static MembershipModuleContext Db(IServiceScope scope) => scope.ServiceProvider.GetRequiredService<MembershipModuleContext>();

    private async Task<Member> SaveMemberAsync(Action<Member> setUp)
    {
        using var scope = factory.Services.CreateScope();
        var member = Member.Create(1, "Ana", "Prueba", 1, Now);
        setUp(member);
        Db(scope).Members.Add(member);
        await Db(scope).SaveChangesAsync();
        return member;
    }

    private async Task<Result<string>> CancelAsync(int subscriptionId, string reason = "test")
    {
        using var scope = factory.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<IMediator>()
            .Send(new CancelSubscriptionCommand(subscriptionId, reason, UserId: 1));
    }

    private async Task<List<int>> CancelledIdsAsync()
    {
        using var scope = factory.Services.CreateScope();
        return await Db(scope).Subscriptions.Where(s => s.CancelledAt != null).Select(s => s.IdSubscription).ToListAsync();
    }

    private async Task<MemberDetailDto> ReadFileAsync(int memberId)
    {
        var catalog = new Mock<ICatalogIntegrationService>();
        catalog.Setup(c => c.GetPlanInfoAsync(It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((int id, CancellationToken _) => Result<PlanIntegrationDto>.Success(
                new PlanIntegrationDto(id, $"Plan {id}", 450m, 1, DurationSubscriptionUnit.Months, 1)));
        var billing = new Mock<IBillingIntegrationService>();
        billing.Setup(b => b.GetMemberStatsAsync(It.IsAny<int>(), It.IsAny<IReadOnlyCollection<int>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new MemberFinancialStatsDto(0, 0, 0, "", ""));
        var clock = new Mock<ITimeService>();
        clock.Setup(t => t.GetUtcNow()).Returns(Now);
        clock.Setup(t => t.GetLocalNowAsync(It.IsAny<int>(), It.IsAny<CancellationToken>())).ReturnsAsync(Now);
        clock.Setup(t => t.ConvertUtcToLocalAsync(It.IsAny<DateTime>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((DateTime utc, int _, CancellationToken _) => utc);

        using var scope = factory.Services.CreateScope();
        var handler = new GetMemberDetailHandler(Db(scope), catalog.Object, billing.Object, clock.Object, Mock.Of<ILogger<GetMemberDetailHandler>>());
        return (await handler.Handle(new GetMemberDetailQuery(memberId) { IdTenant = 1 }, CancellationToken.None)).Value;
    }
}
