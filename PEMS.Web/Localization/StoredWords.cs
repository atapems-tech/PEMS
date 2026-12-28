using Microsoft.Extensions.Localization;
using PEMS.UI.Abstractions;
using PEMS.Web.Resources;

namespace PEMS.Web.Localization;

/// <summary>The words of stored values in the texts of the program: a stored value that is the key of a text is shown with it.</summary>
public sealed class StoredWords(IStringLocalizer<SharedResource> texts) : IStoredWords
{
    public string? Of(string stored) => texts[stored] is { ResourceNotFound: false } known ? known.Value : null;
}
