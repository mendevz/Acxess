using Acxess.Billing.Domain.Entities;
using Acxess.Billing.Infrastructure.Persistence;
using Acxess.IntegrationTests.Setup;
using Acxess.Membership.Application.Features.Members.Commands;
using Acxess.Membership.Application.Features.Members.Queries;
using Acxess.Membership.Domain.Entities;
using Acxess.Membership.Domain.Errors;
using Acxess.Membership.Infrastructure.Persistence;
using Acxess.Shared.Enums;
using Acxess.Shared.IntegrationServices;
using FluentAssertions;
using MediatR;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Moq;

namespace Acxess.IntegrationTests.Membership.Members;

// Spec 003, R14, R15 and AC12. The owner has branches 1 and 2; 3 is another gym.
[Collection("IntegrationTests")]
public class MoveMemberToBranchTests(CustomWebApplicationFactory factory) : IAsyncLifetime
{
    public Task InitializeAsync() => factory.ResetDatabaseAsync();

    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task Moves_The_Member_With_Memberships_AddOns_And_Payments()
    {
        SignInOwner(factory.Services);
        var ana = await NewMember(1, "Ana");
        var subscriptionId = await Sell(ana, addOnId: 7);
        var other = await NewMember(1, "Beto");
        await Sell(other);

        var result = await Move(factory.Services, ana.IdMember, to: 2);

        result.IsSuccess.Should().BeTrue();
        (await Branches(ana.IdMember)).Should().OnlyContain(row => row.EndsWith(" 2"));
        (await Branches(ana.IdMember)).Should().HaveCount(7); // member, membership, its member and add-on, payment and two lines
        (await Branches(other.IdMember)).Should().OnlyContain(row => row.EndsWith(" 1"));

        factory.Services.GetRequiredService<TestCurrentTenant>().Id = 2;
        using var scope = factory.Services.CreateScope();
        var history = await scope.ServiceProvider.GetRequiredService<IMediator>().Send(new GetMemberHistoryQuery(ana.IdMember, true));
        history.Value.Rows.Should().ContainSingle().Which.Amount.Should().Be(500m);
        subscriptionId.Should().Be((await scope.ServiceProvider.GetRequiredService<MembershipModuleContext>().Subscriptions.SingleAsync()).IdSubscription);
    }

    [Theory]
    [InlineData(3)] // a branch of another gym, as in a request changed by hand
    [InlineData(1)] // the one where the member already is
    public async Task Refuses_A_Branch_That_Is_Not_Another_One_Of_The_Owner(int target)
    {
        SignInOwner(factory.Services);
        var ana = await NewMember(1, "Ana");
        await Sell(ana);

        var result = await Move(factory.Services, ana.IdMember, target);

        result.Error.Should().Be(MemberError.BranchNotAllowed);
        (await Branches(ana.IdMember)).Should().OnlyContain(row => row.EndsWith(" 1"));
    }

    [Fact]
    public async Task Refuses_A_Member_Of_A_Group_Membership_Owner_Or_Companion()
    {
        SignInOwner(factory.Services);
        var companion = await NewMember(1, "Carla");
        var owner = await NewMember(1, "Dario");
        await Sell(owner, companion: companion);

        foreach (var member in new[] { owner, companion })
        {
            var result = await Move(factory.Services, member.IdMember, to: 2);

            result.Error.Should().Be(MemberError.InGroupMembership);
            (await Branches(member.IdMember)).Should().OnlyContain(row => row.EndsWith(" 1"));
        }
    }

    [Fact]
    public async Task Does_Not_Find_A_Member_Of_Another_Gym()
    {
        SignInOwner(factory.Services);
        var foreign = await NewMember(3, "Elena");

        var result = await Move(factory.Services, foreign.IdMember, to: 2);

        result.Error.Should().Be(MemberError.NotFound);
        (await Branches(foreign.IdMember)).Should().Equal("Member 3");
    }

    [Fact]
    public async Task Nothing_Changes_When_The_Payments_Cannot_Be_Moved()
    {
        var billing = new Mock<IBillingIntegrationService>();
        billing.Setup(b => b.MoveMemberPaymentsAsync(It.IsAny<int>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("billing is down"));
        using var site = factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services => services.AddScoped(_ => billing.Object)));
        SignInOwner(site.Services);
        var ana = await NewMember(1, "Ana");
        await Sell(ana, addOnId: 7);

