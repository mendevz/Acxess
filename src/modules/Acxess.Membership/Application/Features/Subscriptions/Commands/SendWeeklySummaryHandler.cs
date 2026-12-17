using Acxess.Membership.Application.Features.Subscriptions.Queries;
using Acxess.Shared.Abstractions;
using Acxess.Shared.IntegrationServices;
using Acxess.Shared.ResultManager;
using MediatR;
using Microsoft.Extensions.Logging;

namespace Acxess.Membership.Application.Features.Subscriptions.Commands;

// Spec 004. One branch: the worker sends one command per branch and passes the window of the week.
public record SendWeeklySummaryCommand(DateTime FromUtc, DateTime ToUtc) : IRequest<Result>, ITenantRequest
{
    public int IdTenant { get; set; }
}

public class SendWeeklySummaryHandler(
    IMediator mediator,
    IBillingIntegrationService billingService,
    IIdentityIntegrationService identityService,
    ISendRemindersService remindersService,
    ILogger<SendWeeklySummaryHandler> logger) : IRequestHandler<SendWeeklySummaryCommand, Result>
{
    public async Task<Result> Handle(SendWeeklySummaryCommand request, CancellationToken cancellationToken)
    {
        var summaryResult = await mediator.Send(new GetWeeklySummaryQuery(request.FromUtc, request.ToUtc) { IdTenant = request.IdTenant }, cancellationToken);
        if (summaryResult.IsFailure) return Result.Failure(summaryResult.Error);
        var summary = summaryResult.Value;

        var money = await billingService.GetPaymentsTotalAsync(
            request.IdTenant, request.FromUtc, request.ToUtc, summary.CancelledSubscriptionIds, cancellationToken);

        // R3: a quiet week with nobody to chase is not worth a message.
        if (summary.Renewals == 0 && summary.NewMembers == 0 && money == 0 && summary.ExpiredNames.Count == 0)
        {
            logger.LogInformation("Weekly summary skipped, nothing to report | TenantId: {TenantId}", request.IdTenant);
            return Result.Success();
        }

        var contacts = await identityService.GetTenantAdminsContactsAsync([request.IdTenant], cancellationToken);
        var branch = contacts.FirstOrDefault(c => c.TenantId == request.IdTenant);
        var admins = branch?.Admins.Where(a => !string.IsNullOrWhiteSpace(a.PhoneNumber)).ToList() ?? [];

        if (branch is null || admins.Count == 0)
        {
            logger.LogWarning("Weekly summary has no admin with a phone | TenantId: {TenantId}", request.IdTenant);
            return Result.Failure(new Error("Notification.NoAdminsFound", "No se encontraron administradores con teléfono para la sucursal.", ErrorType.Failure));
        }

        var sent = 0;
        var failed = 0;

        foreach (var admin in admins)
        {
            var message = new WeeklySummary(admin.PhoneNumber, admin.FullName, branch.TenantName,
                summary.Renewals, summary.NewMembers, money, summary.ExpiredNames);

            // R4: a failed send is logged with the branch and the next admin goes on. No member names in the logs.
            if (await remindersService.SendWeeklySummaryAsync(message, cancellationToken)) sent++;
            else
            {
                failed++;
                logger.LogError("Weekly summary dispatch failed | TenantId: {TenantId}, TenantName: {TenantName}, AdminName: {AdminName}",
                    request.IdTenant, branch.TenantName, admin.FullName);
            }
        }

        logger.LogInformation("Weekly summary completed | TenantId: {TenantId}, Sent: {Sent}, Failed: {Failed}, Renewals: {Renewals}, NewMembers: {NewMembers}, Expired: {Expired}",
            request.IdTenant, sent, failed, summary.Renewals, summary.NewMembers, summary.ExpiredNames.Count);

        return Result.Success();
    }
}
