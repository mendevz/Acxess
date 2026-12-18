using System.Globalization;
using Acxess.Billing.Domain.Entities;
using Acxess.Billing.Infrastructure.Persistence;
using Acxess.Shared.IntegrationServices;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Acxess.Billing.Infrastructure.Services;

public class BillingIntegrationService(
    BillingModuleContext context,
    ILogger<BillingIntegrationService> logger) : IBillingIntegrationService
{
    public async Task<MemberFinancialStatsDto> GetMemberStatsAsync(int memberId, IReadOnlyCollection<int> cancelledSubscriptionIds, CancellationToken cancellationToken = default)
    {
        var transactions = await context.MemberTransactions
            .AsNoTracking()
            .Where(t => t.IdMember == memberId
                && !t.Details.Any(d => d.IdSubscription != null && cancelledSubscriptionIds.Contains(d.IdSubscription.Value)))
            .OrderBy(t => t.TransactionDate)
            .Select(t => new { t.Total, t.TransactionDate })
            .ToListAsync(cancellationToken);

        if (transactions.Count == 0)
        {
            return new MemberFinancialStatsDto(0, 0, 0, "Sin Historial", "gray");
        }

        var totalSpent = transactions.Sum(t => t.Total);
        var totalTx = transactions.Count;
        var avgTicket = totalSpent / totalTx;

        var behavior = "Puntual";
        var color = "green";

        if (transactions.Count < 2) return new MemberFinancialStatsDto(totalSpent, avgTicket, totalTx, behavior, color);
        
        var gaps = new List<double>();
        
        for (var i = 1; i < transactions.Count; i++)
        {
            var diff = (transactions[i].TransactionDate - transactions[i - 1].TransactionDate).TotalDays;
            if (diff > 1)   gaps.Add(diff);
        }

        if (gaps.Count <= 0) return new MemberFinancialStatsDto(totalSpent, avgTicket, totalTx, behavior, color);
        var latePayments = gaps.TakeLast(3).Count(g => g > 35);

        switch (latePayments)
        {
            case 0:
                break;
            case 1:
                behavior = "Regular";
                color = "yellow";
                break;
            default:
                behavior = "Impuntual"; 
                color = "red";
                break;
        }

        logger.LogInformation("Stats billing member obtained. MemberId: {MemberId}", memberId);
        return new MemberFinancialStatsDto(totalSpent, avgTicket, totalTx, behavior, color);
    }

    public async Task<List<MemberPaymentDto>> GetMemberPaymentsAsync(int memberId, IReadOnlyCollection<int> subscriptionIds, CancellationToken cancellationToken = default)
    {
        return await context.MemberTransactions
            .AsNoTracking()
            .Where(t => t.IdMember == memberId
                || t.Details.Any(d => d.IdSubscription != null && subscriptionIds.Contains(d.IdSubscription.Value)))
            .OrderBy(t => t.TransactionDate)
            .Select(t => new MemberPaymentDto(
                t.TransactionDate,
                t.Total,
                t.IdMember,
                t.Member,
                t.Details.OrderBy(d => d.IdMemberTransactionDetail)
                    .Select(d => new PaymentLineDto(d.Description, d.IdSubscription)).ToList()
            ))
            .ToListAsync(cancellationToken);
    }

    public async Task<decimal> GetPaymentsTotalAsync(int tenantId, DateTime fromUtc, DateTime toUtc, IReadOnlyCollection<int> cancelledSubscriptionIds, CancellationToken cancellationToken = default)
    {
        return await context.MemberTransactions
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(t => t.IdTenant == tenantId
                && t.TransactionDate >= fromUtc && t.TransactionDate < toUtc
                && !t.Details.Any(d => d.IdSubscription != null && cancelledSubscriptionIds.Contains(d.IdSubscription.Value)))
            .SumAsync(t => t.Total, cancellationToken);
    }

    public async Task MoveMemberPaymentsAsync(int memberId, int targetTenantId, CancellationToken cancellationToken = default)
    {
        // The IDs first: once a payment changes branch, the tenant filter no longer finds it.
        var ids = await context.MemberTransactions
            .Where(t => t.IdMember == memberId)
            .Select(t => t.IdMemberTransaction)
            .ToListAsync(cancellationToken);

        await context.Set<MemberTransactionDetail>()
            .Where(d => ids.Contains(d.IdMemberTransaction))
            .ExecuteUpdateAsync(set => set.SetProperty(d => d.IdTenant, targetTenantId), cancellationToken);
        await context.MemberTransactions
            .Where(t => ids.Contains(t.IdMemberTransaction))
            .ExecuteUpdateAsync(set => set.SetProperty(t => t.IdTenant, targetTenantId), cancellationToken);
    }
}
