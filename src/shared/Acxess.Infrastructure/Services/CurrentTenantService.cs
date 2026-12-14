using System.Text.Json;
using Acxess.Shared.Abstractions;
using Microsoft.AspNetCore.Http;

namespace Acxess.Infrastructure.Services;

// ADR 0009: the only place that decides which tenant a request works in.
public class CurrentTenantService(IHttpContextAccessor httpContextAccessor) : ICurrentTenant
{
    public const string BranchHeader = "X-Branch";
    public const string BranchQuery = "branch";
    public const string BranchCookie = "Acxess.Branch";

    public int? Id
    {
        get
        {
            var context = httpContextAccessor.HttpContext;
            if (context is null) return null;

            // A branch named by the request is an order: if it is not the user's, there is no tenant.
            // Falling back to another branch would save data in the wrong place.
            if (context.Request.Headers.TryGetValue(BranchHeader, out var header)) return OwnBranch(header);
            if (context.Request.Query.TryGetValue(BranchQuery, out var query)) return OwnBranch(query);

            // The remembered branch is only a preference: if it is not the user's, it is ignored.
            return OwnBranch(context.Request.Cookies[BranchCookie]) ?? DefaultBranch(context);
        }
    }

    public bool IsAvailable => Id.HasValue;

    public IReadOnlyList<TenantBranch> Branches
    {
        get
        {
            var claim = httpContextAccessor.HttpContext?.User.FindFirst("AvailableTenants")?.Value;
            return claim is null ? [] : JsonSerializer.Deserialize<List<TenantBranch>>(claim, JsonSerializerOptions.Web) ?? [];
        }
    }

    // Survives logout on purpose (spec 002, R2). It is not trusted: OwnBranch checks it on every request.
    public static void RememberBranch(HttpResponse response, int branchId)
        => response.Cookies.Append(BranchCookie, branchId.ToString(), new CookieOptions
        {
            MaxAge = TimeSpan.FromDays(365),
            HttpOnly = true,
            Secure = true,
            SameSite = SameSiteMode.Lax
        });

    private int? OwnBranch(string? value)
        => int.TryParse(value, out var id) && Branches.Any(b => b.Id == id) ? id : null;

    private static int? DefaultBranch(HttpContext context)
        => int.TryParse(context.User.FindFirst("IdTenant")?.Value, out var id) ? id : null;
}
