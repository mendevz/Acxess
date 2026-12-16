using Acxess.Membership.Infrastructure.Persistence;
using Acxess.Shared.Abstractions;
using Acxess.Shared.ResultManager;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace Acxess.Membership.Application.Features.Subscriptions.Queries;

// Spec 002, R16: a cancelled sale was a correction, so "Cobrado hoy" leaves its payment out.
// A payment of today can only be cancelled today.
public record GetSubscriptionsCancelledTodayQuery : IRequest<Result<List<int>>>, ITenantRequest
{
    public int IdTenant { get; set; }
}

public class GetSubscriptionsCancelledTodayHandler(
    MembershipModuleContext context,
    ITimeService timeService) : IRequestHandler<GetSubscriptionsCancelledTodayQuery, Result<List<int>>>
{
    public async Task<Result<List<int>>> Handle(GetSubscriptionsCancelledTodayQuery request, CancellationToken cancellationToken)
    {
        var startOfToday = await timeService.GetStartOfTodayUtcAsync(request.IdTenant, cancellationToken);

        return await context.Subscriptions
            .Where(s => s.CancelledAt >= startOfToday)
            .Select(s => s.IdSubscription)
            .ToListAsync(cancellationToken);
    }
}
