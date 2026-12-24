using PEMS.Persistence.Context;

namespace PEMS.Web.Definitions;

// SCRUM-1069: the default grants of a permission set to a role that is made later in the same start. The permission sets run before the seeders that make the platform's base roles, so on a new
// database a grant to such a role found no role and waited for the second start. The applier notes the missing role here, and once the application starts (every seeder has run) the sets are applied
// once more. The applier only adds what is missing, so nothing an administrator changed is touched; a start without a missing role does nothing.

/// <summary>The roles the permission sets named in this start and did not find.</summary>
public sealed class PermissionSetsWaiting
{
    private readonly HashSet<string> _roles = new(StringComparer.OrdinalIgnoreCase);

    public void Add(string role) { lock (_roles) _roles.Add(role); }

    /// <summary>The noted roles, in order; the note is empty afterwards.</summary>
    public IReadOnlyList<string> Take()
    {
        lock (_roles)
        {
            var roles = _roles.Order(StringComparer.Ordinal).ToList();
            _roles.Clear();
            return roles;
        }
    }
}

/// <summary>Applies the permission sets once more when a role they grant to was missing before the seeders ran.</summary>
public sealed class PermissionSetRolesStart(IServiceScopeFactory scopes, PermissionSetsWaiting waiting, ILogger<PermissionSetRolesStart> log) : IHostedService
{
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        var roles = waiting.Take();
        if (roles.Count == 0) return;
        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<PEMSDbContext>();
        if (!db.Roles.Any(r => r.Name != null && roles.Contains(r.Name))) return;   // still none of them: the applier has reported them
        await using var startLock = await PEMS.Persistence.Initialization.StartLock.AcquireAsync(db, scope.ServiceProvider.GetService<PEMS.Persistence.Initialization.StartLockOptions>(), log, cancellationToken);
        foreach (var problem in await PermissionSetApplier.ApplyAsync(scope.ServiceProvider, cancellationToken))
            log.LogWarning("Permission sets after the roles: {Problem}", problem);
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
