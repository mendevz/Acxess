namespace Acxess.Shared.Abstractions;

public record ExpirationReport(string AdminPhone, string AdminName, string TenantName, IReadOnlyList<string> MemberNames);

// Spec 004. Money is the total recorded in the week; ExpiredNames are the members without renewal recorded.
public record WeeklySummary(string AdminPhone, string AdminName, string TenantName, int Renewals, int NewMembers, decimal Money, IReadOnlyList<string> ExpiredNames);

public interface ISendRemindersService
{
    Task<bool> SendWeeklySummaryAsync(WeeklySummary summary, CancellationToken cancellationToken = default);
    Task<bool> SendExpirationReportAsync(ExpirationReport report, CancellationToken cancellationToken = default);
}
