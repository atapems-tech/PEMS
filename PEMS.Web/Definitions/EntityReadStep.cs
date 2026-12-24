using System.Globalization;
using System.Linq.Expressions;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using PEMS.Application.Definitions;
using PEMS.Application.Grids;
using PEMS.Persistence.Context;
using PEMS.UI.Abstractions;

namespace PEMS.Web.Definitions;

// SCRUM-1250 (ERP round 1): entity.read, a step of action.steps that loads one row of a registered entity for the steps after it (the entity twin of record.read).
//   { "handler": "entity.read", "as": "f",
//     "parameters": { "entity": "Example", "match": { "Code": "code" }, "where": { "IsActive": true }, "optional": true, "defaults": { "Priority": "Medium" },
//                     "texts": { "title": "Example {Code} of {Date:yyyy-MM-dd}" }, "deny": [ { "when": "row.OtherId != null", "message": { fa, en } } ], "missing": { fa, en },
//                     "permission": "Module.Action" },
//     "values": { "id": "field:exampleId" } }
// Without match the posted id names the row; with it the first row (by key) whose properties hold the named step values and the fixed where. The row is read inside the entity's row scope,
// "filter" adds the conditions equality cannot say, in the grammar of a grid's fixed where ({ "Status": { "notIn": [..] }, "Parent.IsActive": true }). The row is read
// under the entity's read right, or under the named permission when the step belongs to another module's action (as entity.update takes one). No row refuses ("missing", with or without a match, else "The record no
// longer exists."); with "optional" the step goes on and returns only "defaults". "deny" refuses on the row read (roots row, values, user). Returned for step:{as}.{name}: every readable
// property, "id" (the key) and each composed text of "texts" ({Prop}, or {Prop:format} for a date or a number).

public sealed class EntityReadAction(IServiceScopeFactory scopes, EntityCatalog catalog) : IActionHandler, IAccessGate<ActionInvocation>
{
    public const string HandlerKey = "entity.read";
    public const int MaxTexts = 10, MaxBand = 200;
    public string Key => HandlerKey;
    public IReadOnlyCollection<string>? AllowedRoles => null;
    private static readonly CatalogInputs Properties = CatalogInputs.Of("action:entity.read");
    private static readonly Regex Placeholder = new(@"\{([A-Za-z][A-Za-z0-9]*)(?::([^{}]{1,40}))?\}", RegexOptions.Compiled);
    private static readonly Regex PermissionName = new(@"^[A-Z][A-Za-z0-9]*\.[A-Za-z][A-Za-z0-9]*$", RegexOptions.Compiled);
    private static readonly Regex TextName = new("^[a-z][A-Za-z0-9]{0,40}$", RegexOptions.Compiled);
    private static TranslatableText Msg(string en, string fa) => TranslatableText.Of(("en", en), ("fa", fa));

