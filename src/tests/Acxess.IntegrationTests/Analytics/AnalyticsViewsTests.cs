using System.Text.RegularExpressions;
using Acxess.Analytics.Infrastructure.Persistence;
using Acxess.IntegrationTests.Setup;
using Acxess.Membership.Domain.Entities;
using Acxess.Membership.Infrastructure.Persistence;
using Acxess.Shared.Enums;
using FluentAssertions;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Acxess.IntegrationTests.Analytics;

// Spec 001: the Analytics views work, expose no personal data, and analytics_reader can read only them.
[Collection("IntegrationTests")]
public class AnalyticsViewsTests(CustomWebApplicationFactory factory) : IAsyncLifetime
{
    // A database user without login stands in for the acxess_analytics login that Ansible adds to the role.
    private const string Probe = "analytics_probe";
    private string _connectionString = default!;

    public async Task InitializeAsync()
    {
        await factory.ResetDatabaseAsync();

        using var scope = factory.Services.CreateScope();
        var connectionString = scope.ServiceProvider.GetRequiredService<AnalyticsModuleContext>().Database.GetConnectionString();
        // No pooling: a connection left inside EXECUTE AS after an error must never be reused.
        _connectionString = new SqlConnectionStringBuilder(connectionString) { Pooling = false }.ConnectionString;

        await ExecuteAsync($"""
            IF USER_ID('{Probe}') IS NULL
            BEGIN
                CREATE USER {Probe} WITHOUT LOGIN;
                ALTER ROLE analytics_reader ADD MEMBER {Probe};
            END
            """);
    }

    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task Analytics_reader_can_read_every_view()
    {
        var views = await QueryAsync("SELECT name FROM sys.views WHERE schema_id = SCHEMA_ID('Analytics')", r => r.GetString(0));

        views.Should().HaveCount(8);
        foreach (var view in views)
        {
            var read = () => ExecuteAsync($"SELECT TOP 0 * FROM Analytics.[{view}]", asProbe: true);
            await read.Should().NotThrowAsync($"Analytics.{view} must compile and be readable by analytics_reader");
        }
    }

    [Theory]
    [InlineData("SELECT TOP 1 * FROM Membership.Members", 229)]
    [InlineData("SELECT TOP 1 * FROM [Identity].AspNetUsers", 229)]
    [InlineData("DELETE FROM Membership.Members", 229)]
    [InlineData("CREATE TABLE Analytics.Probe (Id int)", 262)]
    public async Task Analytics_reader_cannot_read_base_tables_or_write(string sql, int permissionError)
    {
        var act = () => ExecuteAsync(sql, asProbe: true);

        (await act.Should().ThrowAsync<SqlException>()).Which.Number.Should().Be(permissionError);
    }

    [Fact]
    public async Task Views_expose_no_personal_columns()
    {
        var columns = await QueryAsync(
            "SELECT TABLE_NAME, COLUMN_NAME FROM INFORMATION_SCHEMA.COLUMNS WHERE TABLE_SCHEMA = 'Analytics'",
            r => (Table: r.GetString(0), Column: r.GetString(1)));
        var personal = new Regex("name|phone|email|photo|note|reason|description", RegexOptions.IgnoreCase);

        columns.Should().NotBeEmpty();
        columns.Where(c => !c.Column.StartsWith("has_") && personal.IsMatch(c.Column))
            .Should().BeEmpty("views must not expose names, phones, emails, photos or owner free text (spec 001, R5)");
    }

    [Theory]
    [InlineData(2026, 1, 25, -1)] // before expiry: the domain starts it on the previous EndDate, the gap must still be negative
    [InlineData(2026, 3, 10, 1)]  // after expiry and the grace days
    public async Task Renewals_give_days_between_expiry_and_renewal(int year, int month, int day, int expectedSign)
    {
        var idTenant = (await QueryAsync("""
            INSERT INTO [Identity].Tenants (Name, IsActive, TimeZoneId, CreatedAt)
            OUTPUT INSERTED.IdTenant
            VALUES ('Test gym', 1, 'America/Mexico_City', SYSUTCDATETIME())
            """, r => r.GetInt32(0))).Single();

        using var scope = factory.Services.CreateScope();
        var membership = scope.ServiceProvider.GetRequiredService<MembershipModuleContext>();
        var member = Member.Create(idTenant, "Test", "Member", 1, new DateTime(2026, 1, 1));
        member.Subscribe(1, "Mensualidad", 500m, 1, 1, DurationSubscriptionUnit.Months, [], [], new DateTime(2026, 1, 1));
        member.Subscribe(1, "Mensualidad", 500m, 1, 1, DurationSubscriptionUnit.Months, [], [], new DateTime(year, month, day));
        membership.Members.Add(member);
        await membership.SaveChangesAsync();

        var first = member.OwnedSubscriptions.MinBy(s => s.CreatedAt)!;
        var second = member.OwnedSubscriptions.MaxBy(s => s.CreatedAt)!;
        var renewals = await QueryAsync(
            $"SELECT IdSubscription, days_gap FROM Analytics.renewals WHERE IdMember = {member.IdMember}",
            r => (r.GetInt32(0), r.GetInt32(1)),
            asProbe: true);

        var expectedGap = (second.CreatedAt.Date - first.EndDate.Date).Days;
        Math.Sign(expectedGap).Should().Be(expectedSign);
        renewals.Should().ContainSingle().Which.Should().Be((second.IdSubscription, expectedGap));
    }

    private async Task<List<T>> QueryAsync<T>(string sql, Func<SqlDataReader, T> read, bool asProbe = false)
    {
        await using var connection = new SqlConnection(_connectionString);
        await connection.OpenAsync();
        await using var command = new SqlCommand(asProbe ? $"EXECUTE AS USER = '{Probe}'; {sql}" : sql, connection);
        await using var reader = await command.ExecuteReaderAsync();

        var rows = new List<T>();
        // Walk every result set: an error after EXECUTE AS only surfaces when its result is reached.
        do
        {
            while (await reader.ReadAsync()) rows.Add(read(reader));
        } while (await reader.NextResultAsync());
        return rows;
    }

    private Task ExecuteAsync(string sql, bool asProbe = false) => QueryAsync(sql, _ => 0, asProbe);
}
