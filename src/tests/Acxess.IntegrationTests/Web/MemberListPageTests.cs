using System.Net;
using Acxess.Catalog.Domain.Entities;
using Acxess.Catalog.Infrastructure.Persistence;
using Acxess.IntegrationTests.Setup;
using Acxess.Membership.Domain.Entities;
using Acxess.Membership.Infrastructure.Persistence;
using Acxess.Shared.Enums;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Acxess.IntegrationTests.Web;

// Spec 002, R6 and AC5: the member list has a branch filter.
[Collection("IntegrationTests")]
public class MemberListPageTests(CustomWebApplicationFactory factory) : IAsyncLifetime
{
    private const string Page = "/Membership/DigitalExpedient";
    private int _beto;
    private int _ciro;

    public async Task InitializeAsync()
    {
        await factory.ResetDatabaseAsync();
        using var scope = factory.Services.CreateScope();
        var catalog = scope.ServiceProvider.GetRequiredService<CatalogModuleContext>();
        var plan = SellingPlan.Create(2, "Plan Sur", 1, 1, DurationSubscriptionUnit.Months, 350m, 1, DateTime.UtcNow);
        catalog.SellingPlans.Add(plan);
        await catalog.SaveChangesAsync();
        var context = scope.ServiceProvider.GetRequiredService<MembershipModuleContext>();
        var beto = Member.Create(2, "Beto", "Sur", 1, DateTime.UtcNow);
        beto.Subscribe(plan.IdSellingPlan, "Plan Sur", 1m, 1, 1, DurationSubscriptionUnit.Months, [], [], DateTime.UtcNow.AddMonths(-2)); // the app never saves a member without one
        var ciro = Member.Create(3, "Ciro", "OtroDueño", 1, DateTime.UtcNow);
        context.Members.AddRange(Member.Create(1, "Ana", "Norte", 1, DateTime.UtcNow), beto, ciro);
        await context.SaveChangesAsync();
        (_beto, _ciro) = (beto.IdMember, ciro.IdMember);
    }

    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task The_List_Shows_The_Current_Branch_Another_One_Or_All_And_Never_Another_Gym()
    {
        var current = await GetAsync(Page);
        var sur = await SignedIn.Browser(factory).GetAsync($"{Page}?branch=2");
        var all = await GetAsync($"{Page}?AllBranches=true");

        current.Should().Contain("Ana Norte").And.NotContain("Beto Sur");
        (await sur.Content.ReadAsStringAsync()).Should().Contain("Beto Sur").And.NotContain("Ana Norte");
        sur.Headers.TryGetValues("Set-Cookie", out var cookies);
        (cookies ?? []).Should().NotContain(c => c.StartsWith("Acxess.Branch"), "looking at a branch does not change the current one");
        all.Should().Contain("Ana Norte").And.Contain("Beto Sur").And.Contain("· Sur").And.Contain("Mostrando 2 de 2");
        all.Should().Contain($"\"X-Branch\": \"2\"").And.NotContain("OtroDueño");
        (await GetAsync($"{Page}?handler=Members&AllBranches=true&SearchTerm=o")).Should().Contain("Beto Sur").And.NotContain("OtroDueño");
    }

    [Fact]
    public async Task A_Member_Of_Another_Branch_Opens_And_Is_Edited_In_Their_Branch()
    {
        var detail = await GetAsync($"{Page}?handler=MemberDetail&id={_beto}", branch: "2");
        var edit = await GetAsync($"{Page}?handler=EditMember&id={_beto}", branch: "2");

        detail.Should().Contain("Beto").And.Contain("\"X-Branch\": \"2\"");
        edit.Should().Contain("\"X-Branch\": \"2\"");
        (await GetAsync($"{Page}?handler=MemberDetail&id={_beto}")).Should().NotContain("Beto", "it is not in the current branch");
        (await GetAsync($"{Page}?handler=MemberDetail&id={_beto}", branch: "3")).Should().NotContain("Beto", "branch 3 is not of this owner");
    }

