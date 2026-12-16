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

    // Same first name and first surname: "José Pérez" and "Jose Perez Soto". Spec 002, R8.
    // The surname may have been typed in the name field: "Jose Perez" + "Soto".
    public static IQueryable<Member> WhereSameName(
        this IQueryable<Member> query, string firstName, string lastName, List<int> confirmedDifferentFrom)
    {
        // The spaces keep whole words ("Jose" is not "Josefina") and "|" marks the start of the surnames.
        var names = firstName.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var surname = lastName.Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault();
        var name = $"{names.FirstOrDefault()} ";
        var surnameInName = $" {surname} ";
        var possibleSurnames = names.Skip(1).Append(surname).Select(word => $"|{word} ").ToList();

        return query.Where(m => !m.IsDeleted
            && !confirmedDifferentFrom.Contains(m.IdMember)
            && EF.Functions.Collate(m.FirstName.Trim() + " ", IgnoreCaseAndAccents).StartsWith(name)
            && (EF.Functions.Collate(m.FirstName + " ", IgnoreCaseAndAccents).Contains(surnameInName)
                || possibleSurnames.Any(s => EF.Functions.Collate("|" + m.LastName.Trim() + " ", IgnoreCaseAndAccents).Contains(s))));
    }

    // Spec 002, terms. "Por vencer": al corriente, and the last membership ends today or in the next 7 days.
    public static IQueryable<Member> WhereSubscriptionsExpiringSoon(
        this IQueryable<Member> query,
        DateTime now,
        DateTime startOfToday)
    {
        var limit = startOfToday.AddDays(8);
        return query.Where(m =>
            m.SubscriptionMemberships.Any(sm =>
                sm.Subscription.EndDate >= now
                && sm.Subscription.EndDate <= limit
                && !sm.Subscription.CancelledAt.HasValue
            )
            && !m.SubscriptionMemberships.Any(sm =>
                sm.Subscription.EndDate > limit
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

    // "Vencido": not al corriente, the last membership ended in the last 30 days of the gym. A cancelled membership does not count as ended: it is a correction.
    public static IQueryable<Member> WhereExpired(this IQueryable<Member> query, DateTime now, DateTime startOfToday)
    {
        var cutoff = startOfToday.AddDays(-30);
        return query.WhereHasNotSubscriptionActive(now)
            .Where(m => m.SubscriptionMemberships.Any(sm => sm.Subscription.EndDate >= cutoff && !sm.Subscription.CancelledAt.HasValue));
    }

    // "Inactivo": nothing ended in the last 30 days, or never had a membership. Calculated, never stored.
    public static IQueryable<Member> WhereInactive(this IQueryable<Member> query, DateTime startOfToday)
    {
        var cutoff = startOfToday.AddDays(-30);
        return query.Where(m => !m.SubscriptionMemberships.Any(sm => sm.Subscription.EndDate >= cutoff && !sm.Subscription.CancelledAt.HasValue));
    }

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

    // As owner with companions, or as a companion. Old and cancelled ones count: a move would cut their history.
    public static Task<bool> AnyGroupOfAsync(
        this IQueryable<SubscriptionMembers> query,
        int idMember,
        CancellationToken cancellationToken)
        => query.IgnoreQueryFilters()
            .AnyAsync(sm => (sm.IdMember == idMember && sm.Subscription.IdMemberOwner != idMember)
                || (sm.Subscription.IdMemberOwner == idMember && sm.IdMember != idMember), cancellationToken);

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
