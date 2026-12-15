using System.Globalization;
using System.Net;
using System.Security.Claims;
using System.Text.Encodings.Web;
using Acxess.Catalog.Application.Features.AddOns.Queries;
using Acxess.Catalog.Domain.Entities;
using Acxess.Catalog.Infrastructure.Persistence;
using Acxess.Infrastructure.Services;
using Acxess.IntegrationTests.Setup;
using Acxess.Membership.Application.Features.Members.Commands;
using Acxess.Membership.Application.Features.Members.DTOs;
using Acxess.Membership.Application.Features.Members.Queries;
using Acxess.Membership.Application.Features.Subscriptions.Queries;
using Acxess.Membership.Domain.Entities;
using Acxess.Membership.Domain.Errors;
using Acxess.Membership.Infrastructure.Persistence;
using Acxess.Shared.Abstractions;
using Acxess.Shared.Enums;
using Acxess.Shared.ResultManager;
using Acxess.Web.Pages.Membership.AddRenewMember;
using FluentAssertions;
using MediatR;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Moq;
using StackExchange.Redis;

namespace Acxess.IntegrationTests.Web;

// Spec 002, R3 to R5: the counter works in the branch of the member, or in the one chosen for a new member.
[Collection("IntegrationTests")]
public class CounterPageTests(CustomWebApplicationFactory factory) : IAsyncLifetime
{
    private const string Page = "/Membership/AddRenewMember";
    private int _inA;
    private int _inB;
    private const string TwoBranches = """[{"id":1,"name":"Norte"},{"id":2,"name":"Sur"}]""";

    public async Task InitializeAsync()
    {
        await factory.ResetDatabaseAsync();
        using var scope = factory.Services.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<MembershipModuleContext>();
        var inA = Member.Create(1, "Ana", "López", 1, DateTime.UtcNow);
        var inB = Member.Create(2, "Beto", "López", 1, DateTime.UtcNow);
        context.Members.AddRange(inA, inB);
        await context.SaveChangesAsync();
        (_inA, _inB) = (inA.IdMember, inB.IdMember);
    }

    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task Results_Show_Their_Branch_And_Open_In_It()
    {
        var html = WebUtility.HtmlDecode(await Browser().GetStringAsync($"{Page}?handler=Member&SearchMember=lopez"));

        html.Should().Contain("· Norte").And.Contain("· Sur");
        html.Should().Contain($"MemberId={_inB}&branch=2");
        html.Should().Contain($"selectMember({{\"Id\":{_inA},").And.NotContain($"selectMember({{\"Id\":{_inB},");
        html.Split("x-on:click.prevent").Should().HaveCount(2, "on the other branch it would block the link");
    }

    [Theory]
    [InlineData(15, false)]
    [InlineData(16, true)]
    public async Task The_List_Says_When_There_Are_More_Results(int matches, bool hint)
    {
        using var scope = factory.Services.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<MembershipModuleContext>();
        context.Members.AddRange(Enumerable.Range(1, matches).Select(i => Member.Create(1, $"Socio{i}", "Ruiz", 1, DateTime.UtcNow)));
        await context.SaveChangesAsync();

        var html = WebUtility.HtmlDecode(await Browser().GetStringAsync($"{Page}?handler=Member&SearchMember=ruiz"));

        html.Split("<a ").Should().HaveCount(15 + 1);
        html.Contains("Hay más resultados").Should().Be(hint);
    }

    [Fact]
    public async Task A_Link_To_A_Member_Of_Another_Branch_Goes_To_That_Branch()
    {
        var response = await Browser().GetAsync($"{Page}?MemberId={_inB}");

        response.StatusCode.Should().Be(HttpStatusCode.Redirect);
        response.Headers.Location!.ToString().Should().Contain($"MemberId={_inB}").And.Contain("branch=2");
    }

    [Fact]
    public async Task The_Page_Sends_Its_Branch_In_Every_Request()
    {
        var html = WebUtility.HtmlDecode(await Browser().GetStringAsync($"{Page}?mode=renew&MemberId={_inB}&branch=2"));

        html.Should().Contain("hx-headers='{\"X-Branch\": \"2\"}'").And.Contain("\"FirstName\":\"Beto\"");
        // Choosing another branch in the menu must not come back to this member.
        html.Should().Contain($"name=\"returnUrl\" value=\"{Page}\"");
    }

    [Fact]
    public async Task A_New_Member_Can_Be_Registered_In_Any_Branch_Of_The_User()
    {
        var html = WebUtility.HtmlDecode(await Browser().GetStringAsync(Page));

        html.Should().Contain("id=\"branch-select\"");
        html.Should().Contain("<option value=\"1\" selected=\"selected\">Norte</option>").And.Contain("<option value=\"2\">Sur</option>");
    }

    [Fact]
    public async Task With_One_Branch_There_Is_Nothing_To_Choose()
    {
        var html = await Browser("""[{"id":1,"name":"Norte"}]""").GetStringAsync(Page);

        html.Should().Contain("first-name-input").And.NotContain("branch-select");
    }

