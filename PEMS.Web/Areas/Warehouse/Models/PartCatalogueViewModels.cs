using Microsoft.Extensions.Localization;
using PEMS.Application.DTOs;
using PEMS.Application.Interfaces;
using PEMS.Web.Resources;

namespace PEMS.Web.Areas.Warehouse.Models;

// SCRUM-766: the page view models of the retired part-catalogue views are removed; only the message formatter the handlers use is left.

/// <summary>تبدیل پیام‌های سرویس (کلید Localization + نام فیلد) به متن قابل‌نمایش.</summary>
public static class PcMessages
{
    public static string Format(IStringLocalizer<SharedResource> localizer, PcMessage m)
    {
        var text = localizer[m.Key];
        var message = text.ResourceNotFound ? m.Key : text.Value;
        if (!string.IsNullOrEmpty(m.Arg)) message += " " + (m.Arg.StartsWith("Pc_", StringComparison.Ordinal) ? localizer[m.Arg].Value : m.Arg);

        var label = localizer["Pc_F_" + m.Field];
        return label.ResourceNotFound ? message : $"{label.Value}: {message}";
    }

    public static IEnumerable<string> FormatAll(IStringLocalizer<SharedResource> localizer, IEnumerable<PcMessage> messages) =>
        messages.Select(m => Format(localizer, m));
}
