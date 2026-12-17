using Acxess.Membership.Application.Features.Subscriptions.Commands;
using Acxess.Shared.IntegrationServices;
using MediatR;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Serilog.Context;

namespace Acxess.Membership.Infrastructure.BackgroundJobs;

// Spec 004. Every Saturday at 12:00 in the gym's time zone, one summary per branch.
// A second worker, not an extension of the daily one: each fails alone. If the app is not running at 12:00, that week is not sent later (R5).
public class WeeklySummaryWorker(
    IServiceScopeFactory scopeFactory,
    TimeProvider timeProvider,
    ILogger<WeeklySummaryWorker> logger) : BackgroundService
{
    private const string DefaultTimeZoneId = "America/Mexico_City";

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        const string JobName = nameof(WeeklySummaryWorker);

        using (LogContext.PushProperty("BackgroundJob", JobName))
        {
            logger.LogInformation("Background job started | JobName: {JobName}", JobName);
            await Task.Delay(TimeSpan.FromSeconds(30), stoppingToken); // as the daily worker: let the migrations finish

            var lastRunUtc = DateTime.MinValue;

            while (!stoppingToken.IsCancellationRequested)
            {
                try
                {
                    using var scope = scopeFactory.CreateScope();
                    var tenants = await scope.ServiceProvider.GetRequiredService<IIdentityIntegrationService>()
                        .GetActiveTenantsWithTimeZonesAsync(stoppingToken);

                    if (tenants.Count == 0)
                    {
                        logger.LogInformation("No active tenants | Action: sleeping one hour");
                        await Task.Delay(TimeSpan.FromHours(1), stoppingToken);
                        continue;
                    }

                    // Never look before the last run: a timer that wakes a few ms early must not repeat the week.
                    var after = timeProvider.GetUtcNow().UtcDateTime;
                    if (lastRunUtc > after) after = lastRunUtc;

                    var runs = tenants
                        .Select(t => (t.TenantId, ZoneId: string.IsNullOrEmpty(t.TimeZoneId) ? DefaultTimeZoneId : t.TimeZoneId))
                        .Select(t => (t.TenantId, t.ZoneId, RunUtc: NextRunUtc(after, t.ZoneId)))
                        .ToList();
                    var nextRunUtc = runs.Min(r => r.RunUtc);

                    var delay = nextRunUtc - timeProvider.GetUtcNow().UtcDateTime;
                    if (delay > TimeSpan.Zero)
                    {
                        logger.LogInformation("Next weekly summary at {NextRunUtc:u} | Sleeping {DelayHours:F1} hours", nextRunUtc, delay.TotalHours);
                        await Task.Delay(delay, stoppingToken);
                    }

                    lastRunUtc = nextRunUtc;
                    var mediator = scope.ServiceProvider.GetRequiredService<IMediator>();

                    foreach (var run in runs.Where(r => r.RunUtc == nextRunUtc))
                    {
                        try
                        {
                            var command = new SendWeeklySummaryCommand(FromUtc(run.RunUtc, run.ZoneId), run.RunUtc) { IdTenant = run.TenantId };
                            var result = await mediator.Send(command, stoppingToken);

                            if (result.IsFailure)
                                logger.LogError("Weekly summary failed | TenantId: {TenantId}, ErrorCode: {ErrorCode}", run.TenantId, result.Error.Code);
                        }
                        catch (Exception ex) when (ex is not OperationCanceledException)
                        {
                            // R4: one branch failing does not stop the others.
                            logger.LogError(ex, "Unhandled exception in weekly summary | TenantId: {TenantId}", run.TenantId);
                        }
                    }
                }
                catch (OperationCanceledException)
                {
                    logger.LogWarning("Background job canceled | JobName: {JobName}", JobName);
                }
                catch (Exception ex)
                {
                    logger.LogError(ex, "Unhandled exception in background job | JobName: {JobName}", JobName);
                    await Task.Delay(TimeSpan.FromMinutes(15), stoppingToken);
                }
            }
        }
    }

    // The next Saturday 12:00 of the gym, strictly after utcNow: at 12:00 sharp it is already next week's.
    public static DateTime NextRunUtc(DateTime utcNow, string timeZoneId)
    {
        var zone = TimeZoneInfo.FindSystemTimeZoneById(timeZoneId);
        var local = TimeZoneInfo.ConvertTimeFromUtc(utcNow, zone);

        var daysToSaturday = ((int)DayOfWeek.Saturday - (int)local.DayOfWeek + 7) % 7;
        var run = local.Date.AddDays(daysToSaturday).AddHours(12);
        if (run <= local) run = run.AddDays(7);

        return TimeZoneInfo.ConvertTimeToUtc(run, zone);
    }

    // The start of the week: the same Saturday 12:00 of the gym, seven days earlier (an hour apart in UTC across a clock change).
    public static DateTime FromUtc(DateTime runUtc, string timeZoneId)
    {
        var zone = TimeZoneInfo.FindSystemTimeZoneById(timeZoneId);
        return TimeZoneInfo.ConvertTimeToUtc(TimeZoneInfo.ConvertTimeFromUtc(runUtc, zone).AddDays(-7), zone);
    }
}