    [Theory]
    [InlineData("X-Branch")]
    [InlineData("?branch=")]
    public async Task A_Request_Changed_By_Hand_Never_Reaches_Another_Gym(string how)
    {
        var browser = SignedIn.Browser(factory);
        var token = (await browser.GetStringAsync(Page)).Split("name=\"__RequestVerificationToken\" type=\"hidden\" value=\"")[1].Split('"')[0];
        HttpRequestMessage ToGym3(HttpMethod method, string url)
        {
            var request = new HttpRequestMessage(method, how == "X-Branch" ? url : $"{url}&branch=3");
            if (how == "X-Branch") request.Headers.Add("X-Branch", "3");
            if (method == HttpMethod.Post) request.Content = new FormUrlEncodedContent(new Dictionary<string, string> { ["__RequestVerificationToken"] = token });
            return request;
        }

        var list = await browser.SendAsync(ToGym3(HttpMethod.Get, $"{Page}?handler=Members&AllBranches=true&SearchTerm=Ciro"));
        await browser.SendAsync(ToGym3(HttpMethod.Post, $"{Page}?handler=DeleteMember&id={_ciro}"));

        (await list.Content.ReadAsStringAsync()).Should().NotContain("Ciro");
        using var scope = factory.Services.CreateScope();
        var ciro = await scope.ServiceProvider.GetRequiredService<MembershipModuleContext>().Members.IgnoreQueryFilters().SingleAsync(m => m.IdMember == _ciro);
        ciro.IsDeleted.Should().BeFalse();
    }

    [Fact]
    public async Task With_One_Branch_There_Is_No_Filter()
    {
        var html = await SignedIn.Browser(factory, """[{"id":1,"name":"Norte"}]""").GetStringAsync(Page);

        html.Should().NotContain("aria-label=\"Sucursal\"");
    }

    [Fact]
    public async Task The_File_Of_A_Member_Without_Memberships_Opens()
    {
        using var scope = factory.Services.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<MembershipModuleContext>();
        var ana = (await context.Members.IgnoreQueryFilters().SingleAsync(m => m.FirstName == "Ana")).IdMember;

        var file = await GetAsync($"{Page}?handler=MemberDetail&id={ana}");

        file.Should().Contain("Nuevo / Sin plan").And.Contain("Sin membresía").And.NotContain("Membresía vencida");
    }

    // Spec 003, R13 and AC10.
    [Fact]
    public async Task The_File_Names_The_Branch_Of_The_Member_Only_With_Two_Or_More()
    {
        var two = await GetAsync($"{Page}?handler=MemberDetail&id={_beto}", branch: "2");

        var one = await SignedIn.Browser(factory, """[{"id":2,"name":"Sur"}]""")
            .GetStringAsync($"{Page}?handler=MemberDetail&id={_beto}&branch=2");

        two.Should().Contain("Sucursal: <span class=\"font-semibold\">Sur</span>");
        WebUtility.HtmlDecode(one).Should().Contain("Beto").And.NotContain("Sucursal:");
    }

    // Spec 003, R16: a moved member keeps the names of what was bought in the other branch.
    [Fact]
    public async Task The_File_Keeps_The_Names_Of_A_Plan_And_An_AddOn_Of_Another_Branch()
    {
        using var scope = factory.Services.CreateScope();
        var catalog = scope.ServiceProvider.GetRequiredService<CatalogModuleContext>();
        var plan = SellingPlan.Create(1, "Plan Norte", 1, 1, DurationSubscriptionUnit.Months, 450m, 1, DateTime.UtcNow);
        var locker = AddOn.Create(1, "LOCKER", "Casillero Norte", 50m, true);
        var foreign = AddOn.Create(3, "OTHER", "De otro dueño", 50m, true);
        catalog.SellingPlans.Add(plan);
        catalog.AddOns.AddRange(locker, foreign);
        await catalog.SaveChangesAsync();
        var context = scope.ServiceProvider.GetRequiredService<MembershipModuleContext>();
        var moved = Member.Create(2, "Mario", "Movido", 1, DateTime.UtcNow);
        moved.Subscribe(plan.IdSellingPlan, "Plan Norte", 450m, 1, 1, DurationSubscriptionUnit.Months, [],
            [new(locker.IdAddOn, "LOCKER", "Casillero Norte", 50m), new(foreign.IdAddOn, "OTHER", "De otro dueño", 50m)], DateTime.UtcNow);
        context.Members.Add(moved);
        await context.SaveChangesAsync();

        var file = await GetAsync($"{Page}?handler=MemberDetail&id={moved.IdMember}", branch: "2");

        file.Should().Contain("Plan Norte").And.Contain("Casillero Norte").And.NotContain("De otro dueño");
    }

