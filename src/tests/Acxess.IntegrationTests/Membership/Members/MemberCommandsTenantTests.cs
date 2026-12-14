using Acxess.IntegrationTests.Setup;
using Acxess.Membership.Application.Features.Members.Commands;
using Acxess.Membership.Application.Features.Subscriptions.Commands;
using Acxess.Membership.Domain.Entities;
using Acxess.Membership.Infrastructure.Persistence;
using Acxess.Shared.Enums;
using Acxess.Shared.ResultManager;
using FluentAssertions;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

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
