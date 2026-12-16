namespace Acxess.Membership.Application.Features.Dashboard.DTOs;

public record
    DashboardStatsDto
{
    public int ActiveMembers { get; init; }
    public int ExpiredMembers { get; init; }
    public int ExpiringSoon { get; init; }
    public int InactiveMembers { get; init; }
    public List<ExpiringMemberItem> ToRenew { get; init; } = [];
}

public record ExpiringMemberItem(
    int Id, 
    string FullName, 
    string PlanName, 
    int DaysLeft, 
    string Initials, 
    string? PhotoUrl);