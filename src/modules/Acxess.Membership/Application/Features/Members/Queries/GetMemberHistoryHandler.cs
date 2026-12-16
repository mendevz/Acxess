using Acxess.Membership.Application.Features.Members.DTOs;
using Acxess.Membership.Infrastructure.Persistence;
using Acxess.Shared.Abstractions;
using Acxess.Shared.IntegrationServices;
using Acxess.Shared.ResultManager;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace Acxess.Membership.Application.Features.Members.Queries;

public record GetMemberHistoryQuery(
    int IdMember,
    bool ShowAll) : IRequest<Result<MemberHistoryDto>>, ITenantRequest
{
    public int IdTenant { get; set; }
}
public class GetMemberHistoryHandler(
    MembershipModuleContext context,
    IBillingIntegrationService billingService,
    ITimeService timeService): IRequestHandler<GetMemberHistoryQuery, Result<MemberHistoryDto>>
{
    private const int RowsInMemberFile = 5;
    private const int DaysWithoutMembershipToShow = 7; // fewer is a late payment, not an absence

    public async Task<Result<MemberHistoryDto>> Handle(GetMemberHistoryQuery request, CancellationToken cancellationToken)
    {
        var subscriptions = await context.Subscriptions
            .AsNoTracking()
            .Where(s => s.SubscriptionMembers.Any(sm => sm.IdMember == request.IdMember))
            .OrderBy(s => s.StartDate)
            .Select(s => new { s.IdSubscription, s.SellingPlanName, s.StartDate, s.EndDate, s.CancelledAt, s.CancellationReason })
            .ToListAsync(cancellationToken);

        var subscriptionIds = subscriptions.Select(s => s.IdSubscription).ToList();
        var payments = await billingService.GetMemberPaymentsAsync(request.IdMember, subscriptionIds, cancellationToken);

        var timeZoneId = await timeService.GetTenantTimeZoneIdAsync(request.IdTenant, cancellationToken);
        DateTime Local(DateTime utc) => timeService.ConvertDateFromZoneId(utc, timeZoneId);

        // Time without a membership, kept on the membership that ended it.
        var gaps = new Dictionary<int, string>();
        DateTime? coveredUntil = null;
        foreach (var subscription in subscriptions.Where(s => s.CancelledAt is null))
        {
            var (from, to) = (Local(subscription.StartDate).Date, Local(subscription.EndDate).Date);
            if (coveredUntil is { } end && (from - end).Days > DaysWithoutMembershipToShow)
                gaps[subscription.IdSubscription] = Length(end, from);
            if (coveredUntil is null || to > coveredUntil) coveredUntil = to;
        }

        var memberships = subscriptions.Select(subscription =>
        {
            var paid = payments
                .Where(p => p.Lines.Any(l => l.IdSubscription == subscription.IdSubscription))
                .ToList();
            var payer = paid.FirstOrDefault(p => p.IdMember != request.IdMember)?.PayerName;

            return (Sort: subscription.StartDate, Gap: gaps.GetValueOrDefault(subscription.IdSubscription), Row: new HistoryRowDto
            {
                Title = string.IsNullOrWhiteSpace(subscription.SellingPlanName) ? "Membresía" : subscription.SellingPlanName,
                Amount = paid.Count == 0 ? null : paid.Sum(p => p.Total),
                From = Local(subscription.StartDate),
                To = Local(subscription.EndDate),
                PaidOn = paid.Count == 0 ? null : Local(paid[0].Date),
                PaidBy = payer,
                Extras = [.. paid.SelectMany(p => p.Lines).Where(l => l.IdSubscription is null).Select(l => l.Description)],
                IsCancelled = subscription.CancelledAt.HasValue,
                CancellationReason = subscription.CancellationReason
            });
        });

        var loosePayments = payments
            .Where(p => !p.Lines.Any(l => l.IdSubscription is { } id && subscriptionIds.Contains(id)))
            .Select(p => (Sort: p.Date, Gap: (string?)null, Row: new HistoryRowDto
            {
                Title = "Pago",
                Amount = p.Total,
                PaidOn = Local(p.Date),
                Extras = [.. p.Lines.Select(l => l.Description)]
            }));

        var entries = memberships.Concat(loosePayments)
            .OrderByDescending(e => e.Sort)
            .Take(request.ShowAll ? int.MaxValue : RowsInMemberFile)
            .ToList();

        var rows = new List<HistoryRowDto>();
        for (var i = 0; i < entries.Count; i++)
        {
            rows.Add(entries[i].Row);
            // A gap goes between two rows: the older one has to be on screen.
            if (entries[i].Gap is { } gap && i < entries.Count - 1)
                rows.Add(new HistoryRowDto { Title = "Sin membresía", Gap = gap });
        }

        return new MemberHistoryDto { MemberId = request.IdMember, Rows = rows };
    }

    private static string Length(DateTime from, DateTime to)
    {
        var months = 0;
        while (from.AddMonths(months + 1) <= to) months++;

        return months switch
        {
            0 => $"{(to - from).Days} días",
            1 => "1 mes",
            _ => $"{months} meses"
        };
    }
}
