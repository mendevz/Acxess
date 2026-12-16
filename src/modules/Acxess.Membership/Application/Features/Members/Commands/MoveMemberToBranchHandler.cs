using Acxess.Membership.Domain.Entities;
using Acxess.Membership.Domain.Errors;
using Acxess.Membership.Infrastructure.Persistence;
using Acxess.Shared.Abstractions;
using Acxess.Shared.IntegrationServices;
using Acxess.Shared.ResultManager;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Acxess.Membership.Application.Features.Members.Commands;

// Spec 003, R14 and R15, ADR 0010. Runs in the branch of the member; the target comes in the command and is checked.
// The name ends in "Command" on purpose: TransactionalBehavior makes it all or nothing, both modules included.
public record MoveMemberToBranchCommand(int IdMember, int IdTenantTarget) : IRequest<Result<string>>, ITenantRequest
{
    public int IdTenant { get; set; }
}

public class MoveMemberToBranchHandler(
    MembershipModuleContext context,
    IBillingIntegrationService billingService,
    ICurrentTenant currentTenant,
    ILogger<MoveMemberToBranchHandler> logger) : IRequestHandler<MoveMemberToBranchCommand, Result<string>>
{
    public async Task<Result<string>> Handle(MoveMemberToBranchCommand request, CancellationToken cancellationToken)
    {
        var (id, target) = (request.IdMember, request.IdTenantTarget);

        if (!await context.Members.AnyAsync(m => m.IdMember == id, cancellationToken))
            return Result<string>.Failure(MemberError.NotFound);

        if (target == request.IdTenant || currentTenant.Branches.All(b => b.Id != target))
            return Result<string>.Failure(MemberError.BranchNotAllowed);

        // Any group membership, old ones included: a move would cut its history in two.
        var inGroup = await context.Set<SubscriptionMembers>()
            .IgnoreQueryFilters()
            .AnyAsync(sm => (sm.IdMember == id && sm.Subscription.IdMemberOwner != id)
                || (sm.Subscription.IdMemberOwner == id && sm.IdMember != id), cancellationToken);
        if (inGroup)
            return Result<string>.Failure(MemberError.InGroupMembership);

        var subscriptionIds = await context.Subscriptions
            .Where(s => s.IdMemberOwner == id)
            .Select(s => s.IdSubscription)
            .ToListAsync(cancellationToken);

        // Everything changes branch, IDs stay. The tenant filter limits each update to the branch of the member.
        await context.Set<SubscriptionAddOns>()
            .Where(a => subscriptionIds.Contains(a.IdSubscription))
            .ExecuteUpdateAsync(set => set.SetProperty(a => a.IdTenant, target), cancellationToken);
        await context.Set<SubscriptionMembers>()
            .Where(sm => subscriptionIds.Contains(sm.IdSubscription))
            .ExecuteUpdateAsync(set => set.SetProperty(sm => sm.IdTenant, target), cancellationToken);
        await context.Subscriptions
            .Where(s => subscriptionIds.Contains(s.IdSubscription))
            .ExecuteUpdateAsync(set => set.SetProperty(s => s.IdTenant, target), cancellationToken);
        await context.Members
            .Where(m => m.IdMember == id)
            .ExecuteUpdateAsync(set => set.SetProperty(m => m.IdTenant, target), cancellationToken);

        await billingService.MoveMemberPaymentsAsync(id, target, cancellationToken);

        logger.LogInformation("Member {MemberId} moved from branch {FromTenant} to {ToTenant}", id, request.IdTenant, target);

        return "Socio cambiado de sucursal.";
    }
}
