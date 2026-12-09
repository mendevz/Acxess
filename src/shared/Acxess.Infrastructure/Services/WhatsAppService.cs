using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.RegularExpressions;
using Acxess.Shared.Abstractions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace Acxess.Infrastructure.Services;

/// <summary>
/// Envía el aviso diario por la WhatsApp Cloud API de Meta, con la plantilla aprobada
/// en infrastructure/whatsapp/templates/alerta_vencimientos_cuenta.json.
/// </summary>
public class WhatsAppService(
    HttpClient httpClient,
    IConfiguration configuration,
    ILogger<WhatsAppService> logger) : ISendRemindersService
{
    public const string TemplateName = "alerta_vencimientos_cuenta";
    public const string TemplateLanguage = "es_MX";
    public const int MaxNamesListed = 10;

    public async Task<bool> SendExpirationReportAsync(ExpirationReport report, CancellationToken cancellationToken = default)
    {
        var accessToken = configuration["WhatsApp:AccessToken"];
        var phoneNumberId = configuration["WhatsApp:PhoneNumberId"];
        var apiVersion = configuration["WhatsApp:ApiVersion"];

        if (string.IsNullOrWhiteSpace(accessToken) || string.IsNullOrWhiteSpace(phoneNumberId) || string.IsNullOrWhiteSpace(apiVersion))
        {
            logger.LogError("WhatsApp is not configured (AccessToken, PhoneNumberId or ApiVersion missing)");
            return false;
        }

        using var request = new HttpRequestMessage(HttpMethod.Post, $"https://graph.facebook.com/{apiVersion}/{phoneNumberId}/messages")
        {
            Content = JsonContent.Create(BuildPayload(report))
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);

        try
        {
            using var response = await httpClient.SendAsync(request, cancellationToken);
            var body = await response.Content.ReadAsStringAsync(cancellationToken);

            if (!response.IsSuccessStatusCode)
            {
                // El cuerpo es el JSON de error de Meta (code, message, fbtrace_id); no incluye el token.
                logger.LogError("WhatsApp send failed | StatusCode: {StatusCode}, Response: {Response}", (int)response.StatusCode, body);
                return false;
            }

            // "Aceptado" por Meta, no "entregado": la entrega solo se sabe por webhook.
            logger.LogInformation("WhatsApp report accepted by Meta | Response: {Response}", body);
            return true;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            logger.LogError(ex, "Exception while sending WhatsApp report");
            return false;
        }
    }

    public static object BuildPayload(ExpirationReport report) => new
    {
        messaging_product = "whatsapp",
        to = DigitsOnly(report.AdminPhone),
        type = "template",
        template = new
        {
            name = TemplateName,
            language = new { code = TemplateLanguage },
            components = new[]
            {
                new
                {
                    type = "body",
                    parameters = new[]
                    {
                        TextParameter(report.AdminName),
                        TextParameter(report.TenantName),
                        TextParameter(report.MemberNames.Count.ToString()),
                        TextParameter(FormatMemberNames(report.MemberNames))
                    }
                }
            }
        }
    };

    /// <summary>"Ana López, Juan Pérez y 3 más": la plantilla no admite saltos de línea ni listas largas.</summary>
    public static string FormatMemberNames(IReadOnlyList<string> names)
    {
        var clean = names.Select(CleanParameter).Where(n => n.Length > 0).ToList();
        if (clean.Count <= MaxNamesListed) return string.Join(", ", clean);

        return $"{string.Join(", ", clean.Take(MaxNamesListed))} y {clean.Count - MaxNamesListed} más";
    }

    /// <summary>Meta rechaza parámetros con saltos de línea, tabs o más de 4 espacios seguidos, y vacíos.</summary>
    public static string CleanParameter(string? value) => Regex.Replace(value ?? string.Empty, @"\s+", " ").Trim();

    private static object TextParameter(string value)
    {
        var clean = CleanParameter(value);
        return new { type = "text", text = clean.Length > 0 ? clean : "-" };
    }

    private static string DigitsOnly(string phone) => new(phone.Where(char.IsDigit).ToArray());
}
