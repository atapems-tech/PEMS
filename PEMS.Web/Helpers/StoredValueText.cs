using Microsoft.Extensions.Localization;
using PEMS.Web.Resources;

namespace PEMS.Web.Helpers;

/// <summary>
/// SCRUM-1250: the display text of a stored value (a status, a purpose, a level): the resource named prefix + value, else the resource named by the value alone, else the raw value. The stored
/// value is never changed. Generic: it knows no module.
/// </summary>
public static class StoredValueText
{
    public static string Loc(IStringLocalizer<SharedResource> localizer, string prefix, string? value)
    {
        if (string.IsNullOrEmpty(value)) return "";
        var s = localizer[prefix + value];
        if (!s.ResourceNotFound) return s.Value;
        var shared = localizer[value];
        return shared.ResourceNotFound ? value : shared.Value;
    }
}
