using Acxess.Membership.Infrastructure.Persistence;
using Acxess.Shared.Abstractions;
using Acxess.Shared.ResultManager;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace Acxess.Membership.Application.Features.Subscriptions.Queries;

// ExpiredNames: most recently expired first, all of them (the message cuts the list).
// CancelledSubscriptionIds: for Billing to leave out their payments (spec 002, R16).
public record WeeklySummaryDto(
    int Renewals,
    int NewMembers,
    List<string> ExpiredNames,
    List<int> CancelledSubscriptionIds);

// Spec 004. The window is [FromUtc, ToUtc): the worker passes it, so tests do not wait for a Saturday.
public record GetWeeklySummaryQuery(DateTime FromUtc, DateTime ToUtc) : IRequest<Result<WeeklySummaryDto>>, ITenantRequest
{
    public int IdTenant { get; set; }
}

public class GetWeeklySummaryHandler(
    MembershipModuleContext context,
    ITimeService timeService) : IRequestHandler<GetWeeklySummaryQuery, Result<WeeklySummaryDto>>
{
    private const int GraceDays = 3;
    private const int ExpiredDays = 30;

    public async Task<Result<WeeklySummaryDto>> Handle(GetWeeklySummaryQuery request, CancellationToken cancellationToken)
    {
        var tenant = request.IdTenant;
        var (from, to) = (request.FromUtc, request.ToUtc);

        // A job has no tenant: filters off, branch by hand (as GetExpiringSubscriptionsHandler does).
        var subscriptions = context.Subscriptions.IgnoreQueryFilters().AsNoTracking().Where(s => s.IdTenant == tenant);
        var members = context.Members.IgnoreQueryFilters().AsNoTracking().Where(m => m.IdTenant == tenant && !m.IsDeleted);

        // A group plan is one subscription, so it counts once.
        var renewals = await subscriptions.CountAsync(s => !s.CancelledAt.HasValue
            && s.CreatedAt >= from && s.CreatedAt < to
            && s.OwnerMember.CreatedAt < from, cancellationToken);

        var newMembers = await members.CountAsync(m => m.CreatedAt >= from && m.CreatedAt < to
            && m.SubscriptionMemberships.Any(sm => !sm.Subscription.CancelledAt.HasValue), cancellationToken);

        // "Without renewal recorded": the last membership ended after 3 days of grace and within 30 days.
        // A cancelled membership is a correction, so it does not count as ended.
        var startOfToday = await timeService.GetStartOfTodayUtcAsync(tenant, cancellationToken);
        var graceCutoff = startOfToday.AddDays(-GraceDays);
        var expiredCutoff = startOfToday.AddDays(-ExpiredDays);

        var expiredNames = await members
            .Where(m => !m.SubscriptionMemberships.Any(sm => !sm.Subscription.CancelledAt.HasValue && sm.Subscription.EndDate >= graceCutoff)
                && m.SubscriptionMemberships.Any(sm => !sm.Subscription.CancelledAt.HasValue && sm.Subscription.EndDate >= expiredCutoff))
            .OrderByDescending(m => m.SubscriptionMemberships
                .Where(sm => !sm.Subscription.CancelledAt.HasValue)
                .Max(sm => sm.Subscription.EndDate))
            .ThenBy(m => m.IdMember)
            .Select(m => m.FirstName + " " + m.LastName)
            .ToListAsync(cancellationToken);

        var cancelledIds = await subscriptions
            .Where(s => s.CancelledAt.HasValue && s.CreatedAt >= from)
            .Select(s => s.IdSubscription)
            .ToListAsync(cancellationToken);

        return new WeeklySummaryDto(renewals, newMembers, expiredNames, cancelledIds);
    }
}
