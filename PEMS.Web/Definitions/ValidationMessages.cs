using System.Globalization;
using PEMS.Application.Validation;
using PEMS.UI.Abstractions;

namespace PEMS.Web.Definitions;

/// <summary>
/// the built-in texts of the constraint codes (<see cref="ConstraintCodes"/>) in both languages, and the one mapping of violations to the RFC 9457 field-error
/// list the REST API, forms and imports share (pointer, code, message key, parameters, localised message). A definition may override a text per field
/// (<c>messages</c>); these are the defaults.
/// </summary>
public static class ValidationMessages
{
    /// <summary>The texts stand in <c>default-texts.json</c> under this prefix and the code.</summary>
    public const string Prefix = "validation.";

    public static TranslatableText Text(string code, IReadOnlyDictionary<string, object?>? parameters = null)
    {
        var text = DefaultTexts.Text(Prefix + code);
        return Msg(Fill(DefaultTexts.In(text, "en"), parameters), Fill(DefaultTexts.In(text, "fa"), parameters));
    }

    private static string Fill(string template, IReadOnlyDictionary<string, object?>? parameters)
    {
        if (parameters is null) return template;
        foreach (var (key, value) in parameters)
            template = template.Replace("{" + key + "}", Convert.ToString(value, CultureInfo.InvariantCulture), StringComparison.Ordinal);
        return template;
    }
}
