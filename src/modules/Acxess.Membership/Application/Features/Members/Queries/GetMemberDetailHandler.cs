using System.Globalization;
using Acxess.Membership.Application.Features.Members.DTOs;
using Acxess.Membership.Application.Formatters;
using Acxess.Membership.Domain.Constants;
using Acxess.Membership.Domain.Errors;
using Acxess.Membership.Domain.ValueObjects;
using Acxess.Membership.Infrastructure.Extensions;
using Acxess.Membership.Infrastructure.Persistence;
using Acxess.Shared.Abstractions;
using Acxess.Shared.IntegrationServices;
using Acxess.Shared.ResultManager;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Acxess.Membership.Application.Features.Members.Queries;

public record GetMemberDetailQuery(int IdMember) : IRequest<Result<MemberDetailDto>>, ITenantRequest
{
    public int IdTenant { get; set; }
}

public class GetMemberDetailHandler(
    MembershipModuleContext context,
    ICatalogIntegrationService catalogService,
    IBillingIntegrationService billingService,
    ITimeService timeService,
    ILogger<GetMemberDetailHandler> logger) : IRequestHandler<GetMemberDetailQuery, Result<MemberDetailDto>>
{
    public async Task<Result<MemberDetailDto>> Handle(GetMemberDetailQuery request, CancellationToken cancellationToken)
    {
        var utcNow = timeService.GetUtcNow();
        var localToday = await timeService.GetLocalNowAsync(request.IdTenant, cancellationToken);
        
        var member = await context.Members
            .AsNoTracking()
            .AsSplitQuery()
            .Where(m => m.IdMember == request.IdMember)
            .Select(m => new
            {
                m.IdMember,
                m.FirstName,
                m.LastName,
                m.Phone,
                m.Email,
                m.CreatedAt,
                m.IsDeleted,
                m.PhotoUrl,
                Subscriptions = m.SubscriptionMemberships
                    .Select(sm => sm.Subscription)
                    .Select(s => new 
                    { 
                        s.IdSubscription,
                        s.StartDate, 
                        s.EndDate, 
                        s.IdSellingPlan,
                        s.SellingPlanName,
                        s.CancelledAt,
                        AddOns = s.AddOns.Select(ao => new { ao.IdAddOn, ao.PriceSnapshot }).ToList(),
                        IsActive = s.IsSubscriptionActive(utcNow)
                    })
                    .ToList()
            })
            .FirstOrDefaultAsync(cancellationToken);
        
        if (member is null)
            return Result<MemberDetailDto>.Failure(MemberError.NotFound);
        
        var activeSubscriptions = member.Subscriptions
            .Where(s => s.IsActive)
            .OrderBy(s => s.StartDate)
            .ToList();
        
        var lastSubscription = member.Subscriptions
            .OrderByDescending(s => s.EndDate)
            .FirstOrDefault(); 
        
        var chainStartDateUtc = activeSubscriptions.Count != 0
            ? activeSubscriptions.Min(s => s.StartDate) 
            : lastSubscription?.StartDate;

        var absoluteEndDateUtc = activeSubscriptions.Count != 0
            ? activeSubscriptions.Max(s => s.EndDate) 
            : lastSubscription?.EndDate;
        
        var displaySub = 
            activeSubscriptions.FirstOrDefault(s => s.StartDate <= utcNow) // La que corre hoy
                         ?? activeSubscriptions.FirstOrDefault() // O la futura próxima
                         ?? lastSubscription; // O la vencida


        var planName = string.Empty;
        List<string> addOnNames = [];
        
        if (displaySub != null)
        {
            // The catalog of the branch does not have the plan of a moved member: the name stored at the sale is used.
            var planInfo = await catalogService.GetPlanInfoAsync(displaySub.IdSellingPlan, cancellationToken);
            planName = planInfo.IsSuccess ? planInfo.Value.Name
                : string.IsNullOrWhiteSpace(displaySub.SellingPlanName) ? $"Plan #{displaySub.IdSellingPlan}"
                : displaySub.SellingPlanName;

            if (displaySub.AddOns.Count != 0)
            {
                var addOnIds = displaySub.AddOns.Select(x => x.IdAddOn).Distinct().ToList();
                var names = await catalogService.GetAddOnNamesAsync(addOnIds, cancellationToken);
                addOnNames.AddRange(names);
            }
        }

        var isSubscriptionCancelled = displaySub != null && displaySub.CancelledAt.HasValue;

        var localJoinedDate = await timeService.ConvertUtcToLocalAsync(member.CreatedAt, request.IdTenant, cancellationToken);
        
        var localChainStart =  chainStartDateUtc.HasValue
            ? await timeService.ConvertUtcToLocalAsync(chainStartDateUtc.Value, request.IdTenant, cancellationToken)
            : (DateTime?)null;

        var localAbsoluteEnd = absoluteEndDateUtc.HasValue
            ? await timeService.ConvertUtcToLocalAsync(absoluteEndDateUtc.Value, request.IdTenant, cancellationToken)
            : (DateTime?)null;

        var metrics = SubscriptionMetrics.Calculate(
            currentDate: localToday,
            joinedDate: localJoinedDate,
            chainStartDate: localChainStart,
            absoluteEndDate: localAbsoluteEnd,
            isDisplaySubActive: displaySub?.IsActive ?? false, // a member may have no membership
            isSubscriptionCancelled: isSubscriptionCancelled,
            gracePeriodDaysConfig: Configurations.PRORROGA_DAYS 
        );

        var displayInfoToFront = MembershipDisplayFormatters.GetStatusDisplay(
            isDeleted: member.IsDeleted, 
            hasPlan: displaySub != null, 
            isSubscriptionCancelled: isSubscriptionCancelled,
            metrics: metrics
        );
        
        var billingInfo = await billingService.GetMemberStatsAsync(
            member.IdMember,
            [.. member.Subscriptions.Where(s => s.CancelledAt.HasValue).Select(s => s.IdSubscription)],
            cancellationToken);
        var cultureMx = new CultureInfo("es-MX");
        var datePart = cultureMx.TextInfo.ToTitleCase(localJoinedDate.ToString("dd MMM yyyy", cultureMx));
        var activeSub = activeSubscriptions.FirstOrDefault();

        logger.LogInformation("Query completed. Detail member obtained successfully. IdMember: {idMember}", member.IdMember);
        
        return Result<MemberDetailDto>.Success(new MemberDetailDto
        {
            IdMember = member.IdMember,
            FullName = $"{member.FirstName} {member.LastName}",
            Phone = member.Phone ?? "",
            Email = member.Email ?? "",
            PhotoUrl = member.PhotoUrl,
            Initials = GetInitials(member.FirstName, member.LastName),
            
            IsDeleted = member.IsDeleted,
            StatusLabel = displayInfoToFront.Label,
            StatusColor = displayInfoToFront.Color,
            CanRenew = !member.IsDeleted, 
            
            HasActiveMembership = !metrics.IsExpired,
            PlanName = planName,
            ActiveAddOns = addOnNames,
            
            JoinedDate = localJoinedDate,
            StartDate = localChainStart,        
            AbsoluteExpirationDate = localAbsoluteEnd,

            RemainingDays = metrics.RemainingDays,
            TotalDays = metrics.TotalDays,
            ProgressPercentage = metrics.ProgressPercentage,
            
            IsInGracePeriod = metrics.IsInGracePeriod,
            GracePeriodEndDate = metrics.GracePeriodEndDate,
            RenewalMessage = displayInfoToFront.Msg,
            
            MemberSinceLabel = datePart,
            TotalSpentLabel = billingInfo.TotalSpent.ToString("C", cultureMx),
            PaymentBehaviorLabel = billingInfo.PaymentBehaviorLabel,
            PaymentBehaviorColor = billingInfo.PaymentBehaviorColor,
            LoyaltyLabel = metrics.LoyaltyLabel,
            
            CurrentSubscriptionId = activeSub?.IdSubscription,
            HasActiveSubscription = metrics.HasActiveSubscription,
            IsSubscriptionCancelled = isSubscriptionCancelled,
            ColorSubscription = displayInfoToFront.TextColor,
        });
    }
    
    private static string GetInitials(string first, string last)
    {
        return $"{first.FirstOrDefault()}{last.FirstOrDefault()}".ToUpper();
    }
}