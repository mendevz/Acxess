using Acxess.Shared.Abstractions;
using Acxess.Web.Pages.Shared;
using FluentAssertions;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Moq;

namespace Acxess.IntegrationTests.Web;

// Spec 002, R2.
public class ChangeTenantTests
{
    [Fact]
    public void Choosing_An_Own_Branch_Remembers_It_For_A_Year()
    {
        var page = Page();

        page.OnPost(4, "/").Should().BeOfType<LocalRedirectResult>();

        page.Response.Headers.SetCookie.ToString()
            .Should().Contain("Acxess.Branch=4").And.Contain("max-age=31536000").And.Contain("httponly");
    }

    [Fact]
    public void Choosing_A_Foreign_Branch_Is_Forbidden()
    {
        var page = Page();

        page.OnPost(99, "/").Should().BeOfType<ForbidResult>();

        page.Response.Headers.SetCookie.Should().BeEmpty();
    }

    private static ChangeTenantModel Page()
    {
        var tenant = Mock.Of<ICurrentTenant>(t => t.Branches == new TenantBranch[] { new(3, "Sucursal A"), new(4, "Sucursal B") });
        return new ChangeTenantModel(tenant) { PageContext = new PageContext { HttpContext = new DefaultHttpContext() } };
    }
}
