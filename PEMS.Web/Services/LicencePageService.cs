using System.Globalization;
using PEMS.Application.Interfaces;
using PEMS.Licensing;
using PEMS.Licensing.Evaluation;
using PEMS.Persistence.Initialization;
using PEMS.UI.Abstractions;
using PEMS.Web.Checks;
using PEMS.Web.Installing;
using PEMS.Web.Licensing;

namespace PEMS.Web.Services;

public sealed class LicencePageService(LicenseManager manager, LicenceChecker licence, RunningServers? servers = null, IConfiguration? settings = null) : ILicencePageService
{
    public async Task<LicenceStatusDto> StatusAsync(CancellationToken ct = default)
    {
        var s = await manager.InspectAsync(ct);
        var others = await OthersAsync(ct);
        return new LicenceStatusDto
        {
            State = (manager.Settings.Enforce ? s.State : LicenseState.NotEnforced).ToString(), Reasons = Words(s.Reasons, others),
            LicenceType = s.LicenceType, Edition = s.Edition,
            LastDay = LastDay(s.ExpiresUtc), DaysLeft = s.DaysLeft, UpdatesUntil = LastDay(s.UpdatesUntil),
            Installation = s.InstallId, Machine = s.FingerprintShort, Agreement = settings is null ? null : Agreement.Line(settings),
        };
    }

    /// <summary>No key while the database belongs to another installation that works with it: a key would put the seal of this one in the place of its.</summary>
    public async Task<string> KeyAsync(CancellationToken ct = default)
        => (await OthersAsync(ct)).Count > 0 && (await manager.InspectAsync(ct)).Reasons.Contains(LicenseReasons.SealInvalid) ? ""
            : (await manager.CurrentRequestAsync(ct)).Key;

    public async Task<LicenceApplyResult> ApplyAsync(byte[] file, CancellationToken ct = default)
    {
        if (file is null || file.Length == 0) return new LicenceApplyResult(false, "Lic_Err_NoFile");
        var outcome = await licence.ApplyAsync(file, ct);
        return outcome.Applied ? new LicenceApplyResult(true, "Lic_Applied") : new LicenceApplyResult(false, "Lic_Fail_" + outcome.Failure);
    }

    /// <summary>A licence ends with the first moment after its last day.</summary>
    private static DateTime? LastDay(DateTimeOffset? end) => end is { } e ? Clock.Local(e.UtcDateTime.AddSeconds(-1)).Date : null;

    private async Task<IReadOnlyList<string>> OthersAsync(CancellationToken ct) => servers is null ? [] : await servers.OthersAsync(ct);

    private static string Words(IEnumerable<string> reasons, IReadOnlyList<string> others)
    {
        var told = reasons.Select(r => DefaultTexts.Text("licence.reason." + r)).ToList();
        if (others.Count > 0) told.InsertRange(0, [DatabaseServerChecks.Others(others).Found, DatabaseServerChecks.Others(others).ToDo!]);
        return string.Join(" ", told.Select(t => t.Resolve(CultureInfo.CurrentUICulture)));
    }
}
