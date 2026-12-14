using System.Net;
using System.Security.Claims;
using System.Text.Encodings.Web;
using Acxess.Infrastructure.Services;
using Acxess.IntegrationTests.Setup;
using Acxess.Membership.Application.Features.Members.Commands;
using Acxess.Membership.Application.Features.Members.DTOs;
using Acxess.Membership.Domain.Entities;
using Acxess.Membership.Infrastructure.Persistence;
using Acxess.Shared.Abstractions;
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
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Moq;

namespace Acxess.IntegrationTests.Web;

// Spec 002, R3 and R4: the counter works in the branch of the member.
[Collection("IntegrationTests")]
public class RenewPageTests(CustomWebApplicationFactory factory) : IAsyncLifetime
{
    private const string Page = "/Membership/AddRenewMember";
    private int _inA;
    private int _inB;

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

    [Theory]
    [InlineData(true, "Acxess.Branch=2")]
    [InlineData(false, "")]
    public async Task Only_A_Successful_Sale_Changes_The_Current_Branch(bool success, string cookie)
    {
        var mediator = new Mock<IMediator>();
        mediator.Setup(m => m.Send(It.IsAny<RenewMemberCommand>(), It.IsAny<CancellationToken>())).ReturnsAsync(success
            ? new UpdatedSubMemberResponse("ok", _inB)
            : Result<UpdatedSubMemberResponse>.Failure("Test", "failed"));
        var page = new IndexModel(mediator.Object, Mock.Of<ICurrentTenant>(t => t.Id == 2))
        {
            PageContext = new PageContext
            {
                HttpContext = new DefaultHttpContext { User = User() },
                ViewData = new ViewDataDictionary(new EmptyModelMetadataProvider(), new ModelStateDictionary())
            },
            Url = Mock.Of<IUrlHelper>(u => u.ActionContext == new ActionContext { RouteData = new() }),
            MetadataProvider = new EmptyModelMetadataProvider(),
            OrderRequest = new ProcessOrderRequest { Mode = ProcessOrderRequest.RENEW_MEMBER }
        };

        await page.OnPostProcessOrderAsync();

        page.Response.Headers.SetCookie.ToString().Should().StartWith(cookie);
        if (!success) page.Response.Headers.SetCookie.Should().BeEmpty();
    }

    private static ClaimsPrincipal User() => new(new ClaimsIdentity(
    [
        new Claim("UserNumber", "1"),
        new Claim("IdTenant", "1"),
        new Claim("AvailableTenants", """[{"id":1,"name":"Norte"},{"id":2,"name":"Sur"}]""")
    ], "Test"));

    // A signed-in owner with two branches, and the real CurrentTenantService.
    private HttpClient Browser() => factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
    {
        services.AddSingleton<IDataProtectionProvider, EphemeralDataProtectionProvider>(); // the real keys are in Redis
        services.RemoveAll<ICurrentTenant>();
        services.AddScoped<ICurrentTenant, CurrentTenantService>();
        services.AddAuthentication(options => options.DefaultScheme = options.DefaultAuthenticateScheme = options.DefaultChallengeScheme = "Test")
            .AddScheme<AuthenticationSchemeOptions, SignedInOwner>("Test", null);
    })).CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false, BaseAddress = new Uri("https://localhost") });

    private class SignedInOwner(IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder)
        : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
    {
        protected override Task<AuthenticateResult> HandleAuthenticateAsync()
            => Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(User(), "Test")));
    }
}
