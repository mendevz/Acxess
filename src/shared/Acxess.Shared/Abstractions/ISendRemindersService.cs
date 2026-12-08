namespace Acxess.Shared.Abstractions;

public record ExpirationReport(string AdminPhone, string AdminName, string TenantName, IReadOnlyList<string> MemberNames);

public interface ISendRemindersService
{
    Task<bool> SendExpirationReportAsync(ExpirationReport report, CancellationToken cancellationToken = default);
}
