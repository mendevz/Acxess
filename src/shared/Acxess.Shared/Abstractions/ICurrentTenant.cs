namespace Acxess.Shared.Abstractions;

public record TenantBranch(int Id, string Name);

public interface ICurrentTenant
{
    int? Id { get; }
    bool IsAvailable { get; }

    // Every branch (tenant) the signed-in user may work in, the current one included.
    IReadOnlyList<TenantBranch> Branches { get; }

    // From the same Id that filters the data, so the name on screen always matches it.
    string? Name => Branches.FirstOrDefault(b => b.Id == Id)?.Name;
}
