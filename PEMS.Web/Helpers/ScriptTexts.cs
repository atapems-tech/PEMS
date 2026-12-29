using System.Text.Json;
using PEMS.UI.Abstractions;

namespace PEMS.Web.Helpers;

/// <summary>The engine texts whose key starts with a prefix, in the language of the page, as the JSON a script reads from a data attribute.</summary>
public static class ScriptTexts
{
    public static string Json(IPemsLocale locale, string prefix) => JsonSerializer.Serialize(DefaultTexts.Keys
        .Where(key => key.StartsWith(prefix, StringComparison.Ordinal)).ToDictionary(key => key[prefix.Length..], key => locale.Text(DefaultTexts.Text(key))));
}
