namespace Acxess.Membership.Application.Features.Members.DTOs;

public record MemberHistoryDto
{
    public int MemberId { get; init; }
    public List<HistoryRowDto> Rows { get; init; } = [];
}

// A membership (From and To), a time without one (Gap) or a payment that belongs to none. Dates are local.
public record HistoryRowDto
{
    public string Title { get; init; } = string.Empty;
    public decimal? Amount { get; init; }
    public DateTime? From { get; init; }
    public DateTime? To { get; init; }
    public DateTime? PaidOn { get; init; }
    public string? PaidBy { get; init; }
    public List<string> Extras { get; init; } = [];
    public bool IsCancelled { get; init; }
    public string? CancellationReason { get; init; }
    public string? Gap { get; init; }
}
