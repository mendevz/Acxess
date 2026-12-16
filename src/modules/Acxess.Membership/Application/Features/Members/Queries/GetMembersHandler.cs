using Acxess.Membership.Application.Features.Members.DTOs;
using Acxess.Membership.Infrastructure.Extensions;
using Acxess.Membership.Infrastructure.Persistence;
using Acxess.Shared.Abstractions;
using Acxess.Shared.Constants;
using Acxess.Shared.ResultManager;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Acxess.Membership.Application.Features.Members.Queries;

public sealed record GetMembersQuery(
    string? SearchTerm,
    int PageNumber,
    int PageSize = PaginationValues.PageSize,
    string StatusFilter = "all",
    bool AllBranches = false) : IRequest<Result<MembersResponse>>, ITenantRequest
{
    public int IdTenant { get; set; }
}
public class GetMembersHandler(
    MembershipModuleContext context,
    ICurrentTenant currentTenant,
    ILogger<GetMembersHandler> logger,
    ITimeService timeService) : IRequestHandler<GetMembersQuery, Result<MembersResponse>>
{
    public async Task<Result<MembersResponse>> Handle(GetMembersQuery request, CancellationToken cancellationToken)
    {
        var searchTerm = request.SearchTerm?.Trim() ?? string.Empty;
        var utcNow =  timeService.GetUtcNow();
        var pageSize = request.PageSize > 0 ? request.PageSize : PaginationValues.PageSize;
        // Spec 002, R6: the current branch, or "Todas" the branches of the user.
        var baseGetMembersQuery = request.AllBranches
            ? context.Members.AsNoTracking().InBranchesOf(currentTenant)
            : context.Members.AsNoTracking();
        
        if (!string.IsNullOrWhiteSpace(searchTerm))
            baseGetMembersQuery = baseGetMembersQuery.WhereMatches(searchTerm);
        
        // Spec 002, terms: days are the gym's days, so the cut-offs start at its local midnight.
        var localToday = await timeService.GetLocalTodayAsync(request.IdTenant, cancellationToken);
        var zone = TimeZoneInfo.FindSystemTimeZoneById(await timeService.GetTenantTimeZoneIdAsync(request.IdTenant, cancellationToken));
        // shortcut: with "Todas" every branch uses the current branch's time zone, upgrade when a branch is in another zone.
        var startOfToday = TimeZoneInfo.ConvertTimeToUtc(localToday, zone);
        var expiringLimit = startOfToday.AddDays(8);
        var expiredCutoff = startOfToday.AddDays(-30);

        var total = await baseGetMembersQuery.CountAsync(cancellationToken);
        var deleted = await baseGetMembersQuery.CountAsync(m => m.IsDeleted, cancellationToken);
        var live = baseGetMembersQuery.Where(m => !m.IsDeleted);
        var active = live.WhereHasSubscriptionActive(utcNow);
        var expiring = live.WhereSubscriptionsExpiringSoon(utcNow, expiringLimit);
        var expired = live.WhereExpired(utcNow, expiredCutoff);
        var inactive = live.WhereInactive(expiredCutoff);

        var query = request.StatusFilter?.ToLower() switch
        {
            "active" => active,
            "expiring" => expiring,
            "expired" => expired,
            "inactive" => inactive,
            "deleted" => baseGetMembersQuery.Where(m => m.IsDeleted),
            _ => live
        };

        var skip = (request.PageNumber - 1) * pageSize;

        var results = await query
            .OrderByDescending(m => m.UpdatedAt)
            .Skip(skip)
            .Take(pageSize)
            .Select(m => new
            {
                m.IdMember,
                m.FirstName,
                m.LastName,
                m.Email,
                m.Phone,
                m.IsDeleted,
                m.PhotoUrl,
                m.IdTenant,
                HasActiveSubscription = m.SubscriptionMemberships
                    .Any(
                        sm => sm.Subscription.EndDate >= utcNow
                        && !sm.Subscription.CancelledAt.HasValue
                    )
            })
            .ToListAsync(cancellationToken);

        var memberItems = results.Select(m => new MemberItem(
            m.IdMember,
            $"{m.FirstName} {m.LastName}",
            GetInitials(m.FirstName, m.LastName),
            m.HasActiveSubscription,
            m.IsDeleted,
            m.Email ?? string.Empty,
            m.Phone ?? string.Empty,
            m.PhotoUrl,
            m.IdTenant
        )).ToList();
        
        logger.LogInformation(
            "Query completed. Returns {Count}  out of a total {Total}", 
            memberItems.Count, total);

        return new MembersResponse(
            total, 
            memberItems.Count, 
            memberItems,
            await active.CountAsync(cancellationToken),
            await expired.CountAsync(cancellationToken),
            deleted,
            await expiring.CountAsync(cancellationToken),
            await inactive.CountAsync(cancellationToken)
        );
    }
    
    private static string GetInitials(string first, string last)
    {
        return $"{first.FirstOrDefault()}{last.FirstOrDefault()}".ToUpper();
    }
}