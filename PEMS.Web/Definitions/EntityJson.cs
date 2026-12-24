using System.Globalization;
using System.Linq.Expressions;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Application.Expressions;
using PEMS.UI.Abstractions;
using static PEMS.Web.Definitions.EntityExpressions;

namespace PEMS.Web.Definitions;

public static class EntityJson
{
    public static string? Str(JsonNode? n) => n is JsonValue v && v.GetValueKind() == JsonValueKind.String ? (string?)v : null;

    // SCRUM-1250 (G8): an entry of a field list may be the object form { "name": "x", "hidden": true }
    public static IReadOnlyList<string> Names(JsonNode? n) => n is JsonArray a ? a.Select(x => Str(x) ?? (x is JsonObject o ? Str(o["name"]) : null) ?? "").ToList() : [];

    /// <summary>SCRUM-1250 (G8): the entries of a field list written <c>{ "name": "x", "hidden": true }</c>: read for the source's own columns, never sent to the client.</summary>
    public static IReadOnlyList<string> HiddenNames(JsonNode? n)
        => (n as JsonArray ?? []).OfType<JsonObject>().Where(o => KindChecks.IsTrue(o["hidden"])).Select(o => Str(o["name"]) ?? "").Where(x => x.Length > 0).ToList();

    public static bool Supported(Type t)
    {
        t = Plain(t);
        return t.IsEnum || t == typeof(TimeSpan) || t == typeof(string) || t == typeof(int) || t == typeof(long) || t == typeof(decimal) || t == typeof(double) || t == typeof(bool) || t == typeof(DateTime);
    }

    public sealed class NotConvertible;

    /// <summary>A form value or a default converted to the type of a property: null for empty, <see cref="NotConvertible"/> when it does not fit.</summary>
    public static object? Convert(Type type, JsonNode? json) => json is null ? null : Convert(type, json is JsonValue v && v.GetValueKind() == JsonValueKind.String ? (string?)v : json.ToJsonString());

    public static object? Convert(Type type, string? text)
    {
        var target = Plain(type);
        // whether a text may be null the CLR cannot tell: "required" in the definition decides, and an empty text is null (SetValue writes "" where null is not allowed)
        if (target == typeof(string)) return string.IsNullOrWhiteSpace(text) ? null : text.Trim();
        if (text is "$now" && target == typeof(DateTime)) return DateTime.Now;
        if (text is "$utcnow" && target == typeof(DateTime)) return DateTime.UtcNow;
        if (string.IsNullOrWhiteSpace(text)) return CanBeEmpty(type) ? null : Activator.CreateInstance(type);
        if (target.IsEnum) return Enum.TryParse(target, text.Trim(), ignoreCase: true, out var e) && Enum.IsDefined(target, e!) ? e : new NotConvertible();
        if (target == typeof(TimeSpan)) return TimeSpan.TryParseExact(FormEngine.NormalizeDigits(text.Trim()), ["hh\\:mm", "hh\\:mm\\:ss"], CultureInfo.InvariantCulture, out var ts) ? ts : new NotConvertible();
        if (target == typeof(bool)) return string.Equals(text, "true", StringComparison.OrdinalIgnoreCase) ? true : string.Equals(text, "false", StringComparison.OrdinalIgnoreCase) ? false : new NotConvertible();
        if (target == typeof(DateTime)) return DateTime.TryParse(FormEngine.NormalizeDigits(text), CultureInfo.InvariantCulture, DateTimeStyles.None, out var dt) ? dt : new NotConvertible();
        if (!FormEngine.TryNumber(text, out var n)) return new NotConvertible();
        try { return System.Convert.ChangeType(n, target, CultureInfo.InvariantCulture); } catch (Exception ex) when (ex is OverflowException or InvalidCastException) { return new NotConvertible(); }
    }

    /// <summary>The text of a value, the same in every place: a date without its zone, a time of day as hours and minutes, a number without the separators of a culture.</summary>
    public static string Show(object? v) => v switch
    {
        null => "",
        DateTime d => d.ToString("s", CultureInfo.InvariantCulture),
        TimeSpan t => t.ToString("hh\\:mm", CultureInfo.InvariantCulture),
        bool b => b ? "true" : "false",
        IFormattable f => f.ToString(null, CultureInfo.InvariantCulture),
        _ => v.ToString() ?? "",
    };

    public static Expression<Func<T, bool>> KeyEquals<T>(string keyProperty, object key)
    {
        var x = Expression.Parameter(typeof(T), "x");
        var pi = typeof(T).GetProperty(keyProperty)!;
        return Where<T>(Same(x, pi, System.Convert.ChangeType(key, Plain(pi.PropertyType), CultureInfo.InvariantCulture)), x);
    }

    private static readonly NullabilityInfoContext Nullability = new();

    /// <summary>Sets a property; an empty text for a property that is not nullable becomes "" (the framework would refuse null).</summary>
    public static void SetValue(PropertyInfo pi, object row, object? value)
    {
        if (value is null && pi.PropertyType == typeof(string) && Nullability.Create(pi).WriteState == NullabilityState.NotNull) value = "";
        pi.SetValue(row, value);
    }

