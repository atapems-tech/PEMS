using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Application.Expressions;
using PEMS.Application.Grids;
using PEMS.Persistence.Context;
using PEMS.UI.Abstractions;

namespace PEMS.Web.Definitions;

// SCRUM-1350 (ERP round 1): two inputs of a record.read with a match, for a row that must be chosen and never guessed:
//   "orderExpr": "row['on-hand'] - row['reserved']"      the rows are ordered by what the expression over the row gives ("desc": the largest first); rows that give the same are taken by id, the lowest first
//   "agree": { "fields": ["store", "bin"], "message": { "fa": "...", "en": "..." } }      every row of the match holds the same values in these fields (an empty value is a value), else the step refuses
//                                                        with the message ({name} shows a value of the step)
public static class RecordReadPick
{
    public const string OrderExpr = "orderExpr", Agree = "agree";
    public const int MaxFields = 5;
    private static readonly IReadOnlyCollection<string> Roots = ["row"];
    /// <summary>SCRUM-1383: what the text of <c>agree</c> may show: the values of the step, and <c>{rows.field}</c>, the different values of a field in the rows of the match.</summary>
    private static readonly IReadOnlyCollection<string> AgreeRoots = ["values", "rows"];

    /// <summary>The load-time check of the two inputs.</summary>
    public static void Check(JsonObject parameters, List<DefinitionFieldError> errors)
    {
        if (parameters[OrderExpr] is { } expression)
        {
            if (parameters["match"] is null || parameters["order"] is not null) errors.Add(new("/" + OrderExpr, "wrong-type", "Def_Err_Type", "orderExpr orders the rows of a match, in place of order."));
            if (EntityJson.Str(expression) is not { Length: > 0 and <= 500 } source) errors.Add(new("/" + OrderExpr, "wrong-type", "Def_Err_Type", "orderExpr is an expression over the fields of the row."));
            else if (!ExpressionCompiler.TryCompile(source, out var compiled, out var problem, Roots)) errors.Add(new("/" + OrderExpr, problem!.Code, "Def_Err_Expression", problem.Message));
            else
                try { compiled!.ToSql(_ => ("c", false), DateTime.Now); }
                catch (ExpressionException e) { errors.Add(new("/" + OrderExpr, e.Code, "Def_Err_Expression", e.Message)); }
        }
        if (parameters[Agree] is not { } node) return;
        if (parameters["match"] is null) errors.Add(new("/" + Agree, "required", "Def_Err_Required", "agree compares the rows of a match."));
        var names = CatalogInputs.Of("action:record.read.agree");
        if (node is not JsonObject agree || agree.Any(p => !names.Contains(p.Key)) || agree["fields"] is not JsonArray { Count: > 0 and <= MaxFields } fields || fields.Any(f => !RecordSql.IsName(EntityJson.Str(f))) || agree["message"] is null)
            errors.Add(new("/" + Agree, "wrong-type", "Def_Err_Type", $"agree is {{ fields, message }}: 1 to {MaxFields} fields of the record and the text of the refusal."));
        else RefusalTexts.Check(agree["message"], $"/{Agree}/message", AgreeRoots, errors);
    }

    /// <summary>The ORDER BY of <c>orderExpr</c>; null when the step has none. An expression that names no field of the type throws, as an unknown field of a where does.</summary>
    public static string? Order(RecordType type, JsonObject p, bool desc)
    {
        if (EntityJson.Str(p[OrderExpr]) is not { } source) return null;
        var (sql, _) = ExpressionCompiler.Compile(source, Roots).ToSql(
            n => RecordFields.Of(type, n) is { } f ? (RecordSql.Column(type, n), f.Type == "bool") : throw new GridQueryException($"'{n}' is not a field of {type.Key}."), DateTime.Now);
        return $"{sql}{(desc ? " DESC" : "")}, {RecordSql.Sys(type, "id")}";
    }

