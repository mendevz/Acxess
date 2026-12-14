using Acxess.Billing.Infrastructure.Persistence;
using Acxess.Catalog.Domain.Entities;
using Acxess.Catalog.Infrastructure.Persistence;
using Acxess.IntegrationTests.Setup;
using Acxess.Membership.Application.Features.Members.Commands;
using Acxess.Membership.Application.Features.Members.DTOs;
using Acxess.Membership.Application.Features.Members.Queries;
using Acxess.Membership.Domain.Entities;
using Acxess.Membership.Domain.Errors;
using Acxess.Membership.Infrastructure.Persistence;
using Acxess.Shared.Abstractions;
using Acxess.Shared.Enums;
using Acxess.Shared.ResultManager;
using FluentAssertions;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Acxess.IntegrationTests.Membership.Members;

// Spec 002, R4, R5 and R8: renew and register in any branch, without duplicates.
[Collection("IntegrationTests")]
public class SellInAnyBranchTests(CustomWebApplicationFactory factory) : IAsyncLifetime
{
    private const int BranchA = 1;
    private const int BranchB = 2;
    private const int OtherOwner = 3;

    public Task InitializeAsync() => factory.ResetDatabaseAsync();

    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task Search_Finds_All_The_Branches_Of_The_User_And_Never_Another_Gym()
    {
        var inB = await SaveMemberAsync(BranchB, "In B");
        var inA = await SaveMemberAsync(BranchA, "In A");
        var foreign = await SaveMemberAsync(OtherOwner, "Foreign");
        WorkIn(BranchA, BranchA, BranchB);

        var found = await SearchAsync("lopez");

        found.Select(m => (m.Id, m.IdTenant)).Should().Equal((inA.IdMember, BranchA), (inB.IdMember, BranchB));
        (await SearchAsync(foreign.IdMember.ToString())).Should().BeEmpty();
    }

    [Fact]
    public async Task Search_With_One_Branch_Finds_Only_That_Branch()
    {
        await SaveMemberAsync(BranchB, "In B");
        await SaveMemberAsync(BranchA, "In A");
        WorkIn(BranchA, BranchA);

        (await SearchAsync("lopez")).Should().ContainSingle().Which.IdTenant.Should().Be(BranchA);
    }

    [Fact]
    public async Task Search_Does_Not_Show_A_Plan_Bought_In_Another_Gym()
    {
        // Old data: a member could be linked to a membership of another gym.
        var member = await SaveMemberAsync(BranchA, "In A");
        await SaveMemberAsync(OtherOwner, "Foreign", m => m.Subscribe(
            9, "Foreign plan", 1m, 1, 1, DurationSubscriptionUnit.Months, [member.IdMember], [], DateTime.UtcNow));
        WorkIn(BranchA, BranchA, BranchB);

        var found = (await SearchAsync("lopez")).Should().ContainSingle().Subject;

        found.LastPlanName.Should().BeNull();
        found.LastPlanId.Should().BeNull();
    }

    [Fact]
    public async Task Renewing_In_The_Branch_Of_The_Member_Saves_Everything_There_At_Its_Price()
    {
        await SavePlanAsync(BranchA, 500m);
        var planB = await SavePlanAsync(BranchB, 350m);
        var member = await SaveMemberAsync(BranchB, "In B");
        WorkIn(BranchB, BranchA, BranchB);

        var result = await RenewAsync(BranchB, member.IdMember, planB, amountPaid: 350m);

        result.Should().BeTrue();
        using var scope = factory.Services.CreateScope();
        var subscription = await Get<MembershipModuleContext>(scope).Subscriptions.IgnoreQueryFilters().SingleAsync();
        (subscription.IdTenant, subscription.PriceSnapshot).Should().Be((BranchB, 350m));
        var payment = await Get<BillingModuleContext>(scope).MemberTransactions.IgnoreQueryFilters().SingleAsync();
        (payment.IdTenant, payment.Received).Should().Be((BranchB, 350m));
    }

    [Theory]
    [InlineData(BranchB, BranchA)] // the plan is of another branch
    [InlineData(BranchA, BranchB)] // the member is of another branch
    public async Task Renewing_Never_Mixes_Branches(int memberBranch, int planBranch)
    {
        var plan = await SavePlanAsync(planBranch, 500m);
        var member = await SaveMemberAsync(memberBranch, "Ana");
        WorkIn(BranchB, BranchA, BranchB);

        (await RenewAsync(BranchB, member.IdMember, plan, 500m)).Should().BeFalse();

        using var scope = factory.Services.CreateScope();
        (await Get<MembershipModuleContext>(scope).Subscriptions.IgnoreQueryFilters().AnyAsync()).Should().BeFalse();
    }

