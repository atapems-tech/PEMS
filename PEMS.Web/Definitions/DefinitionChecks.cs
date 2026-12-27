global using static PEMS.Application.Definitions.JsonText;
global using static PEMS.Web.Definitions.DefinitionChecks;
global using Clock = PEMS.Application.Common.Clock;
using System.Globalization;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using PEMS.Application.Definitions;
using PEMS.Application.Expressions;
using PEMS.UI.Abstractions;

namespace PEMS.Web.Definitions;

/// <summary>What every engine needs to read and check a part of a definition: a text in both languages, a yes/no value, the shapes of a value and the refusals
/// of a wrong one at its pointer.</summary>
internal static class DefinitionChecks
{
    public static TranslatableText Msg(string? en, string? fa) => TranslatableText.Of(("en", en), ("fa", fa));

    /// <summary>The engine text of a key of <c>default-texts.json</c> in both languages, or as an administrator changed it; its places {0}, {1}, ... take the
    /// values, written as the reader's culture writes them.</summary>
    public static TranslatableText EngineText(string key, params object?[] values)
        => values.Length == 0 ? DefaultTexts.Text(key) : DefaultTexts.Format(CultureInfo.CurrentCulture, key, values);

    /// <summary><see cref="EngineText"/> as the JSON map a definition writes.</summary>
    public static JsonObject EngineJson(string key, params object?[] values) => DefaultTexts.Json(EngineText(key, values));

    /// <summary><see cref="EngineText"/> as the message of a wrong definition (<see cref="Both"/>).</summary>
    public static string EngineBoth(string key, params object?[] values)
        => EngineText(key, values) is var text ? Both(DefaultTexts.In(text, "en"), DefaultTexts.In(text, "fa")) : "";

    /// <summary>The message of a wrong definition in both languages, one text.</summary>
    public static string Both(string en, string fa) => en + " | " + fa;

    /// <summary>The objects of a list; none for a missing node, and an entry that is no object is left out.</summary>
    public static IEnumerable<JsonObject> Objects(JsonNode? list) => (list as JsonArray ?? []).OfType<JsonObject>();

    /// <summary>The objects of a list, each with its place; an entry that is no object is refused with <paramref name="message"/> when it is reached.</summary>
    public static IEnumerable<(JsonObject Item, string At)> EachObject(this List<DefinitionFieldError> errors, JsonNode? list, string at, string message)
    {
        var i = 0;
        foreach (var entry in list as JsonArray ?? [])
        {
            var place = $"{at}/{i++}";
            if (entry is JsonObject item) yield return (item, place);
            else errors.WrongType(place, message);
        }
    }

    /// <summary>The value is a slug (the name of a field, a status, a step).</summary>
    public static bool IsSlug(JsonNode? node) => Slug.IsValid(Str(node));

    /// <summary>The value names a model: <c>module.model</c>.</summary>
    public static bool IsModelName(JsonNode? node) => RecordSql.IsModel(Str(node));

    /// <summary>True only for the value true; a missing value or another one is off.</summary>
    public static bool On(JsonNode? node) => node is JsonValue v && v.TryGetValue<bool>(out var on) && on;

    public static int? WholeNumber(JsonNode? node) => node is JsonValue v && v.TryGetValue<int>(out var number) ? number : null;

    public static decimal? Number(JsonNode? node) => node is JsonValue v && v.TryGetValue<decimal>(out var number) ? number : null;

    public static bool IsYesNo(JsonNode? node) => node is JsonValue v && v.TryGetValue<bool>(out _);

    public static bool IsTextList(JsonNode? node) => node is JsonArray a && a.All(x => !string.IsNullOrWhiteSpace(Str(x)));

    public static bool IsTextMap(JsonNode? node) => node is JsonObject o && o.All(x => Str(x.Value) is not null);

    public static bool IsOneOf(JsonNode? node, IReadOnlyCollection<string> words) => Str(node) is { } word && words.Contains(word);

    public static bool IsListOf(JsonNode? node, IReadOnlyCollection<string> words) => node is JsonArray list && list.All(w => IsOneOf(w, words));

    /// <summary>The filters of a source, each with what it gets: <c>param:name</c>, <c>param:name?</c> or <c>literal:text</c>.</summary>
    public static bool IsSourceArgs(JsonNode? node) => node is JsonObject args && args.All(a => IsSourceArg(Str(a.Value)));

