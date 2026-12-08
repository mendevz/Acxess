namespace Acxess.Membership.Application.Features.Subscriptions.Commands;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Acxess.Membership.Application.Features.Subscriptions.Queries;
using Acxess.Shared.Abstractions;
using Acxess.Shared.IntegrationServices;
using Acxess.Shared.ResultManager;
using MediatR;
using Microsoft.Extensions.Logging;

public record SendDailyExpirationRemindersCommand() : IRequest<Result>, ITenantRequest
{
    public int IdTenant { get; set; }
}

public class SendDailyExpirationRemindersHandler(
    IMediator mediator,
    ISendRemindersService remindersService,
    IIdentityIntegrationService identityIntegrationService,
    ILogger<SendDailyExpirationRemindersHandler> logger) : IRequestHandler<SendDailyExpirationRemindersCommand, Result>
{
    public async Task<Result> Handle(SendDailyExpirationRemindersCommand request, CancellationToken cancellationToken)
    {
        logger.LogInformation("Executing daily expiration reminders orchestration");

        var expiringResult = await mediator.Send(
            new GetExpiringSubscriptionsQuery()
            {
                IdTenant = request.IdTenant
            },
            cancellationToken
        );

        if (expiringResult.IsFailure || expiringResult.Value == null || expiringResult.Value.Count == 0)
        {
            logger.LogInformation("No expiring subscriptions found | Action: Skipped");
            return Result.Success();
        }

        var tenantIdsWithExpirations = expiringResult.Value.Select(x => x.IdTenant).ToList();

        var adminsContacts = await identityIntegrationService.GetTenantAdminsContactsAsync(tenantIdsWithExpirations, cancellationToken);

        if (adminsContacts == null || adminsContacts.Count == 0)
        {
            logger.LogWarning("Tenant admins contacts not found | TenantsCount: {TenantsCount}", tenantIdsWithExpirations.Count);
            return Result.Failure(new Error("Notification.NoAdminsFound", "No se encontraron usuarios administradores con teléfono para los tenants afectados.", ErrorType.Failure));
        }

        var expirationMap = expiringResult.Value.ToDictionary(x => x.IdTenant);
        int totalDispatched = 0;
        int totalFailed = 0;

        foreach (var tenantContact in adminsContacts)
        {
            if (!expirationMap.TryGetValue(tenantContact.TenantId, out var membershipData))
                continue;

            var memberNames = membershipData.ExpiringMembers.Select(m => m.FullName).ToList();

            foreach (var admin in tenantContact.Admins)
            {
                if (string.IsNullOrWhiteSpace(admin.PhoneNumber)) continue;

                logger.LogInformation("Dispatching expiration report | TenantName: {TenantName}, AdminName: {AdminName}, Phone: {Phone}, Members: {MembersCount}",
                    tenantContact.TenantName, admin.FullName, admin.PhoneNumber, memberNames.Count);

                var report = new ExpirationReport(admin.PhoneNumber, admin.FullName, tenantContact.TenantName, memberNames);
                bool sentSuccessfully = await remindersService.SendExpirationReportAsync(report, cancellationToken);

                if (sentSuccessfully)
                {
                    totalDispatched++;
                }
                else
                {
                    totalFailed++;
                    logger.LogError("Expiration report dispatch failed | TenantName: {TenantName}, AdminName: {AdminName}, Phone: {Phone}",
                        tenantContact.TenantName, admin.FullName, admin.PhoneNumber);
                }
            }
        }

        logger.LogInformation("Daily expiration reminders orchestration completed | TotalDispatched: {TotalDispatched}, TotalFailed: {TotalFailed}",
            totalDispatched, totalFailed);

        return Result.Success();
    }
}