using Acxess.IntegrationTests.Setup;
using Acxess.Membership.Application.Features.Members.Queries;
using Acxess.Membership.Domain.Entities;
using Acxess.Membership.Infrastructure.Persistence;
using FluentAssertions;
using MediatR;
using Microsoft.Extensions.DependencyInjection;

namespace Acxess.IntegrationTests.Membership.Members;

// Spec 002, R7: the three member searches find the same people.
[Collection("IntegrationTests")]
public class MemberSearchTests(CustomWebApplicationFactory factory) : IAsyncLifetime
{
    public async Task InitializeAsync()
    {
        await factory.ResetDatabaseAsync();
        using var scope = factory.Services.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<MembershipModuleContext>();
        context.Members.AddRange(
            Member.Create(1, "José", "López Peña", 1, DateTime.UtcNow),
            Member.Create(1, "Maria", "Lopez", 1, DateTime.UtcNow),
            Member.Create(1, "Luis", "Vega 100%", 1, DateTime.UtcNow));
        await context.SaveChangesAsync();
    }

    public Task DisposeAsync() => Task.CompletedTask;

    [Theory]
    [InlineData("lopez", "José", "Maria")]
    [InlineData("LÓPEZ", "José", "Maria")]
    [InlineData("jose", "José")]
    [InlineData("pena", "José")]
    [InlineData("  jose   lopez ", "José")]
    [InlineData("lopez jose", "José")]
    [InlineData("maria pena")]
    [InlineData("%", "Luis")]
    public async Task Every_Search_Ignores_Accents_Case_And_Word_Order(string term, params string[] expected)
    {
        (await InListAsync(term)).Should().BeEquivalentTo(expected, "member list");
        (await ToRenewAsync(term)).Should().BeEquivalentTo(expected, "renewal");
        (await AsCompanionAsync(term)).Should().BeEquivalentTo(expected, "companions");
    }

    [Fact]
    public async Task Every_Search_Finds_By_Member_Number()
    {
        using var scope = factory.Services.CreateScope();
        var id = scope.ServiceProvider.GetRequiredService<MembershipModuleContext>().Members.Single(m => m.FirstName == "Luis").IdMember;

        (await InListAsync($" {id} ")).Should().Equal("Luis");
        (await ToRenewAsync($" {id} ")).Should().Equal("Luis");
        (await AsCompanionAsync($" {id} ")).Should().Equal("Luis");
    }

    private async Task<List<string>> InListAsync(string term)
        => (await SendAsync(new GetMembersQuery(term, 1))).Value.Members.Select(m => m.FullName.Split(' ')[0]).ToList();

    private async Task<List<string>> ToRenewAsync(string term)
        => (await SendAsync(new GetMemberToRenewQuery(term))).Value.Select(m => m.FirstName).ToList();

    private async Task<List<string>> AsCompanionAsync(string term)
        => (await SendAsync(new SearchEligibleMembersQuery(term))).Value.Select(m => m.FirstName).ToList();

    private async Task<T> SendAsync<T>(IRequest<T> query)
    {
        using var scope = factory.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<IMediator>().Send(query);
    }
}
