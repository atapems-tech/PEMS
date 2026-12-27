using PEMS.Application.Interfaces;
using PEMS.Licensing;
using static PEMS.Shared.Localization.CurrentText;

namespace PEMS.Web.Services;

public sealed class BuildEntitlementService(LicenseManager licence) : IBuildEntitlementService
{
    public async Task<(bool Success, string? Error)> CheckAsync(CancellationToken ct = default)
    {
        var entitled = await licence.IsBuildEntitledAsync(DateTimeOffset.Parse(licence.Settings.BuildDate, System.Globalization.CultureInfo.InvariantCulture),
            ct);
        return entitled ? (true, null)
            : (false,
                T("این نسخه در دوره‌ی پشتیبانی مجوز نیست ", "This build is not covered by the licence maintenance period ")
                    + T("یا مجوز فعال نیست. ", "or the licence is not active. ")
                    + T("صفحه‌ی مجوز را باز کنید.", "Open the Licence page."));
    }
}
