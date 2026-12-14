using Acxess.IntegrationTests.Setup;
using Acxess.Membership.Application.Features.Members.Commands;
using Acxess.Membership.Application.Features.Members.DTOs;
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

namespace Acxess.IntegrationTests.Membership.Members;

// Spec 002, AC8: a gym cannot change the members of another gym, even with a valid ID.
[Collection("IntegrationTests")]
public class MemberCommandsTenantTests(CustomWebApplicationFactory factory) : IAsyncLifetime
{
    private const int OwnTenant = 1;
    private const int OtherTenant = 2;

    public Task InitializeAsync() => factory.ResetDatabaseAsync();

    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task Restore_Should_Not_Touch_A_Member_Of_Another_Tenant()
    {
        var member = await SaveMemberAsync(OtherTenant, isDeleted: true);

        var result = await SendAsOwnTenantAsync(new RestoreMemberCommand(member.IdMember));

        result.IsFailure.Should().BeTrue();
        (await ReadAsync(member.IdMember)).IsDeleted.Should().BeTrue();
    }

    [Fact]
    public async Task Restore_Should_Work_In_The_Own_Tenant()
    {
        var member = await SaveMemberAsync(OwnTenant, isDeleted: true);

        var result = await SendAsOwnTenantAsync(new RestoreMemberCommand(member.IdMember));

        result.IsSuccess.Should().BeTrue();
        (await ReadAsync(member.IdMember)).IsDeleted.Should().BeFalse();
    }

    [Fact]
    public async Task Delete_Should_Not_Touch_A_Member_Of_Another_Tenant()
    {
        var member = await SaveMemberAsync(OtherTenant);

        var result = await SendAsOwnTenantAsync(new DeleteMemberCommand(member.IdMember, UserId: 1));

        result.IsFailure.Should().BeTrue();
        (await ReadAsync(member.IdMember)).IsDeleted.Should().BeFalse();
    }

    [Fact]
    public async Task Update_Should_Not_Touch_A_Member_Of_Another_Tenant()
    {
        var member = await SaveMemberAsync(OtherTenant);

        var result = await SendAsOwnTenantAsync(new UpdateMemberCommand(member.IdMember, "Changed", "Changed", null, null));

        result.IsFailure.Should().BeTrue();
        (await ReadAsync(member.IdMember)).FirstName.Should().Be("Ana");
    }

    [Fact]
    public async Task Update_Photo_Should_Not_Touch_A_Member_Of_Another_Tenant()
    {
        var member = await SaveMemberAsync(OtherTenant);

        var result = await SendAsOwnTenantAsync(new UpdateMemberPhotoCommand(member.IdMember, "photo"));

        result.IsFailure.Should().BeTrue();
        (await ReadAsync(member.IdMember)).PhotoUrl.Should().BeNull();
    }

    [Fact]
    public async Task Cancel_Should_Not_Touch_A_Subscription_Of_Another_Tenant()
    {
        var member = await SaveMemberAsync(OtherTenant, withSubscription: true);
        var subscriptionId = member.OwnedSubscriptions.Single().IdSubscription;

        var result = await SendAsOwnTenantAsync(new CancelSubscriptionCommand(subscriptionId, "test", UserId: 1));

        result.IsFailure.Should().BeTrue();
        (await ReadAsync(member.IdMember)).OwnedSubscriptions.Single().CancelledAt.Should().BeNull();
    }

    [Fact]
    public async Task Cancel_Should_Work_In_The_Own_Tenant()
    {
        var member = await SaveMemberAsync(OwnTenant, withSubscription: true);
        var subscriptionId = member.OwnedSubscriptions.Single().IdSubscription;

        var result = await SendAsOwnTenantAsync(new CancelSubscriptionCommand(subscriptionId, "test", UserId: 1));

        result.IsSuccess.Should().BeTrue();
        (await ReadAsync(member.IdMember)).OwnedSubscriptions.Single().CancelledAt.Should().NotBeNull();
    }

    [Theory]
    [InlineData(OwnTenant, true)]
    [InlineData(OtherTenant, false)]
    public async Task Renew_Should_Only_Accept_Beneficiaries_Of_The_Own_Tenant(int beneficiaryTenant, bool accepted)
    {
        var owner = await SaveMemberAsync(OwnTenant);
        var beneficiary = await SaveMemberAsync(beneficiaryTenant);

        using var scope = factory.Services.CreateScope();
        var handler = new RenewMemberHandler(
            scope.ServiceProvider.GetRequiredService<MembershipModuleContext>(), GroupPlanCatalog(), Mock.Of<IMediator>(),
            Mock.Of<IImageStorageService>(), Clock(), Mock.Of<ILogger<RenewMemberHandler>>());

        var result = await handler.Handle(
            new RenewMemberCommand(owner.IdMember, 1, [], 1, 450m, [Existing(beneficiary)], 1, Guid.NewGuid()),
            CancellationToken.None);

        result.IsSuccess.Should().Be(accepted);
        (await HasMembershipAsync(beneficiary.IdMember)).Should().Be(accepted);
        (await HasMembershipAsync(owner.IdMember)).Should().Be(accepted);
    }

