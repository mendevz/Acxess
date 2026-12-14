using Acxess.Shared.ResultManager;

namespace Acxess.Membership.Domain.Errors;

public static class MemberError
{
    public static readonly Error NotFound = Error.Conflict(
        "Membership.Member.NotFound", 
        "Member not found.");

    public static readonly Error BeneficiaryNotFound = Error.Conflict(
        "Membership.Member.BeneficiaryNotFound",
        "Uno de los acompañantes no existe en esta sucursal.");
}