using System.Globalization;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using PEMS.Persistence.Context;
using PEMS.UI.Abstractions;

namespace PEMS.Web.Definitions;

/// <summary>A limit in an expression of a data source or an action stands in a settings model, not in the expression: <c>"expression": "row.due &lt;
/// addDays(today(), settings['shop.settings']['soon-days'])"</c>. Before the source is read or the action runs, each one is replaced by the number, the
/// yes/no or the text of the newest active row of that model (<see cref="RecordRules.SettingsAsync"/>), so every place that takes an expression, in memory or
/// in the database, has it without an input of its own.</summary>
public sealed partial class ParameterSettings(IServiceProvider services)
{
    [GeneratedRegex(@"\bsettings\['(?<model>[a-z][a-z0-9-]*\.[a-z][a-z0-9-]*)'\]\['(?<field>[a-z][a-z0-9-]*)'\]", RegexOptions.CultureInvariant)]
    private static partial Regex Setting();

    /// <summary>The <c>parameters</c> of a definition with its settings and texts filled in, for a user of <paramref name="culture"/> (else of the request);
    /// the same object when it asks none.</summary>
    public async Task<JsonNode?> FilledAsync(JsonNode? parameters, CancellationToken ct, string? culture = null)
    {
        var own = WithOwnTexts(await WithStagesAsync(parameters, ct), culture ?? CultureInfo.CurrentUICulture.Name);
        return await WithSettingsAsync(await WithTextsAsync(own, ct), ct);
    }

    /// <summary>The definition with its settings filled in; the same object when it asks none.</summary>
    public async Task<JsonNode?> WithSettingsAsync(JsonNode? parameters, CancellationToken ct)
    {
        var asked = Setting().Matches(parameters?.ToJsonString(PemsJson.Options) ?? "").Select(m => m.Groups["model"].Value).ToHashSet(StringComparer.Ordinal);
        if (asked.Count == 0) return parameters;
        var rows = await RecordRules.SettingsAsync(services, services.GetRequiredService<PEMSDbContext>(), asked, ct);
        return Filled(parameters!, (model, field) => rows.GetValueOrDefault(model)?.GetValueOrDefault(field));
    }

    /// <summary>The payload as the definition check reads it: a setting is a number there, a named list of texts holds one.</summary>
    public static JsonObject Checked(JsonObject payload) => (JsonObject)WithTexts(Filled(WithOwnTexts(payload, "en")!, (_, _) => 1), _ => One);

    /// <summary>Whether the text of a definition may ask a setting. Its quotes are not read: the store writes them as <c>\u0027</c>.</summary>
    public static bool Asks(string? json) => json?.Contains("settings[", StringComparison.Ordinal) == true;

    public static bool IsSetting(string? text) => text is not null && Setting().Match(text) is { Success: true } found && found.Length == text.Length;

    /// <summary>A copy of <paramref name="node"/> with every setting replaced by its <paramref name="value"/>; one that has none is empty. Pure.</summary>
    public static JsonNode Filled(JsonNode node, Func<string, string, object?> value)
        => JsonNode.Parse(Setting().Replace(node.ToJsonString(PemsJson.Options), m => Literal(value(m.Groups["model"].Value, m.Groups["field"].Value))))!;

    private static string Literal(object? value) => value switch
    {
        bool b => b ? "true" : "false",
        int or long or double or decimal => Convert.ToDecimal(value, CultureInfo.InvariantCulture).ToString("0.############", CultureInfo.InvariantCulture),
        // a slot {= } of a text ends at a brace, so a text with one could leave its quotes: it counts as empty
        string text when text.IndexOfAny(['{', '}']) < 0 => JsonEncodedText.Encode(Quoted(text), JavaScriptEncoder.UnsafeRelaxedJsonEscaping).Value,
        _ => "null",
    };

    // the text as an expression writes it: whatever the value holds, it stays one text and never becomes a part of the expression
    private static string Quoted(string text)
        => "'" + text.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("'", "\\'", StringComparison.Ordinal) + "'";
}