    public static bool IsSourceArg(string? text)
        => text is not null && (text.StartsWith("param:", StringComparison.Ordinal) && text.TrimEnd('?').Length > 6
            || text.StartsWith("literal:", StringComparison.Ordinal));

    public static bool IsLocalPath(JsonNode? node) => Str(node) is { } path && path.StartsWith('/') && !path.StartsWith("//");

    /// <summary>A local address a link leads to (at most 300 characters).</summary>
    public static bool IsAddress(JsonNode? node) => Str(node) is { Length: > 0 and <= 300 } url && url.StartsWith('/')
        && !url.StartsWith("//", StringComparison.Ordinal);

    /// <summary>The name of a bootstrap icon.</summary>
    public static bool IsIcon(JsonNode? node) => Regex.IsMatch(Str(node) ?? "", "^bi-[a-z0-9-]{1,40}$");

    /// <summary>A text with both languages filled and nothing else.</summary>
    public static bool IsInBoth(JsonNode? node) => node is JsonObject { Count: 2 } text && !string.IsNullOrWhiteSpace(Str(text["fa"]))
        && !string.IsNullOrWhiteSpace(Str(text["en"]));

    public static void WrongType(this List<DefinitionFieldError> errors, string at, string message)
        => errors.Add(new(at, "wrong-type", "Def_Err_Type", message));

    public static void Required(this List<DefinitionFieldError> errors, string at, string message)
        => errors.Add(new(at, "required", "Def_Err_Required", message));

    public static void OutOfRange(this List<DefinitionFieldError> errors, string at, string message) => errors.Add(new(at, "range", "Def_Err_Range", message));

    public static void Unknown(this List<DefinitionFieldError> errors, string at, string message) => errors.Add(DefinitionFieldError.Unknown(at, message));

    public static void NotExposed(this List<DefinitionFieldError> errors, string at, string message)
        => errors.Add(new(at, "not-exposed", "Def_Err_NotReadable", message));

    public static void UnknownField(this List<DefinitionFieldError> errors, string at, string message)
        => errors.Add(new(at, "unknown-field", "Def_Err_UnknownField", message));

    public static void InvalidName(this List<DefinitionFieldError> errors, string at, string message)
        => errors.Add(new(at, "invalid-name", "Def_Err_Key", message));

    public static void WrongPattern(this List<DefinitionFieldError> errors, string at, string message)
        => errors.Add(new(at, "pattern", "Def_Err_Pattern", message));

    /// <summary>A value that must be unique is there twice; <paramref name="key"/> is the text of the resources that tells it.</summary>
    public static void Duplicate(this List<DefinitionFieldError> errors, string at, string message, string key = "Def_Err_Duplicate")
        => errors.Add(new(at, "duplicate", key, message));

    /// <summary>A setting that does not belong to a field of this kind.</summary>
    public static void Misplaced(this List<DefinitionFieldError> errors, string at, string message)
        => errors.Add(new(at, "field-not-allowed", "Def_Err_Type", message));

    public static void Overlap(this List<DefinitionFieldError> errors, string at, string message) => errors.Add(new(at, "overlap", "Def_Err_Overlap", message));

    /// <summary>Refuses every property of <paramref name="node"/> that the catalog does not declare; <paramref name="what"/> names what it is not ("a property
    /// of a page").</summary>
    public static void ExpectOnly(this List<DefinitionFieldError> errors, JsonObject? node, CatalogInputs declared, string at, string what)
    {
        foreach (var name in declared.Unknown(node ?? [])) errors.Unknown($"{at}/{name}", $"'{name}' is not {what}.");
    }

    /// <summary>The value as an object that has only the names the catalog declares; null for any other value.</summary>
    public static JsonObject? Fit(this CatalogInputs inputs, JsonNode? node) => node is JsonObject o && !inputs.Unknown(o).Any() ? o : null;

    /// <summary>The check of a part that takes no parameters: every given one is refused.</summary>
    public static IReadOnlyList<DefinitionFieldError> NoParameters(JsonObject? parameters, string of)
    {
        var errors = new List<DefinitionFieldError>();
        foreach (var (name, _) in parameters ?? []) errors.Unknown("/" + name, $"'{name}' is not a parameter of {of}.");
        return errors;
    }

