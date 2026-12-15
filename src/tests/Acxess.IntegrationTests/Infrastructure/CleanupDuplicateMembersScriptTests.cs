using Acxess.Billing.Domain.Entities;
using Acxess.Billing.Infrastructure.Persistence;
using Acxess.IntegrationTests.Setup;
using Acxess.Membership.Domain.Entities;
using Acxess.Membership.Infrastructure.Persistence;
using Acxess.Shared.Abstractions;
using Acxess.Shared.Enums;
using FluentAssertions;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Moq;

namespace Acxess.IntegrationTests.Infrastructure;

// Spec 002, AC17: the cleanup script, run on invented people. The script is the one the user runs in production.
[Collection("IntegrationTests")]
public class CleanupDuplicateMembersScriptTests(CustomWebApplicationFactory factory) : IAsyncLifetime
{
    private string _connectionString = default!;
    private readonly List<(int Person, Member Member)> _people = [];
    private readonly HashSet<int> _paid = [];

    public async Task InitializeAsync()
    {
        await factory.ResetDatabaseAsync();
        using var scope = factory.Services.CreateScope();
        _connectionString = scope.ServiceProvider.GetRequiredService<MembershipModuleContext>().Database.GetConnectionString()!;
    }

    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task Dry_run_changes_nothing_but_shows_the_plan()
    {
        var m = await SeedAsync();
        var before = await SnapshotAsync();

        var result = await RunAsync(apply: 0);

        (await SnapshotAsync()).Should().Be(before);
        Last(result, "Result").Should().Be("DRY RUN: nothing changed");
        Roles(result).Should().Contain(new Dictionary<string, string>
        {
            [m["loserFirst"]] = "DELETE", [m["keepFirst"]] = "KEEP",
            [m["keepLowId"]] = "KEEP", [m["loserHighId"]] = "DELETE",
            [m["overlapOld"]] = "SKIP", [m["overlapNew"]] = "KEEP",
            [m["noPurchases1"]] = "SKIP", [m["noPurchases2"]] = "SKIP",
            [m["cancelled"]] = "DELETE", [m["afterCancelled"]] = "KEEP",
            [m["alreadyDeleted"]] = "ALREADY",
        });
    }

    [Fact]
    public async Task Apply_follows_the_rule()
    {
        var m = await SeedAsync();
        var subscriptions = await ScalarAsync("SELECT COUNT(*) FROM Membership.Subscriptions");

        var result = await RunAsync(apply: 1);

        Last(result, "Result").Should().Be("APPLIED");
        // Rule 1 and 3: the latest purchase stays, the others are deleted, whatever their IDs.
        (await DeletedIdsAsync()).Should().BeEquivalentTo(
            new[] { m["loserFirst"], m["loserHighId"], m["cancelled"], m["alreadyDeleted"] }.Select(id => int.Parse(id)));
        // Rule 2: the record that stays takes the photo it lacked, keeps its own phone, and does not lose its photo.
        (await RowAsync(m["keepFirst"])).Should().Be(("photo-first-loser", "5550000001"));
        (await RowAsync(m["keepLowId"])).Should().Be(("photo-keep", "5550000002"));
        // Memberships and payments are never created or lost.
        (await ScalarAsync("SELECT COUNT(*) FROM Membership.Subscriptions")).Should().Be(subscriptions);
    }

