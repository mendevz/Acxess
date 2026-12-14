using Acxess.Membership.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace Acxess.Membership.Infrastructure.Extensions;

public static class MemberQueryExtensions
{
    public static IQueryable<Member> WhereSubscriptionsExpiringSoon(
        this IQueryable<Member> query,
        DateTime today,
        DateTime daysFromNow)
    {
        return query.Where(m =>
            m.SubscriptionMemberships.Any(sm =>
                sm.Subscription.EndDate >= today
                && sm.Subscription.EndDate <= daysFromNow
                && !sm.Subscription.CancelledAt.HasValue
            )
            && !m.SubscriptionMemberships.Any(sm =>
                sm.Subscription.EndDate > daysFromNow
                && !sm.Subscription.CancelledAt.HasValue
            )
        );
    }

    public static IQueryable<Member> WhereHasSubscriptionActive(this IQueryable<Member> query, DateTime today)
        => query.Where(m => 
            m.SubscriptionMemberships.Any(sm =>
                sm.Subscription.EndDate >= today && !sm.Subscription.CancelledAt.HasValue
            )
        );

    public static IQueryable<Member> WhereHasNotSubscriptionActive(this IQueryable<Member> query, DateTime today)
        => query.Where(m => 
            !m.SubscriptionMemberships.Any(sm =>
                sm.Subscription.EndDate >= today && !sm.Subscription.CancelledAt.HasValue
            )
        );

    // Goes through the tenant filter: an ID of another gym counts as missing.
    public static async Task<bool> AllExistAsync(
        this IQueryable<Member> query,
        IEnumerable<int> memberIds,
        CancellationToken cancellationToken)
    {
        var ids = memberIds.Distinct().ToList();
        return ids.Count == 0
            || await query.CountAsync(m => ids.Contains(m.IdMember), cancellationToken) == ids.Count;
    }

    public static IQueryable<Member> CreatedBetween(
        this IQueryable<Member> query,
        DateTime startUtc,
        DateTime endUtc)
    {
        return query.Where(m =>
            m.CreatedAt >= startUtc && m.CreatedAt < endUtc
        );
    }
}
