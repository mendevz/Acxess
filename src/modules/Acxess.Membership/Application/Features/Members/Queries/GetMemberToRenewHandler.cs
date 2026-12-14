using Acxess.Membership.Application.Features.Members.DTOs;
using Acxess.Membership.Domain.Constants;
using Acxess.Membership.Infrastructure.Extensions;
using Acxess.Membership.Infrastructure.Persistence;
using Acxess.Shared.Abstractions;
using Acxess.Shared.ResultManager;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Acxess.Membership.Application.Features.Members.Queries;

// Searches every branch of the user (spec 002, R4).
public sealed record GetMemberToRenewQuery(string? SearchTerm) : IRequest<Result<List<MemberResponse>>>, ITenantRequest
{
    // The handler returns one more than this when there are more matches.
    public const int MaxResults = 15;

    public int IdTenant { get; set; }
}

internal sealed class GetMemberToRenewHandler(
    MembershipModuleContext context,
    ICurrentTenant currentTenant,
    ILogger<GetMemberToRenewHandler> logger,
    ITimeService timeService) : IRequestHandler<GetMemberToRenewQuery, Result<List<MemberResponse>>>
{
    public async Task<Result<List<MemberResponse>>> Handle(GetMemberToRenewQuery request, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(request.SearchTerm)) return new List<MemberResponse>();
        
        var utcNow = timeService.GetUtcNow();
        var query = context.Members.AsNoTracking()
            .InBranchesOf(currentTenant)
            .Where(m => !m.IsDeleted)
            .WhereMatches(request.SearchTerm);
        
        const int gracePeriodDays = Configurations.PRORROGA_DAYS;
        var limitDate = utcNow.AddDays(-gracePeriodDays);

        var timeZoneId = await timeService.GetTenantTimeZoneIdAsync(request.IdTenant, cancellationToken);

        var rawMembers = await query
            .OrderBy(m => m.IdTenant == request.IdTenant ? 0 : 1)
            .ThenBy(m => m.IdMember)
            .Select(m => new
            {
                m.IdMember,
                m.IdTenant,
                m.FirstName,
                m.LastName,
                m.Email,
                m.Phone,
                m.CreatedAt,
                m.PhotoUrl,
                LatestSubscription = m.SubscriptionMemberships
                    .Where(sm =>
                        sm.IdTenant == m.IdTenant
                        && sm.Subscription.EndDate >= limitDate
                        && !sm.Subscription.CancelledAt.HasValue
                    )
                    .OrderByDescending(s => s.Subscription.EndDate)
                    .Select(s => new
                    {
                        s.Subscription.EndDate,
                        s.Subscription.IdSellingPlan,
                        s.Subscription.SellingPlanName
                    })
                    .FirstOrDefault(),
                LatestPlan = m.SubscriptionMemberships
                    .Where(sm => sm.IdTenant == m.IdTenant)
                    .OrderByDescending(s => s.Subscription.EndDate)
                    .Select(s => new
                    {
                        s.Subscription.IdSellingPlan
                    })
                    .FirstOrDefault()
            })
            .Take(GetMemberToRenewQuery.MaxResults + 1)
            .ToListAsync(cancellationToken);

            var members = rawMembers.Select(x => new MemberResponse(
                Id: x.IdMember,
                FirstName: x.FirstName,
                LastName: x.LastName,
                Email: x.Email ?? string.Empty,
                Phone: x.Phone ?? string.Empty,
                JoinedDate: timeService.ConvertDateFromZoneId(x.CreatedAt, timeZoneId),
                LastExpirationDate:  x.LatestSubscription != null 
                    ? timeService.ConvertDateFromZoneId(x.LatestSubscription.EndDate, timeZoneId) 
                    : null, 
                LastPlanName: x.LatestSubscription?.SellingPlanName,
                IsSubscriptionActive: x.LatestSubscription != null 
                    && x.LatestSubscription.EndDate >= utcNow,
                IsProrrogation: x.LatestSubscription != null 
                    && x.LatestSubscription.EndDate < utcNow 
                    && x.LatestSubscription.EndDate >= limitDate,
                PhotoUrl: x.PhotoUrl,
                LastPlanId: x.LatestPlan?.IdSellingPlan,
                IdTenant: x.IdTenant
            )).ToList();


        logger.LogInformation("Query completed. Members to renew obtained. MembersId: {@MemberId}", members.Select(m => m.Id));
        return members;
    }
}
