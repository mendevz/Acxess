using Acxess.Infrastructure.Services;
using Acxess.Shared.Abstractions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace Acxess.Web.Pages.Shared;

[Authorize]
public class ChangeTenantModel(ICurrentTenant currentTenant) : PageModel
{
    public IActionResult OnPost(int newTenantId, string returnUrl)
    {
        if (currentTenant.Branches.All(b => b.Id != newTenantId)) return Forbid();

        CurrentTenantService.RememberBranch(Response, newTenantId);

        return LocalRedirect(string.IsNullOrEmpty(returnUrl) ? "/" : returnUrl);
    }
}
