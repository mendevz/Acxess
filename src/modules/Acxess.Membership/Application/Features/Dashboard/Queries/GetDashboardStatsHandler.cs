using Acxess.Membership.Application.Features.Dashboard.DTOs;
using Acxess.Membership.Application.Formatters;
using Acxess.Membership.Infrastructure.Extensions;
using Acxess.Membership.Infrastructure.Persistence;
using Acxess.Shared.Abstractions;
using Acxess.Shared.ResultManager;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace Acxess.Membership.Application.Features.Dashboard.Queries;

public record GetDashboardStatsQuery : IRequest<Result<DashboardStatsDto>>, ITenantRequest
{
    public int IdTenant { get; set; }
}
public class GetDashboardStatsHandler(
    MembershipModuleContext context,
    ITimeService timeService) : IRequestHandler<GetDashboardStatsQuery, Result<DashboardStatsDto>>
{
    public async Task<Result<DashboardStatsDto>> Handle(GetDashboardStatsQuery request, CancellationToken cancellationToken)
    {
        var utcNow = timeService.GetUtcNow();
        var timeZoneId = await timeService.GetTenantTimeZoneIdAsync(request.IdTenant, cancellationToken);
        var localToday = await timeService.GetLocalTodayAsync(request.IdTenant, cancellationToken);
        var startOfToday = await timeService.GetStartOfTodayUtcAsync(request.IdTenant, cancellationToken);

        var membersBaseQuery = context.Members.AsNoTracking().Where(m => !m.IsDeleted);

        // Spec 002, R11: the same rules as the member list, so both numbers match.
        var activeMembers = await membersBaseQuery
            .WhereHasSubscriptionActive(utcNow)
            .CountAsync(cancellationToken);

        var expiringSoon = await membersBaseQuery
            .WhereSubscriptionsExpiringSoon(utcNow, startOfToday)
            .CountAsync(cancellationToken);

        var expiredMembers = await membersBaseQuery
            .WhereExpired(utcNow, startOfToday)
            .CountAsync(cancellationToken);

        var inactiveMembers = await membersBaseQuery
            .WhereInactive(startOfToday)
            .CountAsync(cancellationToken);

        // Spec 002, R14: the last membership of each one ends from 7 days ago to 7 days ahead.
        var from = startOfToday.AddDays(-7);
        var to = startOfToday.AddDays(8);

        var lastMemberships = await membersBaseQuery
            .Select(m => new
            {
                m.IdMember,
                m.FirstName,
                m.LastName,
                m.PhotoUrl,
                Last = m.SubscriptionMemberships
                    .Select(sm => sm.Subscription)
                    .Where(s => !s.CancelledAt.HasValue)
                    .OrderByDescending(s => s.EndDate)
                    .Select(s => new { s.EndDate, s.SellingPlanName })
                    .FirstOrDefault()
            })
            .Where(x => x.Last!.EndDate >= from && x.Last.EndDate < to)
            .ToListAsync(cancellationToken);

        var toRenew = lastMemberships
            .Select(x => new
            {
                x.Last!.EndDate,
                Item = new ExpiringMemberItem(
                    x.IdMember,
                    $"{x.FirstName} {x.LastName}",
                    x.Last.SellingPlanName,
                    (timeService.ConvertDateFromZoneId(x.Last.EndDate, timeZoneId).Date - localToday.Date).Days,
                    MembershipDisplayFormatters.GetInitials(x.FirstName, x.LastName),
                    x.PhotoUrl)
            })
            // Today by name, then the expired (most recent first), then the next ones (soonest first).
            .OrderBy(x => x.Item.DaysLeft == 0 ? 0 : x.Item.DaysLeft < 0 ? 1 : 2)
            .ThenBy(x => x.Item.DaysLeft == 0 ? 0 : x.Item.DaysLeft < 0 ? -x.EndDate.Ticks : x.EndDate.Ticks)
            .ThenBy(x => x.Item.FullName)
            .Select(x => x.Item)
            .ToList();

        return Result<DashboardStatsDto>.Success(new DashboardStatsDto
        {
            ActiveMembers = activeMembers,
            ExpiredMembers = expiredMembers,
            ExpiringSoon = expiringSoon,
            InactiveMembers = inactiveMembers,
            ToRenew = toRenew
        });
    }
}