using Acxess.Membership.Domain.Errors;
using Acxess.Membership.Infrastructure.Persistence;
using Acxess.Shared.Abstractions;
using Acxess.Shared.ResultManager;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Acxess.Membership.Application.Features.Subscriptions.Commands;

public record CancelSubscriptionCommand(
    int SubscriptionId, 
    string Reason, 
    int UserId
) : IRequest<Result<string>>, ITenantRequest
{
    public int IdTenant { get; set; }
}
public class CancelSubscriptionHandler(
    MembershipModuleContext context,
    ITimeService timeService,
    ILogger<CancelSubscriptionHandler> logger) : IRequestHandler<CancelSubscriptionCommand, Result<string>>
{
    public async Task<Result<string>> Handle(CancelSubscriptionCommand request, CancellationToken cancellationToken)
    {
        var utcNow = timeService.GetUtcNow();

        // Only the requested one: the member may have months paid in advance.
        var subscription = await context.Subscriptions
            .FirstOrDefaultAsync(s => s.IdSubscription == request.SubscriptionId, cancellationToken);

        if (subscription is null || !subscription.IsActive(utcNow))
        {
            logger.LogWarning("Subscription to cancel not found or not active. SubscriptionId: {SubscriptionId}", request.SubscriptionId);
            return Result<string>.Failure(SubscriptionErrors.NotActive);
        }

        subscription.Cancel(request.Reason, request.UserId, utcNow);
        await context.SaveChangesAsync(cancellationToken);

        logger.LogInformation("Subscription cancelled. SubscriptionId: {SubscriptionId}", request.SubscriptionId);

        return "Subscription cancelled.";
    }
}