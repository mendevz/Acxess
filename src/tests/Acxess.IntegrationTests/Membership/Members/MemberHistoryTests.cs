using System.Globalization;
using Acxess.Billing.Domain.Entities;
using Acxess.Billing.Infrastructure.Persistence;
using Acxess.Catalog.Domain.Entities;
using Acxess.Catalog.Infrastructure.Persistence;
using Acxess.IntegrationTests.Setup;
using Acxess.Membership.Application.Features.Members.DTOs;
using Acxess.Membership.Application.Features.Members.Queries;
using Acxess.Membership.Domain.Entities;
using Acxess.Membership.Infrastructure.Persistence;
using Acxess.Shared.Enums;
using FluentAssertions;
using MediatR;
using Microsoft.Extensions.DependencyInjection;

namespace Acxess.IntegrationTests.Membership.Members;

// Spec 003, R17 to R19, AC14 and AC15.
[Collection("IntegrationTests")]
public class MemberHistoryTests(CustomWebApplicationFactory factory) : IAsyncLifetime
{
    private IServiceScope _scope = null!;
    private MembershipModuleContext _membership = null!;
    private BillingModuleContext _billing = null!;
    private int _planId;

    public async Task InitializeAsync()
    {
        await factory.ResetDatabaseAsync();
        _scope = factory.Services.CreateScope();
        _membership = _scope.ServiceProvider.GetRequiredService<MembershipModuleContext>();
        _billing = _scope.ServiceProvider.GetRequiredService<BillingModuleContext>();
        var catalog = _scope.ServiceProvider.GetRequiredService<CatalogModuleContext>();
        var plan = SellingPlan.Create(1, "Mensualidad", 1, 1, DurationSubscriptionUnit.Months, 450m, 1, Utc("2026-01-01"));
        catalog.SellingPlans.Add(plan);
        await catalog.SaveChangesAsync();
        _planId = plan.IdSellingPlan;
    }

    public Task DisposeAsync()
    {
        _scope.Dispose();
        return Task.CompletedTask;
    }

    [Fact]
    public async Task One_Row_Per_Membership_With_Payment_Period_And_AddOns()
    {
        var member = await NewMember("Ana");
        await Sell(member, "2026-01-10", addOn: "Inscripción");
        await Sell(member, "2026-02-08");
        await Sell(member, "2026-03-09");

        var rows = await History(member);

        rows.Should().HaveCount(3).And.OnlyContain(r => r.Title == "Mensualidad" && r.PaidBy == null && r.Gap == null);
        rows.Select(r => r.From!.Value.Month).Should().Equal(3, 2, 1);
        rows.Select(r => r.PaidOn!.Value.Day).Should().Equal(9, 8, 10);
        rows[2].Amount.Should().Be(550m);
        rows[2].Extras.Should().Equal("Inscripción");
        rows[2].To!.Value.Month.Should().Be(2);
    }

    [Fact]
    public async Task Shows_Cancelled_Unpaid_And_Time_Without_Membership()
    {
        var member = await NewMember("Beto");
        await Sell(member, "2026-01-10");
        await Sell(member, "2026-03-15"); // the first one ended on 10 February
        var cancelled = await Sell(member, "2026-04-20");
        cancelled.Cancel("Error al cobrar", 1, Utc("2026-04-20"));
        await _membership.SaveChangesAsync();
        await Sell(member, "2026-05-20", paid: false);

        var rows = await History(member);

        rows.Select(r => r.Title).Should().Equal("Mensualidad", "Sin membresía", "Mensualidad", "Mensualidad", "Sin membresía", "Mensualidad");
        rows[0].Amount.Should().BeNull();
        rows[0].PaidOn.Should().BeNull();
        rows[1].Gap.Should().Be("1 mes"); // 15 April to 20 May: the cancelled one does not cover it
        rows[2].IsCancelled.Should().BeTrue();
        rows[2].CancellationReason.Should().Be("Error al cobrar");
        rows[4].Gap.Should().Be("1 mes");
    }

    [Fact]
    public async Task A_Companion_Sees_Who_Paid()
    {
        var companion = await NewMember("Carla");
        var owner = await NewMember("Dario");
        await Sell(owner, "2026-01-10", companion: companion);

        var rows = await History(companion);

        rows.Should().ContainSingle();
        rows[0].PaidBy.Should().Be("Dario Prueba");
        rows[0].Amount.Should().Be(450m);
    }

    [Fact]
    public async Task The_Member_File_Shows_Five_And_A_Payment_Without_Membership_Is_Kept()
    {
        var member = await NewMember("Elena");
        for (var month = 1; month <= 6; month++)
            await Sell(member, $"2026-0{month}-10");
        var loose = MemberTransaction.Create(1, member.IdMember, "Elena Prueba", 1, 0, 1, Utc("2025-12-01"));
        loose.AddOnItem(1, "Casillero", 1, 50m);
        _billing.MemberTransactions.Add(loose);
        await _billing.SaveChangesAsync();

        var file = await History(member);
        var all = await History(member, showAll: true);

        file.Should().HaveCount(5);
        all.Should().HaveCount(7); // six memberships in a row, so no time without one, and the payment
        all[6].Should().BeEquivalentTo(new { Title = "Pago", Amount = 50m, From = (DateTime?)null });
    }

    [Fact]
    public async Task Total_Spent_Does_Not_Count_Cancelled_Memberships()
    {
        var member = await NewMember("Fabio");
        await Sell(member, "2026-01-10");
        var cancelled = await Sell(member, "2026-02-09");
        cancelled.Cancel("Error al cobrar", 1, Utc("2026-02-09"));
        await _membership.SaveChangesAsync();

        var detail = await Mediator().Send(new GetMemberDetailQuery(member.IdMember));

        detail.Value.TotalSpentLabel.Should().Be("$450.00");
    }

    private IMediator Mediator() => _scope.ServiceProvider.GetRequiredService<IMediator>();

    private async Task<List<HistoryRowDto>> History(Member member, bool showAll = false)
        => (await Mediator().Send(new GetMemberHistoryQuery(member.IdMember, showAll))).Value.Rows;

    private async Task<Member> NewMember(string name)
    {
        var member = Member.Create(1, name, "Prueba", 1, Utc("2026-01-01"));
        _membership.Members.Add(member);
        await _membership.SaveChangesAsync();
        return member;
    }

    private async Task<Subscription> Sell(Member member, string date, string? addOn = null, bool paid = true, Member? companion = null)
    {
        member.Subscribe(_planId, "Mensualidad", 450m, 1, 1, DurationSubscriptionUnit.Months,
            companion is null ? [] : [companion.IdMember], [], Utc(date));
        await _membership.SaveChangesAsync();
        var subscription = member.OwnedSubscriptions.OrderByDescending(s => s.CreatedAt).First();
        if (!paid) return subscription;

        var payment = MemberTransaction.Create(1, member.IdMember, $"{member.FirstName} {member.LastName}", 1, 0, 1, Utc(date));
        payment.AddSubscriptionItem(subscription.IdSubscription, "Mensualidad", 450m);
        if (addOn is not null) payment.AddOnItem(1, addOn, 1, 100m);
        _billing.MemberTransactions.Add(payment);
        await _billing.SaveChangesAsync();
        return subscription;
    }

    private static DateTime Utc(string date)
        => DateTime.Parse(date + "T18:00", CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal);
}
