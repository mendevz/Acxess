using System.Security.Claims;
using Acxess.Infrastructure.Services;
using Acxess.Shared.Abstractions;
using FluentAssertions;
using Microsoft.AspNetCore.Http;

namespace Acxess.UnitTests.Infrastructure;

// ADR 0009: this class decides which gym's data a request can touch.
public class CurrentTenantServiceTests
{
    private const int Default = 3;
    private const int Other = 4;

    [Fact]
    public void Without_A_Choice_It_Is_The_Default_Branch()
        => Resolve().Should().Be(Default);

    [Fact]
    public void The_Remembered_Branch_Wins_Over_The_Default()
        => Resolve(cookie: "4").Should().Be(Other);

    [Fact]
    public void The_Branch_Of_The_Request_Wins_Over_The_Remembered_One()
    {
        Resolve(header: "3", cookie: "4").Should().Be(Default);
        Resolve(query: "3", cookie: "4").Should().Be(Default);
    }

    [Fact]
    public void The_Header_Wins_Over_The_Link()
        => Resolve(header: "4", query: "3").Should().Be(Other);

    [Theory]
    [InlineData("99")]
    [InlineData("")]
    [InlineData("abc")]
    [InlineData("3,4")]
    [InlineData("-3")]
    public void A_Foreign_Or_Invalid_Branch_In_The_Request_Means_No_Tenant(string branch)
    {
        // Never the default or the remembered one: that would save data in the wrong branch.
        Resolve(header: branch, cookie: "4").Should().BeNull();
        Resolve(query: branch, cookie: "4").Should().BeNull();
        Resolve(header: branch, query: "3").Should().BeNull();
    }

    [Theory]
    [InlineData("99")]
    [InlineData("")]
    [InlineData("abc")]
    public void A_Foreign_Or_Invalid_Remembered_Branch_Is_Ignored(string branch)
        => Resolve(cookie: branch).Should().Be(Default);

    [Fact]
    public void A_User_Without_Branches_Has_No_Tenant()
    {
        Resolve(user: new ClaimsPrincipal()).Should().BeNull();
        Resolve(user: new ClaimsPrincipal(), header: "3", query: "3", cookie: "3").Should().BeNull();
    }

    [Fact]
    public void A_Background_Job_Has_No_Tenant()
    {
        var service = new CurrentTenantService(new HttpContextAccessor { HttpContext = null });

        service.Id.Should().BeNull();
        service.IsAvailable.Should().BeFalse();
        service.Branches.Should().BeEmpty();
    }

    [Fact]
    public void Branches_Are_The_Ones_Of_The_User()
        => Service(Owner()).Branches.Select(b => (b.Id, b.Name))
            .Should().Equal((Default, "Sucursal A"), (Other, "Sucursal B"));

    [Fact]
    public void The_Name_Is_The_One_Of_The_Current_Branch()
    {
        // One at a time: HttpContextAccessor keeps only the last HttpContext.
        ICurrentTenant tenant = Service(Owner(), cookie: "4");
        tenant.Name.Should().Be("Sucursal B");

        tenant = Service(Owner(), header: "99");
        tenant.Name.Should().BeNull();
    }

    private static int? Resolve(string? header = null, string? query = null, string? cookie = null, ClaimsPrincipal? user = null)
        => Service(user ?? Owner(), header, query, cookie).Id;

    private static CurrentTenantService Service(ClaimsPrincipal user, string? header = null, string? query = null, string? cookie = null)
    {
        var context = new DefaultHttpContext { User = user };
        if (header is not null) context.Request.Headers[CurrentTenantService.BranchHeader] = header;
        if (query is not null) context.Request.QueryString = QueryString.Create(CurrentTenantService.BranchQuery, query);
        if (cookie is not null) context.Request.Headers.Cookie = $"{CurrentTenantService.BranchCookie}={cookie}";
        return new CurrentTenantService(new HttpContextAccessor { HttpContext = context });
    }

    // Same claims as ApplicationUserClaimsPrincipalFactory.
    private static ClaimsPrincipal Owner() => new(new ClaimsIdentity(
    [
        new Claim("IdTenant", Default.ToString()),
        new Claim("AvailableTenants", """[{"id":3,"name":"Sucursal A"},{"id":4,"name":"Sucursal B"}]""")
    ], "test"));
}
