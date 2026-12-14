using Acxess.Membership.Domain.Entities;
using Acxess.Shared.Abstractions;
using Microsoft.EntityFrameworkCore;

namespace Acxess.Membership.Infrastructure.Extensions;

public static class MemberQueryExtensions
{
    // CI: ignores case. AI: ignores accents ("lopez" finds "López", "pena" finds "Peña").
    private const string IgnoreCaseAndAccents = "Latin1_General_CI_AI";

    // ADR 0009: the only way to read several branches. The tenant filter and the user's branches
    // are swapped in one step, so nobody can remove the first without adding the second.
    public static IQueryable<Member> InBranchesOf(this IQueryable<Member> query, ICurrentTenant user)
    {
        var branchIds = user.Branches.Select(b => b.Id).ToList();
        return query.IgnoreQueryFilters().Where(m => branchIds.Contains(m.IdTenant));
    }

    // By member number, or by name: every word must be in the first or the last name, in any order.
    public static IQueryable<Member> WhereMatches(this IQueryable<Member> query, string term)
    {
        if (int.TryParse(term, out var id)) return query.Where(m => m.IdMember == id);

        return term.Split(' ', StringSplitOptions.RemoveEmptyEntries).Aggregate(query, (current, word) => current.Where(m =>
            EF.Functions.Collate(m.FirstName, IgnoreCaseAndAccents).Contains(word) ||
            EF.Functions.Collate(m.LastName, IgnoreCaseAndAccents).Contains(word)));
    }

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

    // Goes through the tenant filter: an ID of another gym counts as missing. A deleted member too.
    public static async Task<bool> AllExistAsync(
        this IQueryable<Member> query,
        IEnumerable<int> memberIds,
        CancellationToken cancellationToken)
    {
        var ids = memberIds.Distinct().ToList();
        return ids.Count == 0
            || await query.CountAsync(m => !m.IsDeleted && ids.Contains(m.IdMember), cancellationToken) == ids.Count;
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