    /// <summary>Refuses an expression that does not compile over <paramref name="roots"/>, with the compiler's own words. True when it does.</summary>
    public static bool CheckExpression(this List<DefinitionFieldError> errors, string source, IReadOnlyCollection<string>? roots, string at)
    {
        if (ExpressionCompiler.TryCompile(source, out _, out var problem, roots)) return true;
        errors.Add(new(at, problem!.Code, "Def_Err_Expression", problem.Message));
        return false;
    }

    /// <summary>The value is an expression over <paramref name="roots"/> of at most <paramref name="most"/> characters; <paramref name="message"/> refuses any
    /// other value. True when it is one.</summary>
    public static bool ExpectExpression(this List<DefinitionFieldError> errors, JsonNode? node, IReadOnlyCollection<string>? roots, string at, string message,
        int most = 2000)
    {
        if (Str(node) is { Length: > 0 } source && source.Length <= most) return errors.CheckExpression(source, roots, at);
        errors.WrongType(at, message);
        return false;
    }

    /// <summary>The value is a condition on the fields of a record, when it is given.</summary>
    public static void ExpectWhere(this List<DefinitionFieldError> errors, JsonNode? node, string at)
        => errors.Expect(node, n => RecordFilter.IsWhere(n), at, RecordFilter.WhereShape);

    /// <summary>Whether a true or false value is on; refuses a given value that is neither.</summary>
    public static bool ExpectFlag(this List<DefinitionFieldError> errors, JsonNode? node, string at, string message)
    {
        errors.Expect(node, IsYesNo, at, message);
        return On(node);
    }

    /// <summary>The value, when it is given, is a list of one or more of <paramref name="words"/>, each once.</summary>
    public static void ExpectWords(this List<DefinitionFieldError> errors, JsonNode? node, IReadOnlyCollection<string> words, string at, string message)
        => errors.Expect(node, n => IsListOf(n, words) && n is JsonArray { Count: > 0 } list && list.Select(Str).Distinct().Count() == list.Count, at, message);

    /// <summary>Refuses a value that is given and is not <paramref name="right"/>; a missing one is fine.</summary>
    public static void Expect(this List<DefinitionFieldError> errors, JsonNode? node, Func<JsonNode, bool> right, string at, string message)
    {
        if (node is not null && !right(node)) errors.WrongType(at, message);
    }

    /// <summary>Refuses a whole number that is given and is not between <paramref name="min"/> and <paramref name="max"/>.</summary>
    public static void ExpectRange(this List<DefinitionFieldError> errors, JsonNode? node, int min, int max, string at, string message)
    {
        if (node is not null && !(WholeNumber(node) is { } number && number >= min && number <= max)) errors.OutOfRange(at, message);
    }

    /// <summary>The value is the name of one field.</summary>
    public static void ExpectField(this List<DefinitionFieldError> errors, JsonNode? node, string at)
    {
        if (Str(node) is { } name) RecordFields.CheckNames([name], at, errors);
        else errors.WrongType(at, "This is a field name.");
    }

    /// <summary>The value is a list of field names.</summary>
    public static void ExpectFields(this List<DefinitionFieldError> errors, JsonNode? node, string at)
    {
        if (node is JsonArray) RecordFields.CheckNames(EntityJson.Names(node), at, errors);
        else errors.WrongType(at, "This is a list of field names.");
    }

    /// <summary>The name of one field, when it is given.</summary>
    public static void ExpectOptionalField(this List<DefinitionFieldError> errors, JsonNode? node, string at)
    {
        if (node is not null) errors.ExpectField(node, at);
    }

    /// <summary>A list of field names, when it is given.</summary>
    public static void ExpectOptionalFields(this List<DefinitionFieldError> errors, JsonNode? node, string at)
    {
        if (node is not null) errors.ExpectFields(node, at);
    }

    public static void ExpectLink(this List<DefinitionFieldError> errors, JsonObject link, string at)
    {
        if (!IsAddress(link["url"])) errors.Required($"{at}/url", "url is a local address starting with a slash.");
        if (!IsIcon(link["icon"])) errors.Required($"{at}/icon", "icon is a bootstrap icon name, bi-....");
        if (!IsInBoth(link["title"])) errors.Required($"{at}/title", "title is { fa, en }, both filled.");
    }

    public static void ExpectRedirect(this List<DefinitionFieldError> errors, JsonObject parameters)
    {
        if (parameters["redirect"] is { } node && !IsLocalPath(node))
            errors.Add(new("/redirect", "invalid-redirect", "Def_Err_Redirect", "redirect must be a local path."));
    }
}