        var move = () => Move(site.Services, ana.IdMember, to: 2);

        await move.Should().ThrowAsync<InvalidOperationException>();
        (await Branches(ana.IdMember)).Should().OnlyContain(row => row.EndsWith(" 1"));
    }

    // Not async on purpose: the values flow to the calls that follow in the test.
    private static void SignInOwner(IServiceProvider services)
    {
        var tenant = services.GetRequiredService<TestCurrentTenant>();
        tenant.Id = 1;
        tenant.Branches = [new(1, "Norte"), new(2, "Sur")];
    }

    private static async Task<Shared.ResultManager.Result<string>> Move(IServiceProvider services, int memberId, int to)
    {
        using var scope = services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<IMediator>().Send(new MoveMemberToBranchCommand(memberId, to));
    }

    private async Task<Member> NewMember(int tenant, string name)
    {
        using var scope = factory.Services.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<MembershipModuleContext>();
        var member = Member.Create(tenant, name, "Prueba", 1, DateTime.UtcNow);
        context.Members.Add(member);
        await context.SaveChangesAsync();
        return member;
    }

    // A membership with its payment, as a registration saves them. Returns the membership ID.
    private async Task<int> Sell(Member member, int? addOnId = null, Member? companion = null)
    {
        using var scope = factory.Services.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<MembershipModuleContext>();
        context.Attach(member);
        member.Subscribe(1, "Mensualidad", 450m, 1, 1, DurationSubscriptionUnit.Months,
            companion is null ? [] : [companion.IdMember],
            addOnId is { } id ? [new(id, "LOCKER", "Casillero", 50m)] : [], DateTime.UtcNow);
        await context.SaveChangesAsync();
        var subscriptionId = member.OwnedSubscriptions.Last().IdSubscription;

        var payment = MemberTransaction.Create(member.IdTenant, member.IdMember, $"{member.FirstName} Prueba", 1, 0, 1, DateTime.UtcNow);
        payment.AddSubscriptionItem(subscriptionId, "Mensualidad", 450m);
        if (addOnId is { } addOn) payment.AddOnItem(addOn, "Casillero", 1, 50m);
        var billing = scope.ServiceProvider.GetRequiredService<BillingModuleContext>();
        billing.MemberTransactions.Add(payment);
        await billing.SaveChangesAsync();
        return subscriptionId;
    }

    // Every row of the member with its branch, whatever the branch: "Membership 2".
    private async Task<List<string>> Branches(int memberId)
    {
        using var scope = factory.Services.CreateScope();
        var membership = scope.ServiceProvider.GetRequiredService<MembershipModuleContext>();
        var billing = scope.ServiceProvider.GetRequiredService<BillingModuleContext>();

        var members = await membership.Members.IgnoreQueryFilters().Where(m => m.IdMember == memberId).Select(m => m.IdTenant).ToListAsync();
        var subscriptions = await membership.Subscriptions.IgnoreQueryFilters().Where(s => s.IdMemberOwner == memberId).ToListAsync();
        var ids = subscriptions.Select(s => s.IdSubscription).ToList();
        var companions = await membership.Set<SubscriptionMembers>().IgnoreQueryFilters().Where(sm => ids.Contains(sm.IdSubscription)).Select(sm => sm.IdTenant).ToListAsync();
        var addOns = await membership.Set<SubscriptionAddOns>().IgnoreQueryFilters().Where(a => ids.Contains(a.IdSubscription)).Select(a => a.IdTenant).ToListAsync();
        var payments = await billing.MemberTransactions.IgnoreQueryFilters().Where(t => t.IdMember == memberId).ToListAsync();
        var paymentIds = payments.Select(t => t.IdMemberTransaction).ToList();
        var lines = await billing.Set<MemberTransactionDetail>().IgnoreQueryFilters().Where(d => paymentIds.Contains(d.IdMemberTransaction)).Select(d => d.IdTenant).ToListAsync();

        return
        [
            .. members.Select(t => $"Member {t}"),
            .. subscriptions.Select(s => $"Membership {s.IdTenant}"),
            .. companions.Select(t => $"Companion {t}"),
            .. addOns.Select(t => $"AddOn {t}"),
            .. payments.Select(t => $"Payment {t.IdTenant}"),
            .. lines.Select(t => $"Line {t}")
        ];
    }
}