    /// <summary>The question "does a row of the match hold other values than the picked row in the fields of agree": the number of such rows. Null when a field is unknown or a value does not fit.</summary>
    public static (string Sql, List<object?> Parameters)? DiffersSql(RecordType type, JsonObject p, JsonObject? where, IReadOnlyDictionary<string, string?> values, IReadOnlyDictionary<string, object?> picked,
        IReadOnlyCollection<string> roles, string? userName)
    {
        var parameters = new List<object?>();
        if (Matched(type, p, where, values, roles, userName, parameters) is not { } filter) return null;
        var differs = new List<string>();
        foreach (var name in (p[Agree]?["fields"] as JsonArray ?? []).Select(EntityJson.Str).OfType<string>())
        {
            if (RecordFields.Of(type, name) is null) return null;
            var column = RecordSql.Column(type, name);
            var held = picked.GetValueOrDefault(name) is { } v and not DBNull ? v : null;
            differs.Add(held is null ? $"{column} IS NOT NULL" : $"({column} IS NULL OR {column} <> {filter.Param(held)})");
        }
        filter.Add("(" + string.Join(" OR ", differs) + ")");
        return ($"SELECT COUNT(*) FROM {RecordSql.Quoted(type.Key)}{filter.Sql};", parameters);
    }

    /// <summary>The rows of the match the user sees; null when a field is unknown or a value does not fit.</summary>
    private static RecordFilter? Matched(RecordType type, JsonObject p, JsonObject? where, IReadOnlyDictionary<string, string?> values, IReadOnlyCollection<string> roles, string? userName, List<object?> parameters)
    {
        var filter = new RecordFilter(type, parameters);
        RecordRowAccess.Apply(filter, type, roles, userName);
        filter.Fixed(where, userName);
        foreach (var (name, valueName) in p["match"] as JsonObject ?? [])
        {
            if (RecordFields.Of(type, name) is not { } field) return null;
            var value = RecordValues.ConvertHeld(field, values.GetValueOrDefault(EntityJson.Str(valueName) ?? ""), userName);
            if (value is EntityJson.NotConvertible) return null;
            filter.Add(value is null ? RecordSql.Column(type, name) + " IS NULL" : RecordSql.Column(type, name) + " = " + filter.Param(value));
        }
        return filter;
    }

    /// <summary>The refusal of a match whose rows do not agree with the picked row; null when they agree, or when the step does not ask.</summary>
    public static async Task<ActionOutcome?> RefusalAsync(IServiceProvider services, PEMSDbContext db, RecordType type, ActionInvocation invocation, IReadOnlyDictionary<string, object?> picked, CancellationToken ct)
    {
        if (invocation.Parameters is not { } p || p[Agree] is not JsonObject agree) return null;
        if (DiffersSql(type, p, p["where"] as JsonObject, invocation.Values, picked, invocation.Roles, invocation.UserName) is not { } question)
            return ActionOutcome.Refused(TranslatableText.Of(("en", "The action is not set up."), ("fa", "کنش درست تنظیم نشده است.")));
        if (Convert.ToInt32(await RecordDb.ScalarAsync(db, question.Sql, question.Parameters, ct), CultureInfo.InvariantCulture) == 0) return null;
        var message = agree["message"].Deserialize<TranslatableText>(PemsJson.Options) ?? TranslatableText.Of(("en", "The rows do not agree."), ("fa", "ردیف‌ها با هم یکی نیستند."));
        var rows = new Dictionary<string, object?>(StringComparer.Ordinal);
        if (RefusalTexts.HasSlots(message))
            foreach (var field in (agree["fields"] as JsonArray ?? []).Select(f => type.Field(EntityJson.Str(f))).OfType<RecordField>().Where(f => f.CanRead(invocation.Roles)))
            {
                var parameters = new List<object?>();
                rows[field.Name] = await RecordRules.ListAsync(db, type, field, Matched(type, p, p["where"] as JsonObject, invocation.Values, invocation.Roles, invocation.UserName, parameters)!, parameters, ct);
            }
        return ActionOutcome.Refused(RefusalTexts.Fill(message, new Dictionary<string, object?>(StringComparer.Ordinal)
            { ["values"] = invocation.Values.ToDictionary(v => v.Key, v => (object?)v.Value, StringComparer.Ordinal), ["rows"] = rows }, "values"));
    }
}
