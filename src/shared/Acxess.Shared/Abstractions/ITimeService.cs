
namespace Acxess.Shared.Abstractions;

public interface ITimeService
{
    DateTime GetUtcNow();
    DateTime ConvertDateFromZoneId(DateTime date, string timeZoneId);
    Task<DateTime> GetLocalNowAsync(int idTenant, CancellationToken cancellationToken = default);
    Task<DateTime> GetLocalTodayAsync(int idTenant, CancellationToken cancellationToken = default);
    Task<DateTime> ConvertUtcToLocalAsync(DateTime utcDateTime, int tenantId, CancellationToken cancellationToken = default);
    Task<string> GetTenantTimeZoneIdAsync( int tenantId, CancellationToken cancellationToken = default);
}

public static class TimeServiceExtensions
{
    // The gym's local midnight, in UTC: where "today" starts for dates stored in the database.
    public static async Task<DateTime> GetStartOfTodayUtcAsync(
        this ITimeService timeService, int idTenant, CancellationToken cancellationToken = default)
    {
        var localToday = await timeService.GetLocalTodayAsync(idTenant, cancellationToken);
        var zone = TimeZoneInfo.FindSystemTimeZoneById(await timeService.GetTenantTimeZoneIdAsync(idTenant, cancellationToken));
        return TimeZoneInfo.ConvertTimeToUtc(localToday, zone);
    }
}
