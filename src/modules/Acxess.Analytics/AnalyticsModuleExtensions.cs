using Acxess.Analytics.Infrastructure.Persistence;
using Acxess.Shared.Abstractions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Acxess.Analytics;

public static class AnalyticsModuleExtensions
{
    // Register last: its seeder runs the migration that creates views over the other modules' tables.
    public static IServiceCollection AddAnalyticsModule(this IServiceCollection services, IConfiguration configuration)
    {
        var connectionString = configuration.GetConnectionString("Default");

        services.AddDbContext<AnalyticsModuleContext>(options =>
            options.UseSqlServer(connectionString, sqlOptions =>
                sqlOptions.MigrationsHistoryTable("__AnalyticsMigrationsHistory", AnalyticsModuleContext.Schema)));

        services.AddScoped<IDataSeeder, AnalyticsSeeder>();

        return services;
    }
}
