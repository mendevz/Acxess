using Acxess.Membership.Domain.Entities;
using Acxess.Membership.Infrastructure.Extensions;
using Acxess.Membership.Infrastructure.Persistence;
using Acxess.Shared.IntegrationServices;
using Acxess.Shared.ResultManager;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace Acxess.Membership.Application.Features.Members.Queries;

// Spec 003, R14: what would move, shown before confirming. Runs in the branch of the member.
public record GetMemberMovePreviewQuery(int IdMember) : IRequest<Result<MemberMovePreviewDto>>;

public record MemberMovePreviewDto(int Memberships, int Payments, bool InGroup);

public class GetMemberMovePreviewHandler(
    MembershipModuleContext context,
    IBillingIntegrationService billingService) : IRequestHandler<GetMemberMovePreviewQuery, Result<MemberMovePreviewDto>>
{
    public async Task<Result<MemberMovePreviewDto>> Handle(GetMemberMovePreviewQuery request, CancellationToken cancellationToken)
    {
        var memberships = await context.Subscriptions
            .CountAsync(s => s.IdMemberOwner == request.IdMember, cancellationToken);
        var payments = await billingService.GetMemberPaymentsAsync(request.IdMember, [], cancellationToken);
        var inGroup = await context.Set<SubscriptionMembers>().AnyGroupOfAsync(request.IdMember, cancellationToken);

        return new MemberMovePreviewDto(memberships, payments.Count, inGroup);
    }
}
