using Acxess.Shared.Abstractions;
using Microsoft.EntityFrameworkCore;

namespace Acxess.Analytics.Infrastructure.Persistence;

public class AnalyticsSeeder(AnalyticsModuleContext context) : IDataSeeder
{
    public async Task SeedAsync()
    {
        await context.Database.MigrateAsync();
    }
}
