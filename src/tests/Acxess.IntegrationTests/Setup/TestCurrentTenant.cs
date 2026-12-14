
using Acxess.Shared.Abstractions;

namespace Acxess.IntegrationTests.Setup;

public class TestCurrentTenant : ICurrentTenant
{
    private readonly AsyncLocal<int?> _currentTenantId = new();
    public int? Id
    {
        get => _currentTenantId.Value ?? 1;
        set => _currentTenantId.Value = value;
    }
    public bool IsAvailable => Id.HasValue;

    private readonly AsyncLocal<IReadOnlyList<TenantBranch>?> _branches = new();
    public IReadOnlyList<TenantBranch> Branches
    {
        get => _branches.Value ?? [new(Id!.Value, "Test")];
        set => _branches.Value = value;
    }
}