    public IReadOnlyList<DefinitionFieldError> ValidateParameters(JsonObject? parameters)
    {
        var errors = new List<DefinitionFieldError>();
        if (parameters is null || catalog.Get(EntityJson.Str(parameters["entity"])) is not { } entity)
        {
            errors.Add(new("/entity", "required", "Def_Err_Required", "entity is the name of a registered entity."));
            return errors;
        }
        foreach (var p in parameters) if (!Properties.Contains(p.Key)) errors.Add(new("/" + p.Key, "unknown-property", "Def_Err_UnknownProperty", $"'{p.Key}' is not a parameter of entity.read."));
        void Names(string section, bool valueIsName)
        {
            if (parameters[section] is not { } node) return;
            if (node is not JsonObject o || o.Count == 0) { errors.Add(new("/" + section, "wrong-type", "Def_Err_Type", $"{section} is an object: a readable property of the entity to its value.")); return; }
            foreach (var (name, value) in o)
            {
                if (!entity.Readable.Contains(name) || entity.ClrType.GetProperty(name) is not { } pi || !EntityJson.Supported(pi.PropertyType))
                    errors.Add(new($"/{section}/{name}", "not-readable", "Def_Err_UnknownField", $"'{name}' is not a readable property of {entity.Name}."));
                else if (valueIsName ? EntityJson.Str(value) is not { Length: > 0 } : value is not (null or JsonValue) || EntityJson.Convert(pi.PropertyType, value) is EntityJson.NotConvertible)
                    errors.Add(new($"/{section}/{name}", "wrong-type", "Def_Err_Type", valueIsName ? "A match names a value of the step (text)." : "The value does not fit the property."));
            }
        }
        Names("match", true);
        Names("where", false);
        Names("defaults", false);
        if (parameters["match"] is null && parameters["where"] is not null) errors.Add(new("/match", "required", "Def_Err_Required", "where picks among the rows of a match; without match the posted id names the row."));
        if (parameters["filter"] is { } filter)
        {
            // the conditions plain equality cannot say: an operator ({ "notIn": [..] }), a value of a related row ("Parent.IsActive": true), the signed-in user; the grammar of a grid's fixed where
            if (parameters["match"] is null) errors.Add(new("/match", "required", "Def_Err_Required", "filter picks among the rows of a match; without match the posted id names the row."));
            if (filter is not JsonObject conditions || conditions.Count == 0) errors.Add(new("/filter", "wrong-type", "Def_Err_Type", "filter is an object: the conditions of a fixed where (an operator, a path, a user value)."));
            else
            {
                foreach (var (name, node) in conditions)
                    if (!EntityFilters.IsFilterForm(name, node)) errors.Add(new($"/filter/{name}", "wrong-type", "Def_Err_Type", "A plain value belongs in where; filter takes an operator, a path or a user value."));
                errors.AddRange(EntityFilters.Validate(entity, conditions, "/filter", catalog));
            }
        }
        if (parameters["optional"] is { } optional && !(optional is JsonValue ov && ov.TryGetValue<bool>(out _))) errors.Add(new("/optional", "wrong-type", "Def_Err_Type", "optional is true or false."));
        if (parameters["defaults"] is not null && !Optional(parameters)) errors.Add(new("/defaults", "required", "Def_Err_Required", "defaults are what an optional read returns when no row fits."));
        if (parameters["texts"] is { } texts)
        {
            if (texts is not JsonObject list || list.Count is 0 or > MaxTexts) errors.Add(new("/texts", "wrong-type", "Def_Err_Type", $"texts is an object of 1 to {MaxTexts} entries: a name to a text with {{Property}} places."));
            else
                foreach (var (name, value) in list)
                {
                    if (!TextName.IsMatch(name) || entity.Readable.Contains(name) || name == "id") errors.Add(new($"/texts/{name}", "invalid-name", "Def_Err_Key", "A text name starts with a small letter and is not a property of the entity or 'id'."));
                    if (EntityJson.Str(value) is not { Length: > 0 and <= 2000 } template) { errors.Add(new($"/texts/{name}", "wrong-type", "Def_Err_Type", "A text is a template (text).")); continue; }
                    foreach (Match m in Placeholder.Matches(template))
                        if (m.Groups[1].Value != "id" && !entity.Readable.Contains(m.Groups[1].Value))
                            errors.Add(new($"/texts/{name}", "not-readable", "Def_Err_UnknownField", $"'{m.Groups[1].Value}' is not a readable property of {entity.Name}."));
                }
        }
        if (parameters["band"] is { } band)
        {
            if (parameters["match"] is null) errors.Add(new("/band", "required", "Def_Err_Required", "band picks among the rows of a match."));
            StagedImportFill.CheckBand(band as JsonObject, "/band", errors);
            foreach (var part in new[] { "low", "high", "lowInclusive", "highInclusive", "by" })
                if (EntityJson.Str(band[part]) is { } limit && !entity.Readable.Contains(limit)) errors.Add(new("/band/" + part, "not-readable", "Def_Err_UnknownField", $"'{limit}' is not a readable property of {entity.Name}."));
        }
        errors.AddRange(EntityJson.CheckDeny(parameters["deny"], []));
        if (parameters["missing"] is { } missing) DataSourceDefinitionKind.CheckLabel(missing, "/missing", errors);
        if (parameters["permission"] is { } permission && !(EntityJson.Str(permission) is { } named && PermissionName.IsMatch(named))) errors.Add(new("/permission", "invalid-name", "Def_Err_Key", "permission is Module.Action."));
        return errors;
    }

    private static bool Optional(JsonObject p) => p["optional"] is JsonValue v && v.TryGetValue<bool>(out var flag) && flag;

