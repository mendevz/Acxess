using Acxess.Billing.Infrastructure.Persistence;
using Acxess.Shared.Abstractions;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace Acxess.Billing.Application.Features.Transactions.Queries;

public record TodayPaymentDto(string Member, string Concept, decimal Total, DateTime LocalTime);

public record TodayPaymentsDto(List<TodayPaymentDto> Payments)
{
    public decimal Total => Payments.Sum(p => p.Total);
}

// Spec 002, R16. "Today" is the gym's day. Payments of a cancelled membership are left out.
public record GetTodayPaymentsQuery(List<int> CancelledSubscriptionIds) : IRequest<TodayPaymentsDto>, ITenantRequest
{
    public int IdTenant { get; set; }
}

public class GetTodayPaymentsHandler(
    BillingModuleContext context,
    ITimeService timeService) : IRequestHandler<GetTodayPaymentsQuery, TodayPaymentsDto>
{
    public async Task<TodayPaymentsDto> Handle(GetTodayPaymentsQuery request, CancellationToken cancellationToken)
    {
        var startOfToday = await timeService.GetStartOfTodayUtcAsync(request.IdTenant, cancellationToken);
        var cancelled = request.CancelledSubscriptionIds;

        var payments = await context.MemberTransactions
            .AsNoTracking()
            .Where(t => t.TransactionDate >= startOfToday
                && !t.Details.Any(d => d.IdSubscription != null && cancelled.Contains(d.IdSubscription.Value)))
            .OrderByDescending(t => t.TransactionDate)
            .Select(t => new
            {
                t.Member,
                Concept = t.Details.OrderBy(d => d.IdMemberTransactionDetail).Select(d => d.Description).FirstOrDefault(),
                t.Total,
                t.TransactionDate
            })
            .ToListAsync(cancellationToken);

        var timeZoneId = await timeService.GetTenantTimeZoneIdAsync(request.IdTenant, cancellationToken);

        return new TodayPaymentsDto(payments
            .Select(p => new TodayPaymentDto(
                p.Member ?? "",
                p.Concept ?? "Pago",
                p.Total,
                timeService.ConvertDateFromZoneId(p.TransactionDate, timeZoneId)))
            .ToList());
    }
}
