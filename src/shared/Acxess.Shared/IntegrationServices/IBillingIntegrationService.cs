namespace Acxess.Shared.IntegrationServices;

public interface IBillingIntegrationService
{
    // Cancelled memberships are corrections: their payments do not count.
    Task<MemberFinancialStatsDto> GetMemberStatsAsync(int memberId, IReadOnlyCollection<int> cancelledSubscriptionIds, CancellationToken cancellationToken = default);
    // What the member paid, plus what others paid for the given memberships (groups).
    Task<List<MemberPaymentDto>> GetMemberPaymentsAsync(int memberId, IReadOnlyCollection<int> subscriptionIds, CancellationToken cancellationToken = default);
}

public record MemberFinancialStatsDto(
    decimal TotalSpent, 
    decimal AverageTicket, 
    int TotalTransactions,
    string PaymentBehaviorLabel,
    string PaymentBehaviorColor 
);

public record MemberPaymentDto(
    DateTime Date,
    decimal Total,
    int? IdMember,
    string? PayerName,
    List<PaymentLineDto> Lines
);

public record PaymentLineDto(string Description, int? IdSubscription);