    /// <summary>The read decision of the run: the named permission when the step names one, else the entity's own read (the whole row: field grants do not open it).</summary>
    private async Task<bool> MayReadAsync(IServiceProvider services, EntityRegistration entity, JsonObject p, IReadOnlyCollection<string> roles, CancellationToken ct)
        => EntityJson.Str(p["permission"]) is { Length: > 0 } named
            ? await services.GetRequiredService<IDefinitionAccess>().CanOpenAsync(named, roles, ct)
            : await EntityAccess.ReadableAsync(services, entity, roles, ct) is { } readable && ReferenceEquals(readable, entity.Readable);

    public async Task<bool> MayAsync(ActionInvocation invocation, CancellationToken ct)
    {
        using var scope = ActionScope.Open(scopes);
        return invocation.Parameters is { } p && catalog.Get(EntityJson.Str(p["entity"])) is { } entity && await MayReadAsync(scope.ServiceProvider, entity, p, invocation.Roles, ct);
    }

    /// <summary>A composed text: each <c>{Property}</c> is the row's value as the steps show it, <c>{Property:format}</c> the value in that format (a date, a number), <c>{id}</c> the key.</summary>
    public static string Compose(string template, EntityRegistration entity, object row)
        => Placeholder.Replace(template, m =>
        {
            var name = m.Groups[1].Value == "id" ? entity.KeyProperty : m.Groups[1].Value;
            var value = entity.ClrType.GetProperty(name)?.GetValue(row);
            return m.Groups[2].Success && value is IFormattable formattable ? formattable.ToString(m.Groups[2].Value, CultureInfo.InvariantCulture) : EntityJson.Show(value);
        });

    /// <summary>What the step returns for a row: the readable properties, the key as <c>id</c> and the composed texts.</summary>
    public static Dictionary<string, string?> Returned(EntityRegistration entity, JsonObject p, object row)
    {
        var returned = new Dictionary<string, string?>(StringComparer.Ordinal);
        foreach (var name in entity.Readable)
            if (entity.ClrType.GetProperty(name) is { } pi) returned[name] = pi.GetValue(row) is { } value ? EntityJson.Show(value) : null;
        returned["id"] = EntityJson.Show(entity.ClrType.GetProperty(entity.KeyProperty)!.GetValue(row));
        foreach (var (name, template) in p["texts"] as JsonObject ?? []) returned[name] = Compose(EntityJson.Str(template) ?? "", entity, row);
        return returned;
    }

    /// <summary>What an optional read returns when no row fits: the <c>defaults</c> as the steps show them.</summary>
    public static Dictionary<string, string?> Defaults(EntityRegistration entity, JsonObject p)
        => (p["defaults"] as JsonObject ?? []).ToDictionary(d => d.Key, d => (string?)(EntityJson.Convert(entity.ClrType.GetProperty(d.Key)!.PropertyType, d.Value) is { } value and not EntityJson.NotConvertible ? EntityJson.Show(value) : null), StringComparer.Ordinal);

    /// <summary>The conditions of the read: the key for a posted id, else each match and where entry; null when a value does not fit its property.</summary>
    public static List<(PropertyInfo Property, object? Value)>? Conditions(EntityRegistration entity, JsonObject p, IReadOnlyDictionary<string, string?> values)
    {
        var conditions = new List<(PropertyInfo, object?)>();
        if (p["match"] is not JsonObject match)
        {
            var key = entity.ClrType.GetProperty(entity.KeyProperty)!;
            if (string.IsNullOrWhiteSpace(values.GetValueOrDefault("id")) || EntityJson.Convert(key.PropertyType, values.GetValueOrDefault("id")) is not { } id || id is EntityJson.NotConvertible) return null;
            conditions.Add((key, id));
            return conditions;
        }
        foreach (var (name, valueName) in match)
        {
            var pi = entity.ClrType.GetProperty(name)!;
            var value = EntityJson.Convert(pi.PropertyType, values.GetValueOrDefault(EntityJson.Str(valueName) ?? ""));
            if (value is EntityJson.NotConvertible) return null;
            conditions.Add((pi, value));
        }
        foreach (var (name, fixedValue) in p["where"] as JsonObject ?? [])
        {
            var pi = entity.ClrType.GetProperty(name)!;
            conditions.Add((pi, EntityJson.Convert(pi.PropertyType, fixedValue)));
        }
        return conditions;
    }

