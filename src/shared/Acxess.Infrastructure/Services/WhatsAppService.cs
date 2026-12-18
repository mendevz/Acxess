using System.Globalization;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.RegularExpressions;
using Acxess.Shared.Abstractions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace Acxess.Infrastructure.Services;

/// <summary>
/// Envía el aviso diario y el resumen semanal por la WhatsApp Cloud API de Meta, con las plantillas
/// de infrastructure/whatsapp/templates/ (alerta_vencimientos_cuenta y resumen_semanal_cuenta).
/// </summary>
public class WhatsAppService(
    HttpClient httpClient,
    IConfiguration configuration,
    ILogger<WhatsAppService> logger) : ISendRemindersService
{
    public const string TemplateName = "alerta_vencimientos_cuenta";
    public const string TemplateLanguage = "es_MX";
    public const int MaxNamesListed = 10;
    public const string WeeklyTemplateName = "resumen_semanal_cuenta";
    public const int MaxWeeklyNamesListed = 15;

    public Task<bool> SendExpirationReportAsync(ExpirationReport report, CancellationToken cancellationToken = default)
        => SendAsync(BuildPayload(report), cancellationToken);

    public Task<bool> SendWeeklySummaryAsync(WeeklySummary summary, CancellationToken cancellationToken = default)
        => SendAsync(BuildWeeklyPayload(summary), cancellationToken);

    private async Task<bool> SendAsync(object payload, CancellationToken cancellationToken)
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
            Content = JsonContent.Create(payload)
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

    public static object BuildPayload(ExpirationReport report) => BuildTemplate(
        report.AdminPhone,
        TemplateName,
        report.AdminName,
        report.TenantName,
        report.MemberNames.Count.ToString(),
        FormatMemberNames(report.MemberNames));

    public static object BuildWeeklyPayload(WeeklySummary summary) => BuildTemplate(
        summary.AdminPhone,
        WeeklyTemplateName,
        summary.AdminName,
        summary.TenantName,
        summary.Renewals.ToString(),
        summary.NewMembers.ToString(),
        FormatMoney(summary.Money),
        summary.ExpiredNames.Count == 0 ? "ninguno" : FormatMemberNames(summary.ExpiredNames, MaxWeeklyNamesListed));

    private static object BuildTemplate(string phone, string templateName, params string[] values) => new
    {
        messaging_product = "whatsapp",
        to = DigitsOnly(phone),
        type = "template",
        template = new
        {
            name = templateName,
            language = new { code = TemplateLanguage },
            components = new[]
            {
                new { type = "body", parameters = values.Select(TextParameter).ToArray() }
            }
        }
    };

    /// <summary>"$4,500"; con centavos solo si los hay: "$4,500.50".</summary>
    public static string FormatMoney(decimal amount)
        => "$" + amount.ToString(amount % 1 == 0 ? "N0" : "N2", CultureInfo.InvariantCulture);

    /// <summary>"Ana López, Juan Pérez y 3 más": la plantilla no admite saltos de línea ni listas largas.</summary>
    public static string FormatMemberNames(IReadOnlyList<string> names, int max = MaxNamesListed)
    {
        var clean = names.Select(CleanParameter).Where(n => n.Length > 0).ToList();
        if (clean.Count <= max) return string.Join(", ", clean);

        return $"{string.Join(", ", clean.Take(max))} y {clean.Count - max} más";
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
