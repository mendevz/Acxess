using Acxess.Shared.ResultManager;
using Destructurama.Attributed;
using MediatR;
using System.Text.Json.Serialization;
namespace Acxess.Identity.Application.Features.Tenants.Commands.RegisterTenant;

public record RegisterTenantCommand(
    string NameTenant,
    string UsernameAdmin,
    string FullNameAdmin,
    [property: JsonIgnore, LogMasked] string PasswordAdmin,
    string TimeZoneId,
    string? EmailAdmin
) : IRequest<Result>;
