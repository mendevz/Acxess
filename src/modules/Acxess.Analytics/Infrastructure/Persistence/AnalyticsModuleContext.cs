using Microsoft.EntityFrameworkCore;

namespace Acxess.Analytics.Infrastructure.Persistence;

// No entities: this context only owns the migrations of the analytics schema (views and role, plain SQL).
public class AnalyticsModuleContext(DbContextOptions<AnalyticsModuleContext> options) : DbContext(options)
{
    public const string Schema = "Analytics";

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);
        modelBuilder.HasDefaultSchema(Schema);
    }
}
