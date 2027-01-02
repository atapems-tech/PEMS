using PEMS.Application.Definitions;
using PEMS.Licensing;
using PEMS.Licensing.Evaluation;
using PEMS.Web.Navigation;

namespace PEMS.Web.Licensing;

/// <summary>The one place that sets the state every request is decided by (<see cref="LicenseStateHolder"/>): after the check of a start, a timed check and
/// an uploaded licence. One at a time, so an older answer never replaces a newer one.</summary>
public sealed class LicenceChecker(LicenseManager manager, LicenseStateHolder state, ModuleSwitch? modules = null, IServiceScopeFactory? scopes = null,
    ILogger<LicenceChecker>? log = null)
{
    private readonly SemaphoreSlim _one = new(1, 1);

    public async Task<LicenseStatus> CheckAsync(CheckReason reason, CancellationToken ct = default)
    {
        await _one.WaitAsync(ct);
        try
        {
            var status = await manager.CheckAsync(reason, ct);
            Set(status);
            return status;
        }
        finally { _one.Release(); }
    }

    /// <summary>An accepted licence counts from the next request on; a refused one leaves the licence and the state in use.</summary>
    public async Task<ApplyOutcome> ApplyAsync(byte[] file, CancellationToken ct = default)
    {
        await _one.WaitAsync(ct);
        try
        {
            var outcome = await manager.ApplyLicenceAsync(file, ct);
            if (outcome is not { Applied: true, Status: { } status } || !manager.Settings.Enforce) return outcome;
            Set(status);
            await MenuAsync();
            return outcome;
        }
        finally { _one.Release(); }
    }

    /// <summary>Before the program itself brings a backup back, by the page or after an update that failed. The restore goes on when the licence cannot be told.</summary>
    public async Task ExpectRestoreAsync(string backup)
    {
        try { await manager.ExpectRestoreAsync(backup); }
        catch (Exception ex) { log?.LogError(ex, "The licence could not be told about the restore; its page may ask for a new one."); }
    }

    private void Set(LicenseStatus status)
    {
        state.Set(status);
        modules?.Changed();
    }

    /// <summary>The entries of the modules the new licence brings. The licence counts also when they could not be written: the next start writes them.</summary>
    private async Task MenuAsync()
    {
        if (scopes is null) return;
        try
        {
            using var scope = scopes.CreateScope();
            await SidebarMenuSync.ApplyAsync(scope.ServiceProvider);
        }
        catch (Exception ex) { log?.LogWarning(ex, "The licence is in use, but the menu could not be written again; the next start writes it."); }
    }

    /// <summary>The check itself failed: the program asks for a licence and goes on.</summary>
    public void AsksForLicence()
        => Set(new LicenseStatus(LicenseState.ActivationRequired, [LicenseReasons.SealInvalid], null, null, null, null, null, null, null, null));
}
