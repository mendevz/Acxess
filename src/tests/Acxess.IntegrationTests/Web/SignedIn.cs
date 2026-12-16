using System.Runtime.CompilerServices;
using System.Security.Claims;
using System.Text.Encodings.Web;
using Acxess.Infrastructure.Services;
using Acxess.IntegrationTests.Setup;
using Acxess.Shared.Abstractions;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Moq;
using StackExchange.Redis;

namespace Acxess.IntegrationTests.Web;

// A signed-in owner of branches 1 and 2, and the real CurrentTenantService.
public static class SignedIn
{
    public const string TwoBranches = """[{"id":1,"name":"Norte"},{"id":2,"name":"Sur"}]""";

    public static ClaimsPrincipal User(string branches) => new(new ClaimsIdentity(
    [
        new Claim("UserNumber", "1"),
        new Claim("IdTenant", "1"),
        new Claim("AvailableTenants", branches)
    ], "Test"));

    public static HttpClient Browser(CustomWebApplicationFactory factory, string branches = TwoBranches)
    {
        var client = Site(factory).CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false, BaseAddress = new Uri("https://localhost") });
        client.DefaultRequestHeaders.Add(BranchesHeader, branches);
        return client;
    }

    private const string BranchesHeader = "Test-Branches";

    // One site for all the requests: each new one watches the config files, and the system allows 128 watchers.
    private static readonly ConditionalWeakTable<CustomWebApplicationFactory, WebApplicationFactory<Program>> Sites = [];

    private static WebApplicationFactory<Program> Site(CustomWebApplicationFactory factory) => Sites.GetValue(factory, Build);

    private static WebApplicationFactory<Program> Build(CustomWebApplicationFactory factory) => factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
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
