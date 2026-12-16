using System.Net;
using System.Text.RegularExpressions;
using Acxess.Catalog.Domain.Constants;
using Acxess.Catalog.Domain.Entities;
using Acxess.Catalog.Infrastructure.Persistence;
using Acxess.IntegrationTests.Setup;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Acxess.IntegrationTests.Web;

// Opening a catalog record and saving it as it is must not change it: the form has to send back everything it keeps.
[Collection("IntegrationTests")]
public class CatalogPageTests(CustomWebApplicationFactory factory) : IAsyncLifetime
{
    public Task InitializeAsync() => factory.ResetDatabaseAsync();

    public Task DisposeAsync() => Task.CompletedTask;

    [Theory]
    [InlineData("TOALLA", false, true)]
    [InlineData(AddOnDefaults.Visit.Key, true, true)]
    [InlineData("OCULTO", false, false)]
    public async Task Saving_An_AddOn_Keeps_Where_The_Counter_Shows_It(string key, bool isVisit, bool shown)
    {
        using var scope = factory.Services.CreateScope();
        var catalog = scope.ServiceProvider.GetRequiredService<CatalogModuleContext>();
        var addOn = AddOn.Create(1, key, "Complemento", 50m, shown, isVisit);
        catalog.AddOns.Add(addOn);
        await catalog.SaveChangesAsync();

        await SaveAsOpenedAsync("/Catalog/AddOns", addOn.IdAddOn, "addOnForm");

        var saved = await catalog.AddOns.AsNoTracking().IgnoreQueryFilters().SingleAsync(a => a.IdAddOn == addOn.IdAddOn);
        (saved.ShowInCheckout, saved.IsVisit, saved.Price).Should().Be((shown, isVisit, 50m));
    }

    [Fact]
    public async Task Saving_An_Access_Tier_Changes_It_Instead_Of_Adding_Another()
    {
        using var scope = factory.Services.CreateScope();
        var catalog = scope.ServiceProvider.GetRequiredService<CatalogModuleContext>();
        var tier = AccessTier.Create(1, "Sala de pesas", "Planta baja");
        catalog.AccessTiers.Add(tier);
        await catalog.SaveChangesAsync();

        await SaveAsOpenedAsync("/Catalog/AccessTiers", tier.IdAccessTier, "accessTierForm", ("Name", "Zona de pesas"));

        var saved = await catalog.AccessTiers.AsNoTracking().IgnoreQueryFilters().ToListAsync();
        saved.Should().ContainSingle().Which.Name.Should().Be("Zona de pesas");
    }

    // Sends what the browser would send: the fields of the form as the server rendered them, plus the edits.
    private async Task SaveAsOpenedAsync(string page, int id, string formId, params (string Name, string Value)[] edits)
    {
        var browser = SignedIn.Browser(factory);
        var html = await browser.GetStringAsync($"{page}?handler=Form&id={id}");
        var form = html.Split($"id=\"{formId}\"")[1].Split("</form>")[0];

        var fields = Regex.Matches(form, "<input[^>]*>").Select(m => m.Value)
            .Where(input => !input.Contains("type=\"checkbox\"") || input.Contains("checked=\"checked\""))
            .Select(input => new KeyValuePair<string, string>(Attribute(input, "name"), Attribute(input, "value")))
            .Concat(Regex.Matches(form, "<textarea[^>]*>([^<]*)</textarea>")
                .Select(m => new KeyValuePair<string, string>(Attribute(m.Value, "name"), WebUtility.HtmlDecode(m.Groups[1].Value.Trim()))))
            .Select(field => edits.FirstOrDefault(e => e.Name == field.Key) is { Name: not null } edit
                ? new KeyValuePair<string, string>(field.Key, edit.Value)
                : field)
            .ToList();

        var response = await browser.PostAsync($"{page}?handler=Save", new FormUrlEncodedContent(fields));
        response.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    private static string Attribute(string tag, string name) =>
        WebUtility.HtmlDecode(Regex.Match(tag, $"\\b{name}=\"([^\"]*)\"").Groups[1].Value);
}
