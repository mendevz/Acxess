using Acxess.Membership.Infrastructure.Extensions;
using Acxess.Membership.Infrastructure.Persistence;
using Acxess.Shared.Abstractions;
using Acxess.Shared.ResultManager;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace Acxess.Membership.Application.Features.Members.Queries;

// Who NewMemberHandler found when it answers MemberError.PossibleDuplicate (spec 002, R8).
public record GetMembersWithSameNameQuery(string FirstName, string LastName, List<int> ConfirmedDifferentFrom)
    : IRequest<Result<List<SameNameMemberDto>>>;

public record SameNameMemberDto(int IdMember, string FullName, string? Phone, string? PhotoUrl, int IdTenant);

public class GetMembersWithSameNameHandler(
    MembershipModuleContext context,
    ICurrentTenant currentTenant) : IRequestHandler<GetMembersWithSameNameQuery, Result<List<SameNameMemberDto>>>
{
    public async Task<Result<List<SameNameMemberDto>>> Handle(GetMembersWithSameNameQuery request, CancellationToken cancellationToken)
        => await context.Members.AsNoTracking()
            .InBranchesOf(currentTenant)
            .WhereSameName(request.FirstName, request.LastName, request.ConfirmedDifferentFrom)
            .OrderBy(m => m.IdMember)
            .Select(m => new SameNameMemberDto(m.IdMember, m.FirstName + " " + m.LastName, m.Phone, m.PhotoUrl, m.IdTenant))
            .ToListAsync(cancellationToken);
}