    [Fact]
    public async Task Apply_gathers_the_history_in_the_record_that_stays_and_its_branch_sees_it()
    {
        var m = await SeedAsync();
        var keep = int.Parse(m["keepFirst"]);
        var loser = int.Parse(m["loserFirst"]);

        await RunAsync(apply: 1);

        // Both purchases and both payments are now owned by the record that stays, in its branch (2); the loser has nothing.
        (await ScalarAsync($"SELECT COUNT(*) FROM Membership.Subscriptions WHERE IdMemberOwner = {keep} AND IdTenant = 2")).Should().Be(2);
        (await ScalarAsync($"SELECT COUNT(*) FROM Membership.SubscriptionMembers WHERE IdMember = {keep} AND IdTenant = 2")).Should().Be(2);
        (await ScalarAsync($"SELECT COUNT(*) FROM Billing.MemberTransactions WHERE IdMember = {keep} AND IdTenant = 2")).Should().Be(2);
        (await ScalarAsync($"SELECT COUNT(*) FROM Billing.MemberTransactionDetails d JOIN Billing.MemberTransactions t ON t.IdMemberTransaction = d.IdMemberTransaction WHERE t.IdMember = {keep} AND d.IdTenant = 2")).Should().Be(2);
        (await ScalarAsync($"SELECT COUNT(*) FROM Membership.Subscriptions WHERE IdMemberOwner = {loser}")).Should().Be(0);
        (await ScalarAsync($"SELECT COUNT(*) FROM Billing.MemberTransactions WHERE IdMember = {loser}")).Should().Be(0);

        // What the app does: the file of the member, read from its branch, shows the whole history.
        using var scope = factory.Services.CreateScope();
        var options = scope.ServiceProvider.GetRequiredService<DbContextOptions<MembershipModuleContext>>();
        await using var context = new MembershipModuleContext(options, Mock.Of<ICurrentTenant>(t => t.Id == 2));
        var history = await context.Members.Where(x => x.IdMember == keep)
            .SelectMany(x => x.SubscriptionMemberships.Select(sm => sm.Subscription)).CountAsync();
        history.Should().Be(2);
    }

    [Fact]
    public async Task A_person_confirmed_by_the_owner_is_gathered_even_when_the_memberships_overlap()
    {
        var m = await SeedAsync();
        var overlapOld = int.Parse(m["overlapOld"]);
        var overlapNew = int.Parse(m["overlapNew"]);

        var result = await RunAsync(apply: 1, samePerson: 3);

        Rows(result, "Person").Single(r => r[1] == m["overlapOld"])[4].Should().Be("overlaps, confirmed same person");
        Roles(result)[m["overlapOld"]].Should().Be("DELETE");
        (await ScalarAsync($"SELECT COUNT(*) FROM Membership.Subscriptions WHERE IdMemberOwner = {overlapNew}")).Should().Be(2);
        (await ScalarAsync($"SELECT COUNT(*) FROM Membership.Subscriptions WHERE IdMemberOwner = {overlapOld}")).Should().Be(0);
        (await DeletedIdsAsync()).Should().Contain(overlapOld);
        // The people the owner did not confirm are still left out.
        Roles(result)[m["afterCancelled"]].Should().Be("KEEP");
    }

    [Fact]
    public async Task Confirming_a_person_that_is_not_in_the_input_stops_the_script()
    {
        await SeedAsync();

        var act = () => RunAsync(apply: 1, samePerson: 12345);

        (await act.Should().ThrowAsync<SqlException>()).Which.Number.Should().Be(50006);
    }

    [Fact]
    public async Task A_group_membership_is_left_out_and_nothing_moves()
    {
        var companion = Add(person: 0, tenant: 1, "Gema");
        await SaveAsync();
        _people.RemoveAll(p => p.Person == 0); // the companion is not part of the input
        var owner = AddGroup(person: 7, tenant: 1, "Hugo", companion);
        var newer = Add(person: 7, tenant: 2, "Hugo", purchasedDaysAgo: 80);
        await SaveAsync();
        var before = await SnapshotAsync();

        var result = await RunAsync(apply: 1);

        Roles(result)[Id(owner)].Should().Be("SKIP");
        Roles(result)[Id(newer)].Should().Be("KEEP");
        Rows(result, "Kind").Should().BeEmpty();
        (await SnapshotAsync()).Should().Be(before);
    }

    [Fact]
    public async Task A_second_run_changes_nothing()
    {
        await SeedAsync();
        await RunAsync(apply: 1);
        var afterFirst = await SnapshotAsync();

        var second = await RunAsync(apply: 1);

        (await SnapshotAsync()).Should().Be(afterFirst);
        Rows(second, "DeletedIdMember").Should().BeEmpty();
        Rows(second, "Kind").Should().BeEmpty();
        Rows(second, "CopiedToIdMember").Should().BeEmpty();
    }