    [Theory]
    [InlineData(OwnTenant, true)]
    [InlineData(OtherTenant, false)]
    public async Task New_Member_Should_Only_Accept_Beneficiaries_Of_The_Own_Tenant(int beneficiaryTenant, bool accepted)
    {
        var beneficiary = await SaveMemberAsync(beneficiaryTenant);

        using var scope = factory.Services.CreateScope();
        var handler = new NewMemberHandler(
            scope.ServiceProvider.GetRequiredService<MembershipModuleContext>(),
            scope.ServiceProvider.GetRequiredService<ICurrentTenant>(), Mock.Of<ILogger<NewMemberHandler>>(),
            GroupPlanCatalog(), Mock.Of<IMediator>(), Mock.Of<IImageStorageService>(), Clock());

        var command = new NewMemberCommand(
            new NewMemberDto(0, "Luis", "Prueba", null), 1, [], 1, 450m, [Existing(beneficiary)], 1,
            RequireInscription: false, Guid.NewGuid()) { IdTenant = OwnTenant };
        var result = await handler.Handle(command, CancellationToken.None);

        result.IsSuccess.Should().Be(accepted);
        (await HasMembershipAsync(beneficiary.IdMember)).Should().Be(accepted);
    }

    // A request that names a foreign branch ends up without a tenant (ADR 0009): it must see nothing, not everything.
    [Fact]
    public async Task Without_A_Tenant_No_Member_Is_Visible()
    {
        await SaveMemberAsync(OwnTenant, withSubscription: true);

        using var scope = factory.Services.CreateScope();
        var options = scope.ServiceProvider.GetRequiredService<DbContextOptions<MembershipModuleContext>>();
        await using var context = new MembershipModuleContext(options, Mock.Of<ICurrentTenant>(t => t.Id == null));

        (await context.Members.CountAsync()).Should().Be(0);
        (await context.Subscriptions.CountAsync()).Should().Be(0);
    }

    private static NewMemberDto Existing(Member member) => new(member.IdMember, member.FirstName, member.LastName, null);

    private static ICatalogIntegrationService GroupPlanCatalog()
    {
        var catalog = new Mock<ICatalogIntegrationService>();
        catalog.Setup(c => c.GetPlanInfoAsync(1, It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<PlanIntegrationDto>.Success(
                new PlanIntegrationDto(1, "Plan grupal", 450m, 1, DurationSubscriptionUnit.Months, 2)));
        catalog.Setup(c => c.GetAddOnPriceBatchAsync(It.IsAny<List<int>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync([]);
        return catalog.Object;
    }

    private static ITimeService Clock()
    {
        var clock = new Mock<ITimeService>();
        clock.Setup(t => t.GetUtcNow()).Returns(DateTime.UtcNow);
        return clock.Object;
    }

    private async Task<bool> HasMembershipAsync(int memberId)
    {
        using var scope = factory.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<MembershipModuleContext>().SubscriptionMembers
            .IgnoreQueryFilters()
            .AnyAsync(sm => sm.IdMember == memberId);
    }

    private async Task<Member> SaveMemberAsync(int tenantId, bool isDeleted = false, bool withSubscription = false)
    {
        using var scope = factory.Services.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<MembershipModuleContext>();

        var member = Member.Create(tenantId, "Ana", "Prueba", 1, DateTime.UtcNow);
        if (isDeleted) member.Delete(1);
        if (withSubscription)
            member.Subscribe(1, "Mensualidad", 450m, 1, 1, DurationSubscriptionUnit.Months, [], [], DateTime.UtcNow);

        context.Members.Add(member);
        await context.SaveChangesAsync();
        return member;
    }

    // Goes through the real MediatR pipeline, like a request from the web.
    private async Task<Result<string>> SendAsOwnTenantAsync(IRequest<Result<string>> command)
    {
        factory.Services.GetRequiredService<TestCurrentTenant>().Id = OwnTenant;
        using var scope = factory.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<IMediator>().Send(command);
    }

    private async Task<Member> ReadAsync(int memberId)
    {
        using var scope = factory.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<MembershipModuleContext>().Members
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Include(m => m.OwnedSubscriptions)
            .SingleAsync(m => m.IdMember == memberId);
    }
}