    [Theory]
    [InlineData(BranchB, true)]
    [InlineData(BranchA, false)] // the plan is of another branch
    public async Task Registering_Saves_Everything_In_The_Chosen_Branch_At_Its_Price(int planBranch, bool accepted)
    {
        var plan = await SavePlanAsync(planBranch, 350m);
        WorkIn(BranchB, BranchA, BranchB);

        var result = await RegisterInBAsync("Ana", "Lopez", plan);

        using var scope = factory.Services.CreateScope();

        result.IsSuccess.Should().Be(accepted);
        var saved = accepted ? new[] { BranchB } : [];
        (await Get<MembershipModuleContext>(scope).Members.IgnoreQueryFilters().Select(m => m.IdTenant).ToListAsync()).Should().Equal(saved);
        (await Get<MembershipModuleContext>(scope).Subscriptions.IgnoreQueryFilters().Select(s => s.IdTenant).ToListAsync()).Should().Equal(saved);
        (await Get<BillingModuleContext>(scope).MemberTransactions.IgnoreQueryFilters().Select(t => t.IdTenant).ToListAsync()).Should().Equal(saved);
    }

    [Theory]
    [InlineData("José", "Pérez", true)]
    [InlineData(" JOSE  LUIS", "perez 7am", true)]
    [InlineData("Josefina", "Pérez", false)]
    [InlineData("José", "Perezoso", false)]
    [InlineData("José", "Soto Pérez", false)]
    [InlineData("José Pérez", "Soto", true)] // the surname was typed in the name field
    [InlineData("José Perezoso", "Soto", false)]
    public async Task Registering_Stops_When_The_Name_And_Surname_Exist_In_Any_Branch(string firstName, string lastName, bool stops)
    {
        var plan = await SavePlanAsync(BranchB, 350m);
        var existing = await SaveMemberAsync(BranchA, "Jose", lastName: "Perez Soto");
        WorkIn(BranchB, BranchA, BranchB);

        var result = await RegisterInBAsync(firstName, lastName, plan);

        result.IsFailure.Should().Be(stops);
        if (!stops) return;
        result.Error.Should().Be(MemberError.PossibleDuplicate);
        (await SameNameAsync(firstName, lastName)).Should().ContainSingle()
            .Which.Should().Be(new SameNameMemberDto(existing.IdMember, "Jose Perez Soto", null, null, BranchA));
    }

    [Theory]
    [InlineData("Jose Perez", "Soto", "Jose", "Pérez Soto", true)] // the surname is in the name field
    [InlineData("Jose Perez", "Soto", "Jose", "Pere", false)]
    [InlineData("José Luis", "Pérez", "José", "Pérez", true)]
    [InlineData("José Luis", "Pérez", "José Luis", "García", false)]
    [InlineData("José", "García Hernández", "José", "Hernández López", false)]
    public async Task A_Surname_In_The_Name_Field_Is_Found_Too(
        string existingName, string existingSurname, string firstName, string lastName, bool found)
    {
        await SaveMemberAsync(BranchA, existingName, lastName: existingSurname);
        WorkIn(BranchB, BranchA, BranchB);

        (await SameNameAsync(firstName, lastName)).Should().HaveCount(found ? 1 : 0);
    }

    [Fact]
    public async Task Another_Person_Is_Only_Confirmed_For_The_Members_Shown()
    {
        var plan = await SavePlanAsync(BranchB, 350m);
        var shown = await SaveMemberAsync(BranchA, "Jose", lastName: "Perez Soto");
        var notShown = await SaveMemberAsync(BranchB, "José", lastName: "Pérez Ruiz");
        WorkIn(BranchB, BranchA, BranchB);

        (await RegisterInBAsync("José", "Pérez", plan, shown.IdMember)).Error.Should().Be(MemberError.PossibleDuplicate);
        (await SameNameAsync("José", "Pérez", shown.IdMember)).Select(m => m.IdMember).Should().Equal(notShown.IdMember);
        (await RegisterInBAsync("José", "Pérez", plan, shown.IdMember, notShown.IdMember)).IsSuccess.Should().BeTrue();
    }

    [Fact]
    public async Task Deleted_Members_And_Other_Gyms_Do_Not_Stop_A_Registration()
    {
        var plan = await SavePlanAsync(BranchB, 350m);
        await SaveMemberAsync(BranchB, "José", m => m.Delete(1), "Pérez");
        await SaveMemberAsync(OtherOwner, "José", lastName: "Pérez");
        WorkIn(BranchB, BranchA, BranchB);

        (await SameNameAsync("José", "Pérez")).Should().BeEmpty();
        (await RegisterInBAsync("José", "Pérez", plan)).IsSuccess.Should().BeTrue();
    }

