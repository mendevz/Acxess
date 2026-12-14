using Acxess.Membership.Domain.Errors;
using Acxess.Membership.Infrastructure.Persistence;
using Acxess.Shared.Abstractions;
using Acxess.Shared.ResultManager;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace Acxess.Membership.Application.Features.Subscriptions.Queries;

// What was saved in the last sale of a member, to confirm it on the screen (spec 002, R10).
public record GetSaleConfirmationQuery(int IdMember) : IRequest<Result<SaleConfirmationDto>>;

public record SaleConfirmationDto(string FullName, string? PhotoUrl, string PlanName, DateTime EndDate, int IdTenant);

public class GetSaleConfirmationHandler(
    MembershipModuleContext context,
    ITimeService timeService) : IRequestHandler<GetSaleConfirmationQuery, Result<SaleConfirmationDto>>
{
    public async Task<Result<SaleConfirmationDto>> Handle(GetSaleConfirmationQuery request, CancellationToken cancellationToken)
    {
        // The last one sold, not the current one: a member can renew before the end date.
        var sale = await context.Subscriptions.AsNoTracking()
            .Where(s => s.IdMemberOwner == request.IdMember)
            .OrderByDescending(s => s.IdSubscription)
            .Select(s => new SaleConfirmationDto(
                s.OwnerMember.FirstName + " " + s.OwnerMember.LastName, s.OwnerMember.PhotoUrl, s.SellingPlanName, s.EndDate, s.IdTenant))
            .FirstOrDefaultAsync(cancellationToken);

        if (sale is null) return Result<SaleConfirmationDto>.Failure(MemberError.NotFound);

        return sale with { EndDate = await timeService.ConvertUtcToLocalAsync(sale.EndDate, sale.IdTenant, cancellationToken) };
    }
}
