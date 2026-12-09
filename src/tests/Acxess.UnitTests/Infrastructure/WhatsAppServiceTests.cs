using System.Net;
using System.Text.Json;
using Acxess.Infrastructure.Services;
using Acxess.Shared.Abstractions;
using FluentAssertions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;

namespace Acxess.UnitTests.Infrastructure;

public class WhatsAppServiceTests
{
    private static readonly ExpirationReport Report =
        new("+52 221 000 0000", "Mauro Mendez", "Box Demo", ["Ana López", "Juan Pérez", "Luis Gómez"]);

    [Fact]
    public void FormatMemberNames_JoinsWithCommas()
    {
        WhatsAppService.FormatMemberNames(["Ana López", "Juan Pérez"]).Should().Be("Ana López, Juan Pérez");
    }

    [Fact]
    public void FormatMemberNames_CutsLongListsWithRemainingCount()
    {
        var names = Enumerable.Range(1, 12).Select(i => $"Socio {i}").ToList();

        var result = WhatsAppService.FormatMemberNames(names);

        result.Should().StartWith("Socio 1, Socio 2,").And.EndWith("Socio 10 y 2 más");
    }

    [Fact]
    public void FormatMemberNames_CleansWhitespaceAndSkipsEmptyNames()
    {
        WhatsAppService.FormatMemberNames(["Ana\n López ", "   ", "Juan\tPérez"]).Should().Be("Ana López, Juan Pérez");
    }

    [Fact]
    public void BuildPayload_UsesTemplateDigitsOnlyPhoneAndParametersInOrder()
    {
        var json = JsonSerializer.SerializeToElement(WhatsAppService.BuildPayload(Report));

        json.GetProperty("to").GetString().Should().Be("522210000000");
        var template = json.GetProperty("template");
        template.GetProperty("name").GetString().Should().Be("alerta_vencimientos_cuenta");
        template.GetProperty("language").GetProperty("code").GetString().Should().Be("es_MX");

        var parameters = template.GetProperty("components")[0].GetProperty("parameters")
            .EnumerateArray().Select(p => p.GetProperty("text").GetString()).ToList();
        parameters.Should().Equal("Mauro Mendez", "Box Demo", "3", "Ana López, Juan Pérez, Luis Gómez");
    }

    [Fact]
    public void BuildPayload_ReplacesEmptyParameterWithDash()
    {
        var json = JsonSerializer.SerializeToElement(WhatsAppService.BuildPayload(Report with { AdminName = "  " }));

        json.GetProperty("template").GetProperty("components")[0].GetProperty("parameters")[0]
            .GetProperty("text").GetString().Should().Be("-");
    }

    [Fact]
    public async Task Send_ReturnsTrueAndCallsGraphApi_WhenMetaAccepts()
    {
        var handler = new StubHandler(HttpStatusCode.OK, """{"messages":[{"id":"wamid.1"}]}""");

        var sent = await CreateService(handler).SendExpirationReportAsync(Report);

        sent.Should().BeTrue();
        handler.Request!.RequestUri!.ToString().Should().Be("https://graph.facebook.com/v25.0/123456/messages");
        handler.Request.Headers.Authorization!.ToString().Should().Be("Bearer test-token");
    }

    [Fact]
    public async Task Send_ReturnsFalse_WhenMetaRejects()
    {
        var handler = new StubHandler(HttpStatusCode.BadRequest, """{"error":{"code":131030}}""");

        (await CreateService(handler).SendExpirationReportAsync(Report)).Should().BeFalse();
    }

    [Fact]
    public async Task Send_ReturnsFalseWithoutCallingMeta_WhenNotConfigured()
    {
        var handler = new StubHandler(HttpStatusCode.OK, "{}");

        var sent = await CreateService(handler, accessToken: "").SendExpirationReportAsync(Report);

        sent.Should().BeFalse();
        handler.Request.Should().BeNull();
    }

    private static WhatsAppService CreateService(StubHandler handler, string accessToken = "test-token")
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["WhatsApp:ApiVersion"] = "v25.0",
            ["WhatsApp:PhoneNumberId"] = "123456",
            ["WhatsApp:AccessToken"] = accessToken
        }).Build();

        return new WhatsAppService(new HttpClient(handler), configuration, NullLogger<WhatsAppService>.Instance);
    }

    private sealed class StubHandler(HttpStatusCode status, string body) : HttpMessageHandler
    {
        public HttpRequestMessage? Request { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Request = request;
            return Task.FromResult(new HttpResponseMessage(status) { Content = new StringContent(body) });
        }
    }
}