    [Fact]
    public async Task It_stops_and_saves_nothing_when_a_record_to_delete_has_a_current_membership()
    {
        await SeedAsync();
        var current = Add(person: 99, tenant: 1, "Eva", purchasedDaysAgo: 10);
        Add(person: 99, tenant: 2, "Eva", purchasedDaysAgo: 5);
        await SaveAsync();
        var before = await SnapshotAsync();

        var act = () => RunAsync(apply: 1);

        (await act.Should().ThrowAsync<SqlException>()).Which.Number.Should().Be(50003);
        (await SnapshotAsync()).Should().Be(before);
        (await DeletedIdsAsync()).Should().NotContain(current.IdMember);
    }

    // The finder gives the owner the list that goes into the input: the same pairs, grouped, and nobody else.
    [Fact]
    public async Task The_finder_lists_each_pair_together_ignoring_accents_and_case()
    {
        var m = await SeedAsync();
        var accent = Add(person: 8, tenant: 1, "JOSÉ", purchasedDaysAgo: 30);
        var plain = Add(person: 8, tenant: 2, "jose", purchasedDaysAgo: 20);
        Add(person: 9, tenant: 1, "Unico", purchasedDaysAgo: 20);
        await SaveAsync();

        await using var connection = new SqlConnection(_connectionString);
        await connection.OpenAsync();
        var sql = await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory, "find-duplicate-members.sql"));
        await using var reader = await new SqlCommand(sql, connection).ExecuteReaderAsync();
        var groups = new Dictionary<long, List<int>>();
        while (await reader.ReadAsync())
        {
            var person = Convert.ToInt64(reader["Person"]);
            if (!groups.TryAdd(person, [reader.GetInt32(reader.GetOrdinal("IdMember"))]))
                groups[person].Add(reader.GetInt32(reader.GetOrdinal("IdMember")));
        }

        var expected = _people.Where(p => p.Person is >= 1 and <= 8 && p.Person != 6) // person 6 has a deleted record: not a pair
            .GroupBy(p => p.Person).Select(g => g.Select(p => p.Member.IdMember).Order().ToList());
        groups.Values.Select(ids => ids.Order().ToList()).Should().BeEquivalentTo(expected);
        groups.Values.SelectMany(ids => ids).Should().Contain([accent.IdMember, plain.IdMember]);
    }

    // Invented people. Each pair is one person registered twice. Purchases last one month.
    private async Task<Dictionary<string, string>> SeedAsync()
    {
        // The record that stays is the one with the most recent purchase, even when its ID is higher...
        var loserFirst = Add(1, 1, "Ana", purchasedDaysAgo: 120, photo: "photo-first-loser");
        var keepFirst = Add(1, 2, "Ana", purchasedDaysAgo: 70, phone: "5550000001");
        // ...or lower, and it never loses its own photo or phone.
        var keepLowId = Add(2, 1, "Beto", purchasedDaysAgo: 65, photo: "photo-keep", phone: "5550000002");
        var loserHighId = Add(2, 2, "Beto", purchasedDaysAgo: 100, photo: "photo-other", phone: "5559999999");
        // Overlapping memberships: it may be another person, so the old one is left out.
        var overlapOld = Add(3, 1, "Cora", purchasedDaysAgo: 40);
        var overlapNew = Add(3, 2, "Cora", purchasedDaysAgo: 35);
        // Nobody bought anything: nothing says which one stays.
        var noPurchases1 = Add(4, 1, "Dino");
        var noPurchases2 = Add(4, 2, "Dino");
        // The overlap is explained by a cancelled membership: a correction.
        var cancelled = Add(5, 1, "Elia", purchasedDaysAgo: 50, cancelled: true);
        var afterCancelled = Add(5, 2, "Elia", purchasedDaysAgo: 45);
        // Already deleted: nothing to do.
        var alreadyDeleted = Add(6, 1, "Fidel", purchasedDaysAgo: 120, deleted: true);
        Add(6, 2, "Fidel", purchasedDaysAgo: 80);
        await SaveAsync();

        return new()
        {
            ["loserFirst"] = Id(loserFirst), ["keepFirst"] = Id(keepFirst),
            ["keepLowId"] = Id(keepLowId), ["loserHighId"] = Id(loserHighId),
            ["overlapOld"] = Id(overlapOld), ["overlapNew"] = Id(overlapNew),
            ["noPurchases1"] = Id(noPurchases1), ["noPurchases2"] = Id(noPurchases2),
            ["cancelled"] = Id(cancelled), ["afterCancelled"] = Id(afterCancelled),
            ["alreadyDeleted"] = Id(alreadyDeleted),
        };
    }

    private static string Id(Member member) => member.IdMember.ToString();

    private Member Add(int person, int tenant, string firstName, int? purchasedDaysAgo = null,
        string? photo = null, string? phone = null, bool cancelled = false, bool deleted = false)
    {
        var now = DateTime.UtcNow;
        var member = Member.Create(tenant, firstName, "Prueba", 1, now.AddDays(-200), phone, null, photo);
        if (purchasedDaysAgo is { } days)
        {
            var date = now.AddDays(-days);
            member.Subscribe(1, "Mensualidad", 450m, 1, 1, DurationSubscriptionUnit.Months, [], [], date);
            if (cancelled) member.OwnedSubscriptions.Single().Cancel("test", 1, date);
        }
        if (deleted) member.Delete(1);
        _people.Add((person, member));
        return member;
    }

    private Member AddGroup(int person, int tenant, string firstName, Member companion)
    {
        var date = DateTime.UtcNow.AddDays(-120);
        var member = Member.Create(tenant, firstName, "Prueba", 1, date.AddDays(-80));
        member.Subscribe(1, "Plan grupal", 450m, 1, 1, DurationSubscriptionUnit.Months, [companion.IdMember], [], date);
        _people.Add((person, member));
        return member;
    }

    // Saved one by one, in the order they were added, so IDs follow that order. Each purchase also gets its payment.
    private async Task SaveAsync()
    {
        using var scope = factory.Services.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<MembershipModuleContext>();
        foreach (var (_, member) in _people.Where(p => p.Member.IdMember == 0))
        {
            context.Members.Add(member);
            await context.SaveChangesAsync();
        }

        var billing = scope.ServiceProvider.GetRequiredService<BillingModuleContext>();
        foreach (var (_, member) in _people.Where(p => p.Member.OwnedSubscriptions.Count > 0 && _paid.Add(p.Member.IdMember)))
        {
            var payment = MemberTransaction.Create(member.IdTenant, member.IdMember, "Prueba", 1, 450m, 1, DateTime.UtcNow);
            payment.AddSubscriptionItem(member.OwnedSubscriptions.Single().IdSubscription, "Mensualidad", 450m);
            billing.MemberTransactions.Add(payment);
        }
        await billing.SaveChangesAsync();
    }

    private record ResultSet(string[] Columns, List<string[]> Rows);

    // Same session for the input and the script, like two -i files in sqlcmd. The script is sent as the user runs it.
    private async Task<List<ResultSet>> RunAsync(int apply, params int[] samePerson)
    {
        var script = (await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory, "cleanup-duplicate-members.sql")))
            .Replace("$(Apply)", apply.ToString());
        var values = string.Join(",", _people.Select(p => $"({p.Person},{p.Member.IdMember})"));

        await using var connection = new SqlConnection(_connectionString);
        await connection.OpenAsync();
        var confirmed = samePerson.Length == 0 ? "" :
            $" CREATE TABLE #SamePerson (Person int NOT NULL); INSERT INTO #SamePerson VALUES {string.Join(",", samePerson.Select(p => $"({p})"))};";
        await using (var input = new SqlCommand($"CREATE TABLE #People (Person int NOT NULL, IdMember int NOT NULL); INSERT INTO #People VALUES {values};{confirmed}", connection))
            await input.ExecuteNonQueryAsync();

        await using var command = new SqlCommand(script, connection);
        await using var reader = await command.ExecuteReaderAsync();
        var sets = new List<ResultSet>();
        do
        {
            var columns = Enumerable.Range(0, reader.FieldCount).Select(reader.GetName).ToArray();
            var rows = new List<string[]>();
            while (await reader.ReadAsync())
                rows.Add(Enumerable.Range(0, reader.FieldCount).Select(i => Convert.ToString(reader.GetValue(i))!).ToArray());
            sets.Add(new ResultSet(columns, rows));
        } while (await reader.NextResultAsync());
        return sets;
    }

    private static List<string[]> Rows(List<ResultSet> sets, string firstColumn) =>
        sets.Single(s => s.Columns.Length > 0 && s.Columns[0] == firstColumn).Rows;

    private static string Last(List<ResultSet> sets, string firstColumn) => Rows(sets, firstColumn).Single()[0];

    // IdMember -> Role, from the plan the script prints.
    private static Dictionary<string, string> Roles(List<ResultSet> sets) =>
        Rows(sets, "Person").ToDictionary(r => r[1], r => r[3]);

    private async Task<string> SnapshotAsync()
    {
        await using var connection = new SqlConnection(_connectionString);
        await connection.OpenAsync();
        await using var command = new SqlCommand("""
            SELECT (SELECT STRING_AGG(CONCAT(IdMember, '|', IsDeleted, '|', PhotoUrl, '|', Phone, '|', UpdatedAt), ';')
                           WITHIN GROUP (ORDER BY IdMember) FROM Membership.Members)
                   + '#' + (SELECT STRING_AGG(CONCAT(IdSubscription, '|', IdMemberOwner, '|', IdTenant), ';') WITHIN GROUP (ORDER BY IdSubscription) FROM Membership.Subscriptions)
                   + '#' + (SELECT STRING_AGG(CONCAT(IdSubscriptionMember, '|', IdMember, '|', IdTenant), ';') WITHIN GROUP (ORDER BY IdSubscriptionMember) FROM Membership.SubscriptionMembers)
                   + '#' + (SELECT STRING_AGG(CONCAT(IdMemberTransaction, '|', IdMember, '|', IdTenant), ';') WITHIN GROUP (ORDER BY IdMemberTransaction) FROM Billing.MemberTransactions)
            """, connection);
        return (string)(await command.ExecuteScalarAsync())!;
    }

    private async Task<int> ScalarAsync(string sql)
    {
        await using var connection = new SqlConnection(_connectionString);
        await connection.OpenAsync();
        await using var command = new SqlCommand(sql, connection);
        return (int)(await command.ExecuteScalarAsync())!;
    }

    private async Task<List<int>> DeletedIdsAsync()
    {
        await using var connection = new SqlConnection(_connectionString);
        await connection.OpenAsync();
        await using var command = new SqlCommand("SELECT IdMember FROM Membership.Members WHERE IsDeleted = 1", connection);
        await using var reader = await command.ExecuteReaderAsync();
        var ids = new List<int>();
        while (await reader.ReadAsync()) ids.Add(reader.GetInt32(0));
        return ids;
    }

    private async Task<(string? Photo, string? Phone)> RowAsync(string idMember)
    {
        await using var connection = new SqlConnection(_connectionString);
        await connection.OpenAsync();
        await using var command = new SqlCommand($"SELECT PhotoUrl, Phone FROM Membership.Members WHERE IdMember = {int.Parse(idMember)}", connection);
        await using var reader = await command.ExecuteReaderAsync();
        await reader.ReadAsync();
        return (reader.IsDBNull(0) ? null : reader.GetString(0), reader.IsDBNull(1) ? null : reader.GetString(1));
    }
}
