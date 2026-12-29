using Dakkani.Application.Abstractions;
using Dakkani.Domain.Entities;

namespace Dakkani.Application.Services;

public sealed class CurrentSession : ICurrentSession
{
    private readonly HashSet<string> _permissions = new(StringComparer.OrdinalIgnoreCase);

    public Guid? CurrentStoreId => CurrentStore?.Id;
    public Store? CurrentStore { get; private set; }
    public Guid? CurrentUserId => CurrentUser?.Id;
    public AppUser? CurrentUser { get; private set; }
    public string CurrentUsername => CurrentUser?.Username ?? "system";
    public bool IsAuthenticated => CurrentStore is not null && CurrentUser is not null;
    public bool IsLocked { get; private set; }
    public IReadOnlySet<string> Permissions => _permissions;

    public void SetStore(Store store)
    {
        CurrentStore = store ?? throw new ArgumentNullException(nameof(store));
    }

    public void SignIn(Store store, AppUser user, IEnumerable<string> grantedPermissions)
    {
        CurrentStore = store ?? throw new ArgumentNullException(nameof(store));
        CurrentUser = user ?? throw new ArgumentNullException(nameof(user));
        IsLocked = false;
        _permissions.Clear();
        foreach (var permission in grantedPermissions)
        {
            _permissions.Add(permission);
        }
    }

    public void SetLocked(bool locked)
    {
        if (IsAuthenticated)
        {
            IsLocked = locked;
        }
    }

    public void SignOut()
    {
        CurrentUser = null;
        IsLocked = false;
        _permissions.Clear();
    }

    public bool HasPermission(string permissionKey)
        => IsAuthenticated && !IsLocked && _permissions.Contains(permissionKey);
}