    [Fact]
    public async Task Choosing_A_Branch_Brings_Its_Plans_And_Never_The_Ones_Of_Another()
    {
        using var scope = factory.Services.CreateScope();
        var catalog = scope.ServiceProvider.GetRequiredService<CatalogModuleContext>();
        catalog.SellingPlans.AddRange(Plan(1, "Plan Norte"), Plan(2, "Plan Sur"), Plan(3, "Plan ajeno"));
        await catalog.SaveChangesAsync();

        var html = WebUtility.HtmlDecode(await (await CatalogOfAsync(2)).Content.ReadAsStringAsync());

        html.Should().Contain("Plan Sur").And.Contain("applyBranch(\"2\"").And.NotContain("Plan Norte").And.NotContain("Plan ajeno");
        (await CatalogOfAsync(3)).StatusCode.Should().Be(HttpStatusCode.BadRequest);

        static SellingPlan Plan(int branch, string name)
            => SellingPlan.Create(branch, name, 1, 1, DurationSubscriptionUnit.Months, 450m, 1, DateTime.UtcNow);
    }

    [Theory]
    [InlineData(true, "Acxess.Branch=2")]
    [InlineData(false, "")]
    public async Task Only_A_Successful_Sale_Changes_The_Current_Branch(bool success, string cookie)
    {
        var mediator = new Mock<IMediator>();
        mediator.Setup(m => m.Send(It.IsAny<RenewMemberCommand>(), It.IsAny<CancellationToken>())).ReturnsAsync(success
            ? new UpdatedSubMemberResponse("ok", _inB)
            : Result<UpdatedSubMemberResponse>.Failure("Test", "failed"));
        var page = Counter(mediator.Object, ProcessOrderRequest.RENEW_MEMBER);

        await page.OnPostProcessOrderAsync();

        page.Response.Headers.SetCookie.ToString().Should().StartWith(cookie);
        if (!success) page.Response.Headers.SetCookie.Should().BeEmpty();
    }

    [Fact]
    public async Task If_The_Branch_Cannot_Be_Loaded_The_Answer_Is_An_Error()
    {
        var mediator = new Mock<IMediator>();
        mediator.Setup(m => m.Send(It.IsAny<GetAddOnInscriptionQuery>(), It.IsAny<CancellationToken>())).ThrowsAsync(new TimeoutException());
        var page = new IndexModel(mediator.Object, Mock.Of<ICurrentTenant>(t => t.Id == 2 && t.IsAvailable));

        var result = await page.OnGetBranchCatalogAsync();

        result.Should().BeOfType<StatusCodeResult>().Which.StatusCode.Should().Be(500);
    }

    [Fact]
    public async Task After_A_Sale_The_Page_Shows_What_Was_Saved()
    {
        using var scope = factory.Services.CreateScope();
        var catalog = scope.ServiceProvider.GetRequiredService<CatalogModuleContext>();
        var plan = SellingPlan.Create(2, "Plan Sur", 1, 1, DurationSubscriptionUnit.Months, 350m, 1, DateTime.UtcNow);
        catalog.SellingPlans.Add(plan);
        await catalog.SaveChangesAsync();
        // Beto already has a month: the confirmation must show the new one.
        var membership = scope.ServiceProvider.GetRequiredService<MembershipModuleContext>();
        var beto = await membership.Members.IgnoreQueryFilters().SingleAsync(m => m.IdMember == _inB);
        beto.Subscribe(99, "Plan viejo", 1m, 1, 1, DurationSubscriptionUnit.Months, [], [], DateTime.UtcNow);
        await membership.SaveChangesAsync();

        var renewed = await SellInSurAsync(new()
        {
            ["OrderRequest.Mode"] = "renew", ["OrderRequest.MemberData.Id"] = _inB.ToString(), ["OrderRequest.PlanId"] = plan.IdSellingPlan.ToString()
        });
        var registered = await SellInSurAsync(new()
        {
            ["OrderRequest.Mode"] = "new", ["OrderRequest.MemberData.FirstName"] = "Carla", ["OrderRequest.MemberData.LastName"] = "Ruiz",
            ["OrderRequest.RequireInscription"] = "false", ["OrderRequest.PlanId"] = plan.IdSellingPlan.ToString()
        });

        renewed.Should().Contain("Beto López").And.Contain($"Plan Sur · Vence el {EndsIn(2)}").And.Contain("Sucursal: Sur");
        registered.Should().Contain("Carla Ruiz").And.Contain($"Plan Sur · Vence el {EndsIn(1)}").And.Contain("Sucursal: Sur");

        static string EndsIn(int months) => TimeZoneInfo
            .ConvertTimeBySystemTimeZoneId(DateTime.UtcNow.AddMonths(1).AddMonths(months - 1), "UTC", "America/Mexico_City")
            .ToString("dd MMM yyyy", new CultureInfo("es-MX"));
    }

