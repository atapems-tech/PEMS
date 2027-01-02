using System.Globalization;
using PEMS.Application.Interfaces;
using PEMS.Domain.Common;
using PEMS.Licensing;
using PEMS.Licensing.Evaluation;
using PEMS.UI.Abstractions;
using PEMS.Web.Licensing;

namespace PEMS.Web.Services;

public sealed class LicencePageService(LicenseManager manager, LicenceChecker licence) : ILicencePageService
{
    public async Task<LicenceStatusDto> StatusAsync(CancellationToken ct = default)
    {
        var s = await manager.InspectAsync(ct);
        return new LicenceStatusDto
        {
            State = (manager.Settings.Enforce ? s.State : LicenseState.NotEnforced).ToString(), Reasons = Words(s.Reasons),
            LicenceType = s.LicenceType, Edition = s.Edition,
            LastDay = LastDay(s.ExpiresUtc), DaysLeft = s.DaysLeft, UpdatesUntil = LastDay(s.UpdatesUntil),
            Installation = s.InstallId, Machine = s.FingerprintShort,
        };
    }

    public async Task<string> KeyAsync(CancellationToken ct = default) => (await manager.CurrentRequestAsync(ct)).Key;

    public async Task<LicenceApplyResult> ApplyAsync(byte[] file, CancellationToken ct = default)
    {
        if (file is null || file.Length == 0) return new LicenceApplyResult(false, "Lic_Err_NoFile");
        var outcome = await licence.ApplyAsync(file, ct);
        return outcome.Applied ? new LicenceApplyResult(true, "Lic_Applied") : new LicenceApplyResult(false, "Lic_Fail_" + outcome.Failure);
    }

    /// <summary>A licence ends with the first moment after its last day.</summary>
    private static DateTime? LastDay(DateTimeOffset? end) => end is { } e ? Clock.Local(e.UtcDateTime.AddSeconds(-1)).Date : null;

    private static string Words(IEnumerable<string> reasons)
        => string.Join(" ", reasons.Select(r => DefaultTexts.Text("licence.reason." + r).Resolve(CultureInfo.CurrentUICulture)));
}