    [Fact]
    public async Task A_Deleted_Member_Cannot_Be_A_Companion()
    {
        var plan = await SavePlanAsync(BranchA, 500m);
        var deleted = await SaveMemberAsync(BranchA, "Deleted", m => m.Delete(1));
        var member = await SaveMemberAsync(BranchA, "Ana", m => m.Subscribe(
            plan, "Grupal", 500m, 1, 1, DurationSubscriptionUnit.Months, [deleted.IdMember], [], DateTime.UtcNow));
        WorkIn(BranchA, BranchA);

        using var scope = factory.Services.CreateScope();
        var mediator = scope.ServiceProvider.GetRequiredService<IMediator>();
        (await mediator.Send(new SearchEligibleMembersQuery("lopez"))).Value.Select(m => m.IdMember).Should().Equal(member.IdMember);
        (await mediator.Send(new GetRenewalMemberContextQuery(member.IdMember))).Value.SuggestedBeneficiaries.Should().BeEmpty();
        (await RenewAsync(BranchA, member.IdMember, plan, 500m, new NewMemberDto(deleted.IdMember, "Deleted", "Lopez", null)))
            .Should().BeFalse();
    }

    private static T Get<T>(IServiceScope scope) where T : DbContext => scope.ServiceProvider.GetRequiredService<T>();

    private void WorkIn(int branch, params int[] own)
    {
        var tenant = factory.Services.GetRequiredService<TestCurrentTenant>();
        tenant.Id = branch;
        tenant.Branches = own.Select(id => new TenantBranch(id, $"Branch {id}")).ToList();
    }

    private async Task<List<MemberResponse>> SearchAsync(string term)
    {
        using var scope = factory.Services.CreateScope();
        return (await scope.ServiceProvider.GetRequiredService<IMediator>().Send(new GetMemberToRenewQuery(term))).Value;
    }

    // The handler with its real services. The MediatR pipeline needs Redis for this command.
    private async Task<bool> RenewAsync(int branch, int memberId, int planId, decimal amountPaid, params NewMemberDto[] companions)
    {
        using var scope = factory.Services.CreateScope();
        var handler = ActivatorUtilities.CreateInstance<RenewMemberHandler>(scope.ServiceProvider);
        var command = new RenewMemberCommand(memberId, planId, [], 1, amountPaid, [.. companions], 1, Guid.NewGuid()) { IdTenant = branch };
        return (await handler.Handle(command, CancellationToken.None)).IsSuccess;
    }

    private async Task<Result<UpdatedSubMemberResponse>> RegisterInBAsync(string firstName, string lastName, int plan, params int[] different)
    {
        using var scope = factory.Services.CreateScope();
        var handler = ActivatorUtilities.CreateInstance<NewMemberHandler>(scope.ServiceProvider);
        var command = new NewMemberCommand(
            new NewMemberDto(0, firstName, lastName, null), plan, [], 1, 350m, [], 1, false, Guid.NewGuid(), [.. different]) { IdTenant = BranchB };
        return await handler.Handle(command, CancellationToken.None);
    }

    private async Task<List<SameNameMemberDto>> SameNameAsync(string firstName, string lastName, params int[] different)
    {
        using var scope = factory.Services.CreateScope();
        return (await scope.ServiceProvider.GetRequiredService<IMediator>()
            .Send(new GetMembersWithSameNameQuery(firstName, lastName, [.. different]))).Value;
    }

    private async Task<Member> SaveMemberAsync(int branch, string firstName, Action<Member>? setUp = null, string lastName = "López")
    {
        using var scope = factory.Services.CreateScope();
        var member = Member.Create(branch, firstName, lastName, 1, DateTime.UtcNow);
        setUp?.Invoke(member);
        Get<MembershipModuleContext>(scope).Members.Add(member);
        await Get<MembershipModuleContext>(scope).SaveChangesAsync();
        return member;
    }

    private async Task<int> SavePlanAsync(int branch, decimal price)
    {
        using var scope = factory.Services.CreateScope();
        var plan = SellingPlan.Create(branch, "Mensualidad", 2, 1, DurationSubscriptionUnit.Months, price, 1, DateTime.UtcNow);
        Get<CatalogModuleContext>(scope).SellingPlans.Add(plan);
        await Get<CatalogModuleContext>(scope).SaveChangesAsync();
        return plan.IdSellingPlan;
    }
}
