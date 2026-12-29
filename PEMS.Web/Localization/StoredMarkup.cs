using PEMS.Application.Interfaces;
using PEMS.UI.Abstractions;

namespace PEMS.Web.Localization;

/// <summary>Stored markup is shown as clean as it is saved.</summary>
public sealed class StoredMarkup(IRichTextSanitizerService sanitizer) : IStoredMarkup
{
    public string Clean(string html) => sanitizer.Sanitize(html);
}
