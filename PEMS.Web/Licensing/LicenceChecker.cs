using PEMS.Licensing;
using PEMS.Licensing.Evaluation;

namespace PEMS.Web.Licensing;

/// <summary>The one place that sets the state every request is decided by (<see cref="LicenseStateHolder"/>): after the check of a start, a timed check and
/// an uploaded licence. One at a time, so an older answer never replaces a newer one.</summary>
public sealed class LicenceChecker(LicenseManager manager, LicenseStateHolder state)
{
    private readonly SemaphoreSlim _one = new(1, 1);

    public async Task<LicenseStatus> CheckAsync(CheckReason reason, CancellationToken ct = default)
    {
        await _one.WaitAsync(ct);
        try
        {
            var status = await manager.CheckAsync(reason, ct);
            state.Set(status);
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
            if (outcome is { Applied: true, Status: { } status } && manager.Settings.Enforce) state.Set(status);
            return outcome;
        }
        finally { _one.Release(); }
    }

    /// <summary>The check itself failed: the program asks for a licence and goes on.</summary>
    public void AsksForLicence()
        => state.Set(new LicenseStatus(LicenseState.ActivationRequired, [LicenseReasons.SealInvalid], null, null, null, null, null, null, null, null));
}
