namespace Acxess.Shared.IntegrationServices;

public interface IBillingIntegrationService
{
    // Cancelled memberships are corrections: their payments do not count.
    Task<MemberFinancialStatsDto> GetMemberStatsAsync(int memberId, IReadOnlyCollection<int> cancelledSubscriptionIds, CancellationToken cancellationToken = default);
    // What the member paid, plus what others paid for the given memberships (groups).
    Task<List<MemberPaymentDto>> GetMemberPaymentsAsync(int memberId, IReadOnlyCollection<int> subscriptionIds, CancellationToken cancellationToken = default);
    // Spec 004: what a branch recorded from fromUtc (included) to toUtc (excluded). A background job has no tenant, so the branch is a parameter.
    Task<decimal> GetPaymentsTotalAsync(int tenantId, DateTime fromUtc, DateTime toUtc, IReadOnlyCollection<int> cancelledSubscriptionIds, CancellationToken cancellationToken = default);
    // Moves the payments of a member of the current branch, and their lines, to another branch of the same owner.
    Task MoveMemberPaymentsAsync(int memberId, int targetTenantId, CancellationToken cancellationToken = default);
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
