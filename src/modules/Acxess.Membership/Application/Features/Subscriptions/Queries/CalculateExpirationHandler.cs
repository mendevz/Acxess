using Acxess.Membership.Domain.Services;
using Acxess.Membership.Infrastructure.Persistence;
using Acxess.Shared.Abstractions;
using Acxess.Shared.IntegrationServices;
using Acxess.Shared.ResultManager;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace Acxess.Membership.Application.Features.Subscriptions.Queries;

public record SubscriptionExpirationDto(
    DateTime StartDate,
    DateTime EndDate,
    bool IsRenewal
);
public record CalculateExpirationQuery(
    int PlanId,
    int? MemberId) : IRequest<Result<SubscriptionExpirationDto>>, ITenantRequest
{
    public int IdTenant { get; set; }
}
public class CalculateExpirationHandler(
    MembershipModuleContext membershipContext,
    ICatalogIntegrationService catalogIntegration,
    ITimeService timeService) : IRequestHandler<CalculateExpirationQuery, Result<SubscriptionExpirationDto>>
{
    public async Task<Result<SubscriptionExpirationDto>> Handle(CalculateExpirationQuery request, CancellationToken cancellationToken)
    {
        var planInfoResult = await catalogIntegration.GetPlanInfoAsync(request.PlanId, cancellationToken);
        if (planInfoResult.IsFailure) return Result<SubscriptionExpirationDto>.Failure(planInfoResult.Error);

        var plan = planInfoResult.Value;
        var utcNow = timeService.GetUtcNow();

        var member = await membershipContext.Members
            .AsNoTracking()
            .AsSplitQuery()
            .Include(m => m.SubscriptionMemberships)
            .ThenInclude(sm => sm.Subscription)
            .Include(m => m.OwnedSubscriptions)
            .FirstOrDefaultAsync(m => m.IdMember == request.MemberId, cancellationToken);

        // In UTC, like when it is saved: adding a month to the local date can give another day.
        var (start, end) = member?.CalculateSubscriptionDates(plan.Duration, plan.DurationUnit, utcNow)
            ?? (utcNow, SubscriptionDateCalculator.CalculateEndDate(utcNow, plan.Duration, plan.DurationUnit));

        return new SubscriptionExpirationDto(
            await timeService.ConvertUtcToLocalAsync(start, request.IdTenant, cancellationToken),
            await timeService.ConvertUtcToLocalAsync(end, request.IdTenant, cancellationToken),
            IsRenewal: start != utcNow);
    }
}