    // Spec 003, R14, R16, AC11 and AC13: the whole move, as the screens do it.
    [Fact]
    public async Task Moves_A_Member_From_The_File_Without_Changing_The_Current_Branch()
    {
        using (var scope = factory.Services.CreateScope())
        {
            var catalog = scope.ServiceProvider.GetRequiredService<CatalogModuleContext>();
            catalog.SellingPlans.Add(SellingPlan.Create(1, "Plan Norte", 1, 1, DurationSubscriptionUnit.Months, 450m, 1, DateTime.UtcNow));
            await catalog.SaveChangesAsync();
        }
        var browser = SignedIn.Browser(factory);
        var token = (await browser.GetStringAsync(Page)).Split("name=\"__RequestVerificationToken\" type=\"hidden\" value=\"")[1].Split('"')[0];

        var file = await GetAsync($"{Page}?handler=MemberDetail&id={_beto}", branch: "2");
        var choose = await GetAsync($"{Page}?handler=MoveBranchModal&id={_beto}", branch: "2");
        var confirm = await GetAsync($"{Page}?handler=MoveBranchModal&id={_beto}&target=1", branch: "2");

        file.Should().Contain("Cambiar sucursal");
        choose.Should().Contain("target=1").And.NotContain("target=2").And.NotContain("handler=MoveBranch\"");
        confirm.Should().Contain("pasará de <strong>Sur</strong> a <strong>Norte</strong> con 1 membresía y 0 pagos.");

        var request = new HttpRequestMessage(HttpMethod.Post, $"{Page}?handler=MoveBranch")
        {
            Content = new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["memberId"] = _beto.ToString(), ["target"] = "1", ["__RequestVerificationToken"] = token
            })
        };
        request.Headers.Add("X-Branch", "2");
        var moved = await browser.SendAsync(request);

        moved.Headers.GetValues("HX-Redirect").Single().Should().Contain($"MemberId={_beto}").And.Contain("branch=1");
        moved.Headers.TryGetValues("Set-Cookie", out var cookies);
        (cookies ?? []).Should().NotContain(c => c.StartsWith("Acxess.Branch"), "the current branch does not change");
        (await GetAsync($"{Page}?handler=MemberDetail&id={_beto}", branch: "1"))
            .Should().Contain("Plan Sur").And.Contain("Sucursal: <span class=\"font-semibold\">Norte</span>");
        (await GetAsync($"/Membership/AddRenewMember?mode=renew&MemberId={_beto}"))
            .Should().Contain("Plan Norte").And.NotContain("Plan Sur");
    }

    [Fact]
    public async Task With_One_Branch_The_File_Does_Not_Offer_To_Move()
    {
        var file = await SignedIn.Browser(factory, """[{"id":2,"name":"Sur"}]""")
            .GetStringAsync($"{Page}?handler=MemberDetail&id={_beto}&branch=2");

        file.Should().Contain("Beto").And.NotContain("Cambiar sucursal");
    }

    private async Task<string> GetAsync(string url, string? branch = null)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, url);
        if (branch is not null) request.Headers.Add("X-Branch", branch);
        return WebUtility.HtmlDecode(await (await SignedIn.Browser(factory).SendAsync(request)).Content.ReadAsStringAsync());
    }
}