    private static async Task<object?> PickAsync<T>(PEMSDbContext db, LambdaExpression? visible, string keyProperty, List<(PropertyInfo Property, object? Value)> conditions, EntityRegistration entity, IReadOnlyList<GridFilter> filters, EntityCatalog catalog, Func<IReadOnlyList<object>, object?>? among, CancellationToken ct) where T : class
    {
        var x = Expression.Parameter(typeof(T), "x");
        var rows = EntityRows.Of<T>(db, visible);
        if (filters.Count > 0) rows = EntityFilters.Apply(rows, entity, filters, catalog);
        foreach (var (property, value) in conditions)
            rows = rows.Where(Expression.Lambda<Func<T, bool>>(Expression.Equal(Expression.Property(x, property), Expression.Constant(value, property.PropertyType)), x));
        var key = typeof(T).GetProperty(keyProperty)!;
        var ordered = rows.Provider.CreateQuery<T>(Expression.Call(typeof(Queryable), nameof(Queryable.OrderBy), [typeof(T), key.PropertyType], rows.Expression, Expression.Quote(Expression.Lambda(Expression.Property(x, key), x))));
        if (among is null) return await ordered.FirstOrDefaultAsync(ct);
        return among((await ordered.Take(MaxBand).ToListAsync(ct)).Cast<object>().ToList());
    }

    /// <summary>SCRUM-1090: of the matched rows the one whose range holds the step value <c>band.value</c>, by the rule of the staged import (<see cref="StagedImportFill.Pick"/>); null when none does.</summary>
    public static object? InBand(EntityRegistration entity, JsonObject band, IReadOnlyList<object> rows, IReadOnlyDictionary<string, string?> values)
    {
        var read = rows.Select(row => (IReadOnlyDictionary<string, object?>)entity.Readable.Where(n => entity.ClrType.GetProperty(n) is not null).ToDictionary(n => n, n => entity.ClrType.GetProperty(n)!.GetValue(row), StringComparer.Ordinal)).ToList();
        var picked = StagedImportFill.Pick(band, read, values.GetValueOrDefault(EntityJson.Str(band["value"]) ?? ""));
        return picked is null ? null : rows[read.FindIndex(r => ReferenceEquals(r, picked))];
    }

    public async Task<ActionOutcome> ExecuteAsync(ActionInvocation invocation, CancellationToken ct)
    {
        using var scope = ActionScope.Open(scopes);
        var services = scope.ServiceProvider;
        var notSetUp = ActionOutcome.Refused(Msg("The action is not set up.", "کنش درست تنظیم نشده است."));
        if (invocation.Parameters is not { } p || catalog.Get(EntityJson.Str(p["entity"])) is not { } entity) return notSetUp;
        if (!await MayReadAsync(services, entity, p, invocation.Roles, ct)) return ActionOutcome.Refused(Msg("You may not do this.", "اجازه‌ی انجام این کار را ندارید."));
        var db = services.GetRequiredService<PEMSDbContext>();
        var notFound = ActionOutcome.Refused(p["missing"]?.Deserialize<TranslatableText>(PemsJson.Options) is { } missing ? missing : Msg("The record no longer exists.", "رکورد دیگر وجود ندارد."));
        object? row = null;
        if (Conditions(entity, p, invocation.Values) is { } conditions)
        {
            var filters = p["filter"] is JsonObject filter ? EntityFilters.FromWhere(filter, SignedInUser.From(services, invocation.UserName)) : [];
            var visible = entity.RowScope is null ? null : await EntityRows.VisibleAsync(services, db, entity, invocation.Roles, invocation.UserName, ct, catalog: catalog);
            row = await (Task<object?>)typeof(EntityReadAction).GetMethod(nameof(PickAsync), BindingFlags.NonPublic | BindingFlags.Static)!.MakeGenericMethod(entity.ClrType).Invoke(null, [db, visible, entity.KeyProperty, conditions, entity, filters, catalog, p["band"] is JsonObject band ? (Func<IReadOnlyList<object>, object?>)(rows => InBand(entity, band, rows, invocation.Values)) : null, ct])!;
        }
        else if (p["match"] is not null) return notSetUp;
        if (row is null) return Optional(p) ? ActionOutcome.Done(null, null, Defaults(entity, p)) : notFound;
        if (EntityJson.Denied(p["deny"], entity, row, invocation.Values, invocation.UserName, invocation.Roles) is { } denied) return ActionOutcome.Refused(denied);
        return ActionOutcome.Done(null, null, Returned(entity, p, row));
    }
}
