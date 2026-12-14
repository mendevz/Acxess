using Acxess.Membership.Application.Features.Members.DTOs;
using Acxess.Membership.Domain.Entities;
using Acxess.Membership.Domain.Errors;
using Acxess.Membership.Infrastructure.Extensions;
using Acxess.Membership.Infrastructure.Persistence;
using Acxess.Shared.Abstractions;
using Acxess.Shared.IntegrationEvents.Membership;
using Acxess.Shared.IntegrationServices;
using Acxess.Shared.ResultManager;
using Destructurama.Attributed;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using System.Text.Json.Serialization;

namespace Acxess.Membership.Application.Features.Members.Commands;

public record RenewMemberCommand
(
    int IdMember,
    int SellingPlanId,
    List<int> AddOnIds,
    int PaymentMethodId,
    decimal AmountPaid,
    List<NewMemberDto> Beneficiaries,
    int CreatedUserId,
    Guid IdempotencyToken,
    [property: JsonIgnore, LogMasked] string? PhotoBase64 = null
) : IRequest<Result<UpdatedSubMemberResponse>>, IIdempotentCommand, ITenantRequest
{
    public int IdTenant { get; set; }
}

public class RenewMemberHandler(
    MembershipModuleContext context,
    ICatalogIntegrationService catalogService,
    IMediator mediator,
    IImageStorageService imageStorage,
    ITimeService timeService,
    ILogger<RenewMemberHandler> logger) : IRequestHandler<RenewMemberCommand, Result<UpdatedSubMemberResponse>>
{
    public async Task<Result<UpdatedSubMemberResponse>> Handle(RenewMemberCommand request,
        CancellationToken cancellationToken)
    {
        var utcNow = timeService.GetUtcNow();

        var planInfoResult = await catalogService.GetPlanInfoAsync(request.SellingPlanId, cancellationToken);
        if (planInfoResult.IsFailure) return Result<UpdatedSubMemberResponse>.Failure(planInfoResult.Error);

        var planInfo = planInfoResult.Value;

        var mainMember = await context.Members
            .Include(m => m.SubscriptionMemberships)
            .ThenInclude(sm => sm.Subscription)
            .Include(m => m.OwnedSubscriptions)
            .AsSplitQuery()
            .FirstOrDefaultAsync(m => m.IdMember == request.IdMember, cancellationToken);

        if (mainMember is null)
        {
            logger.LogWarning(
                "Renewal failed: Member not found. MemberId: {MemberId}",
                request.IdMember);
            return Result<UpdatedSubMemberResponse>.Failure(MemberError.NotFound);
        }

        var existingBeneficiaryIds = request.Beneficiaries.Where(b => b.IdMember != 0).Select(b => b.IdMember);
        if (!await context.Members.AllExistAsync(existingBeneficiaryIds, cancellationToken))
            return Result<UpdatedSubMemberResponse>.Failure(MemberError.BeneficiaryNotFound);

        if (!string.IsNullOrWhiteSpace(request.PhotoBase64))
        {
            if (!string.IsNullOrEmpty(mainMember.PhotoUrl))
                await imageStorage.DeleteImageAsync(mainMember.PhotoUrl, cancellationToken);

            var cleanName = $"{mainMember.FirstName}-{mainMember.LastName}".ToLower().Replace(" ", "-");
            var newPhotoResult = await imageStorage.SaveImageAsync(
                    request.PhotoBase64, 
                    cleanName, 
                    cancellationToken);
           
            mainMember.UpdatePhoto(newPhotoResult.Value, utcNow);
            logger.LogInformation("Profile photo updated for MemberId: {MemberId}", mainMember.IdMember);
        }

        var addOns = request.AddOnIds.Count > 0 
            ? await catalogService.GetAddOnPriceBatchAsync(request.AddOnIds, cancellationToken)
            : [];

        // create new beneficiares
        var newBeneficiaries = new List<Member>();
        foreach (var benDto in request.Beneficiaries.Where(b => b.IdMember == 0))
        {

            string? benPhotoUrl = null;
            if (!string.IsNullOrWhiteSpace(benDto.PhotoBase64))
            {
                var cleanName = $"{benDto.FirstName}-{benDto.LastName}".ToLower().Replace(" ", "-");
                var resultSaved = await imageStorage.SaveImageAsync(benDto.PhotoBase64, cleanName, cancellationToken);
                benPhotoUrl = resultSaved.Value;
            }

            var newBeneficiary = Member.Create(
                request.IdTenant, 
                benDto.FirstName, 
                benDto.LastName, 
                request.CreatedUserId,
                utcNow,
                benDto.Phone, 
                null,
                benPhotoUrl);

            context.Members.Add(newBeneficiary);
            newBeneficiaries.Add(newBeneficiary);
        }

        if (newBeneficiaries.Count != 0)
        {
            await context.SaveChangesAsync(cancellationToken);
            var savedBeneficiaryIds = newBeneficiaries.Select(b => b.IdMember).ToList();
            logger.LogInformation(
                "Created {BeneficiaryCount} new beneficiaries: {BeneficiaryIds} during renewal for MemberId: {MemberId}",
                newBeneficiaries.Count, savedBeneficiaryIds, mainMember.IdMember);
        }

        // combine beneficiaries
        var finalBeneficiaryIds = new List<int>();
        finalBeneficiaryIds.AddRange(request.Beneficiaries.Where(b => b.IdMember != 0).Select(b => b.IdMember));
        finalBeneficiaryIds.AddRange(newBeneficiaries.Select(b => b.IdMember));

        mainMember.Subscribe(
            planInfo.Id,
            planInfo.Name,
            planInfo.Price,
            planInfo.Duration,
            request.CreatedUserId,
            planInfo.DurationUnit,
            finalBeneficiaryIds, 
            addOns,
            utcNow);


        await context.SaveChangesAsync(cancellationToken);

        var newSubscriptionId = mainMember.OwnedSubscriptions.Last().IdSubscription;
        logger.LogInformation(
            "Member successfully renewed. MemberId: {MemberId}, SubscriptionId: {SubscriptionId}, SellingPlanId: {SellingPlanId}, AmountPaid: {AmountPaid}",
            mainMember.IdMember, newSubscriptionId, request.SellingPlanId, request.AmountPaid);

        var addOnItems = addOns.Select(a =>
            new PurchasedAddOnItem(a.Id, a.Name, a.Price)
        ).ToList();

        var integrationBilling = new SubscriptionPurchasedIntegrationEvent(
            request.IdTenant,
            request.CreatedUserId,
            mainMember.IdMember,
            mainMember.OwnedSubscriptions.Last().IdSubscription,
            planInfo.Name,
            planInfo.Price,
            request.PaymentMethodId,
            request.AmountPaid,
            $"{mainMember.FirstName} {mainMember.LastName}",
            false,
            addOnItems
        );

        await mediator.Publish(integrationBilling, cancellationToken);
        
        logger.LogInformation(
            "Published billing integration event for renewal. SubscriptionId: {SubscriptionId}, MemberId: {MemberId}", 
            newSubscriptionId, mainMember.IdMember);

    return new UpdatedSubMemberResponse("Renovación registrada correctamente.", mainMember.IdMember);
    }
}