    [Fact]
    public async Task A_Saved_Sale_Never_Looks_Like_An_Error()
    {
        var mediator = new Mock<IMediator>();
        mediator.Setup(m => m.Send(It.IsAny<RenewMemberCommand>(), It.IsAny<CancellationToken>())).ReturnsAsync(new UpdatedSubMemberResponse("ok", _inB));
        mediator.Setup(m => m.Send(It.IsAny<GetSaleConfirmationQuery>(), It.IsAny<CancellationToken>())).ThrowsAsync(new TimeoutException());
        var page = Counter(mediator.Object, ProcessOrderRequest.RENEW_MEMBER);

        var result = await page.OnPostProcessOrderAsync();

        result.Should().BeOfType<PartialViewResult>().Which.ViewData["SuccessMessage"].Should().Be("ok");
        page.Sale.Should().BeNull();
    }

    [Fact]
    public async Task A_Possible_Duplicate_Shows_Who_It_Is()
    {
        var existing = new List<SameNameMemberDto> { new(7, "Jose Perez", null, null, 1) };
        var mediator = new Mock<IMediator>();
        mediator.Setup(m => m.Send(It.IsAny<NewMemberCommand>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<UpdatedSubMemberResponse>.Failure(MemberError.PossibleDuplicate));
        mediator.Setup(m => m.Send(It.IsAny<GetMembersWithSameNameQuery>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<List<SameNameMemberDto>>.Success(existing));

        var result = await Counter(mediator.Object, ProcessOrderRequest.NEW_MEMBER).OnPostProcessOrderAsync();

        var partial = result.Should().BeOfType<PartialViewResult>().Subject;
        partial.ViewName.Should().Be("_DuplicateWarning");
        partial.Model.Should().Be(existing);
    }

    private static IndexModel Counter(IMediator mediator, string mode) => new(mediator, Mock.Of<ICurrentTenant>(t => t.Id == 2))
    {
        PageContext = new PageContext
        {
            HttpContext = new DefaultHttpContext { User = User() },
            ViewData = new ViewDataDictionary(new EmptyModelMetadataProvider(), new ModelStateDictionary())
        },
        Url = Mock.Of<IUrlHelper>(u => u.ActionContext == new ActionContext { RouteData = new() }),
        MetadataProvider = new EmptyModelMetadataProvider(),
        OrderRequest = new ProcessOrderRequest { Mode = mode }
    };

    private async Task<HttpResponseMessage> CatalogOfAsync(int branch)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, $"{Page}?handler=BranchCatalog");
        request.Headers.Add("X-Branch", branch.ToString());
        return await Browser().SendAsync(request);
    }

    // The whole request, like the browser: page, antiforgery token and form.
    private async Task<string> SellInSurAsync(Dictionary<string, string> order)
    {
        var browser = Browser();
        var token = (await browser.GetStringAsync(Page)).Split("name=\"__RequestVerificationToken\" type=\"hidden\" value=\"")[1].Split('"')[0];
        order["__RequestVerificationToken"] = token;
        order["OrderRequest.IdempotencyToken"] = Guid.NewGuid().ToString();
        order["OrderRequest.AmountPaid"] = "350";
        var request = new HttpRequestMessage(HttpMethod.Post, $"{Page}?handler=ProcessOrder") { Content = new FormUrlEncodedContent(order) };
        request.Headers.Add("X-Branch", "2");
        return WebUtility.HtmlDecode(await (await browser.SendAsync(request)).Content.ReadAsStringAsync());
    }

    private static ClaimsPrincipal User(string branches = TwoBranches) => new(new ClaimsIdentity(
    [
        new Claim("UserNumber", "1"),
        new Claim("IdTenant", "1"),
        new Claim("AvailableTenants", branches)
    ], "Test"));

    // A signed-in owner, and the real CurrentTenantService.
    private HttpClient Browser(string branches = TwoBranches)
    {
        var client = Site().CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false, BaseAddress = new Uri("https://localhost") });
        client.DefaultRequestHeaders.Add(BranchesHeader, branches);
        return client;
    }

    private const string BranchesHeader = "Test-Branches";

    private WebApplicationFactory<Program> Site() => factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
    {
        services.AddSingleton<IDataProtectionProvider, EphemeralDataProtectionProvider>(); // the real keys are in Redis
        var redis = new Mock<IDatabase>();
        redis.SetReturnsDefault(Task.FromResult(true)); // the idempotency key is always free
        services.AddSingleton(Mock.Of<IConnectionMultiplexer>(r => r.GetDatabase(It.IsAny<int>(), It.IsAny<object>()) == redis.Object));
        services.RemoveAll<ICurrentTenant>();
        services.AddScoped<ICurrentTenant, CurrentTenantService>();
        services.AddAuthentication(options => options.DefaultScheme = options.DefaultAuthenticateScheme = options.DefaultChallengeScheme = "Test")
            .AddScheme<AuthenticationSchemeOptions, SignedInOwner>("Test", null);
    }));

    private class SignedInOwner(IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder)
        : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
    {
        protected override Task<AuthenticateResult> HandleAuthenticateAsync()
            => Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(User(Request.Headers[BranchesHeader].ToString()), "Test")));
    }
}