    public static IReadOnlyDictionary<string, object?> Row(object entity, EntityRegistration e)
        => e.Readable.ToDictionary(n => n, n => entity.GetType().GetProperty(n)!.GetValue(entity), StringComparer.Ordinal);

    public static readonly string[] RuleRoots = ["row", "values", "user"];

    /// <summary>The roots of a rule expression: <c>row</c> (the row's readable values), <c>values</c> (the posted form) and <c>user</c> (name, roles); deny rules and, SCRUM-1083, compute steps read them.</summary>
    public static ExpressionContext RuleContext(IReadOnlyDictionary<string, object?>? row, IReadOnlyDictionary<string, string?> values, string? userName, IReadOnlyCollection<string> roles)
        => RuleContext(row, values, FlowUser.Of(userName, roles));

    /// <summary>SCRUM-1250 (E5): the same roots with the user of <see cref="FlowUser"/> (name, roles, and employee and discipline when they were read).</summary>
    public static ExpressionContext RuleContext(IReadOnlyDictionary<string, object?>? row, IReadOnlyDictionary<string, string?> values, FlowUser user)
        => new(new Dictionary<string, object?>
        {
            ["row"] = row?.ToDictionary(p => p.Key, p => InRule(p.Value)) ?? new Dictionary<string, object?>(),
            ["values"] = values.ToDictionary(p => p.Key, p => (object?)p.Value),
            ["user"] = user.Root()
        }, DateTime.Today) { Permissions = user.Permissions };   // SCRUM-1080: hasPermission in a deny rule

    // a value as the expressions read it: a date as text, every number as a double
    private static object? InRule(object? value) => value switch
    {
        DateTime d => d.ToString("s", CultureInfo.InvariantCulture),
        int or long or decimal => System.Convert.ToDouble(value, CultureInfo.InvariantCulture),
        _ => value,
    };

    /// <summary>The <c>deny</c> rules of an action: <c>{ when: expression over row, values and user, message }</c>; the first that holds refuses.</summary>
    public static IReadOnlyList<DefinitionFieldError> CheckDeny(JsonNode? deny, EntityRegistration e) => CheckDeny(deny, []);

    /// <summary>The same check without an entity (the rules read <c>row</c>, <c>values</c> and <c>user</c> only): used by the record handlers too (SCRUM-34).
    /// SCRUM-1383: <paramref name="textRoots"/> are the roots its text may show (<see cref="RefusalTexts"/>): those of the rule, none for an entity (it does not say who reads which field).</summary>
    public static IReadOnlyList<DefinitionFieldError> CheckDeny(JsonNode? deny, IReadOnlyCollection<string>? textRoots = null)
    {
        var errors = new List<DefinitionFieldError>();
        if (deny is null) return errors;
        if (deny is not JsonArray rules) return [new("/deny", "wrong-type", "Def_Err_Type", "deny is a list of rules.")];
        for (var i = 0; i < rules.Count; i++)
        {
            if (rules[i] is not JsonObject r) { errors.Add(new($"/deny/{i}", "wrong-type", "Def_Err_Type", "A deny rule is an object.")); continue; }
            var when = Str(r["when"]);
            if (string.IsNullOrWhiteSpace(when)) errors.Add(new($"/deny/{i}/when", "required", "Def_Err_Required", "A deny rule needs a condition."));
            else if (!ExpressionCompiler.TryCompile(when, out _, out var ex, RuleRoots)) errors.Add(new($"/deny/{i}/when", ex!.Code, "Def_Err_Expression", ex.Message));
            RefusalTexts.Check(r["message"], $"/deny/{i}/message", textRoots ?? RuleRoots, errors);
        }
        return errors;
    }

    /// <summary>The first deny rule that holds for this row, with its message; null when none does.</summary>
    public static TranslatableText? Denied(JsonNode? deny, EntityRegistration e, object? entity, IReadOnlyDictionary<string, string?> values, string? userName, IReadOnlyCollection<string> roles)
        => Denied(deny, entity is null ? null : Row(entity, e), values, userName, roles);

    /// <summary>The first deny rule that holds for a row given as its values by name (a record row, SCRUM-34, or an entity row); null when none does.</summary>
    public static TranslatableText? Denied(JsonNode? deny, IReadOnlyDictionary<string, object?>? row, IReadOnlyDictionary<string, string?> values, string? userName, IReadOnlyCollection<string> roles)
        => Denied(deny, row, values, FlowUser.Of(userName, roles));

    /// <summary>SCRUM-1250 (E5): the same with the user of <see cref="FlowUser"/>, so a rule may read <c>user.employee</c> and <c>user.discipline</c> (<see cref="FlowUser.DeniedAsync"/> reads them).</summary>
    public static TranslatableText? Denied(JsonNode? deny, IReadOnlyDictionary<string, object?>? row, IReadOnlyDictionary<string, string?> values, FlowUser user)
    {
        if (deny is not JsonArray rules) return null;
        var ctx = RuleContext(row, values, user);
        foreach (var r in rules.OfType<JsonObject>())
            if (ExpressionCompiler.Compile(Str(r["when"])!, RuleRoots).EvaluateCondition(ctx))
                return r["message"]?.Deserialize<TranslatableText>(PemsJson.Options) ?? TranslatableText.Of(("en", "This is not allowed."), ("fa", "این کار مجاز نیست."));
        return null;
    }
}
