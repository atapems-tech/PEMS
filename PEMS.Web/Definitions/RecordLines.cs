using System.Globalization;
using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Application.Expressions;
using PEMS.Persistence.Context;
using PEMS.UI.Abstractions;

namespace PEMS.Web.Definitions;

// SCRUM-1250 (ERP round 1): record.create with child rows typed as lines of text (one row per line, the cells split by a separator), as a form's line editor posts them.
//
//   "lines": { "from": "items", "recordType": "shop.order-line", "parent": "order", "separator": "|", "cells": ["description", "part", "quantity", "unit"],
//              "find": { "source": "parts-by-code", "param": "code", "cell": "part" },
//              "skip": "isEmpty(line.description) and isEmpty(found.description)",
//              "values": { "description": "isEmpty(line.description) ? found.description : line.description", "quantity": "coalesce(number(line.quantity), 1)" } }
//
// from: the posted text. cells: the names of the cells of a line, in order (a missing cell is empty; every cell is trimmed; a line with only empty cells is left out).
// find: for a line whose cell has a text, the first row of the grid data source asked with that text as the request parameter (read as the signed-in user); it is the root "found"
// of the expressions (empty when there is no row, or no text). skip: an expression; when it holds the line makes no row. values: a field of the child model to an expression over
// "line" and "found". The rows are written after the record, in its transaction, through the record engine (defaults, rules, audit), with parent = the new record; the create
// right of the record decides, as for seeded rows. A refused row refuses the whole create.
public static class RecordLines
{
    public const string Parameter = "lines";
    public const int MaxCells = 12, MaxLines = 500, MaxValues = 30, MaxSeparator = 3;
    private static readonly HashSet<string> Properties = new(StringComparer.Ordinal) { "from", "recordType", "parent", "separator", "cells", "find", "skip", "values" };
    private static readonly HashSet<string> FindProperties = new(StringComparer.Ordinal) { "source", "param", "cell" };
    public static readonly IReadOnlyCollection<string> Roots = ["line", "found"];
    private static TranslatableText Msg(string en, string fa) => TranslatableText.Of(("en", en), ("fa", fa));

    public static bool Has(JsonObject? parameters) => parameters?[Parameter] is JsonObject;

    public static void Check(JsonObject? parameters, List<DefinitionFieldError> errors)
    {
        if (parameters?[Parameter] is not { } node) return;
        const string at = "/" + Parameter;
        if (node is not JsonObject lines || lines.Any(p => !Properties.Contains(p.Key)) || !RecordSql.IsName(EntityJson.Str(lines["from"])) || !RecordSql.IsTypeKey(EntityJson.Str(lines["recordType"]))
            || !RecordSql.IsName(EntityJson.Str(lines["parent"])) || EntityJson.Str(lines["separator"]) is not { Length: >= 1 and <= MaxSeparator } separator || separator.Trim().Length == 0
            || lines["cells"] is not JsonArray cells || cells.Count is < 1 or > MaxCells || cells.Any(c => !RecordSql.IsName(EntityJson.Str(c))) || cells.Select(EntityJson.Str).Distinct().Count() != cells.Count
            || lines["values"] is not JsonObject values || values.Count is < 1 or > MaxValues)
        {
            errors.Add(new(at, "wrong-type", "Def_Err_Type", "lines is { from: posted text, recordType, parent, separator, cells: [names], find: { source, param, cell }, skip: expression, values: { field: expression } }."));
            return;
        }
        var names = cells.Select(EntityJson.Str).ToList();
        if (lines["find"] is { } find && (find is not JsonObject f || f.Any(p => !FindProperties.Contains(p.Key)) || !Slug.IsValid(EntityJson.Str(f["source"])) || !RecordSql.IsName(EntityJson.Str(f["param"]))
            || !names.Contains(EntityJson.Str(f["cell"]))))
            errors.Add(new(at + "/find", "wrong-type", "Def_Err_Type", "find is { source: a grid data source key, param: the request parameter that takes the text, cell: a name of cells }."));
        foreach (var (field, expression) in values)
        {
            if (!RecordSql.IsName(field) || EntityJson.Str(expression) is not { Length: > 0 and <= 2000 } text) errors.Add(new($"{at}/values/{field}", "wrong-type", "Def_Err_Type", "A value is a field of the child model to an expression over line and found."));
            else if (!ExpressionCompiler.TryCompile(text, out _, out var error, Roots)) errors.Add(new($"{at}/values/{field}", error!.Code, "Def_Err_Expression", error.Message));
        }
        if (lines["skip"] is { } skip)
        {
            if (EntityJson.Str(skip) is not { Length: > 0 and <= 2000 } text) errors.Add(new(at + "/skip", "wrong-type", "Def_Err_Type", "skip is an expression over line and found."));
            else if (!ExpressionCompiler.TryCompile(text, out _, out var error, Roots)) errors.Add(new(at + "/skip", error!.Code, "Def_Err_Expression", error.Message));
        }
    }

    /// <summary>The lines of a posted text: each a cell name to its trimmed text (a missing cell is empty); a line whose cells are all empty is left out.</summary>
    public static List<Dictionary<string, object?>> Parse(string? text, IReadOnlyList<string> cells, string separator)
    {
        var rows = new List<Dictionary<string, object?>>();
        foreach (var raw in (text ?? "").Split('\n'))
        {
            var parts = raw.Trim('\r').Split(separator);
            var row = new Dictionary<string, object?>(StringComparer.Ordinal);
            for (var i = 0; i < cells.Count; i++) row[cells[i]] = i < parts.Length ? parts[i].Trim() : "";
            if (row.Values.Any(v => v is string { Length: > 0 })) rows.Add(row);
        }
        return rows;
    }

    /// <summary>What an expression gives, as the text a field converts: a number without a group sign, true / false, else its text; empty is none.</summary>
    public static string? Text(object? value) => value switch
    {
        null => null,
        bool b => b ? "true" : "false",
        double d => d.ToString("R", CultureInfo.InvariantCulture),
        IFormattable f => f.ToString(null, CultureInfo.InvariantCulture),
        _ => value.ToString() is { Length: > 0 } s ? s : null,
    };

    /// <summary>The values of one line (field to text), or null when the line is skipped. An expression that cannot be worked out gives no value; a skip that cannot be worked out does not skip.</summary>
    public static Dictionary<string, string?>? Work(JsonObject lines, IReadOnlyDictionary<string, object?> line, IReadOnlyDictionary<string, object?> found, DateTime now)
    {
        var context = new ExpressionContext(new Dictionary<string, object?> { ["line"] = new Dictionary<string, object?>(line, StringComparer.Ordinal), ["found"] = new Dictionary<string, object?>(found, StringComparer.Ordinal) }, now);
        if (EntityJson.Str(lines["skip"]) is { } skip)
            try { if (ExpressionCompiler.Compile(skip, Roots).EvaluateCondition(context)) return null; }
            catch (ExpressionException) { }
        var worked = new Dictionary<string, string?>(StringComparer.Ordinal);
        foreach (var (field, expression) in lines["values"] as JsonObject ?? [])
            try { worked[field] = Text(ExpressionCompiler.Compile(EntityJson.Str(expression) ?? "null", Roots).Evaluate(context)); }
            catch (ExpressionException) { worked[field] = null; }
        return worked;
    }

    /// <summary>Writes the rows of the posted lines for the new record in <paramref name="created"/>, in the running transaction. Null when all were written, else the refusal.</summary>
    internal static async Task<ActionOutcome?> WriteAsync(IServiceProvider services, PEMSDbContext db, RecordType type, JsonObject parameters, IReadOnlyDictionary<string, object?> created, ActionInvocation invocation,
        CancellationToken ct)
    {
        if (parameters[Parameter] is not JsonObject lines) return null;
        var notSetUp = ActionOutcome.Refused(Msg("The action is not set up.", "کنش درست تنظیم نشده است."));
        var cells = (lines["cells"] as JsonArray ?? []).Select(EntityJson.Str).OfType<string>().ToList();
        var rows = Parse(invocation.Values.GetValueOrDefault(EntityJson.Str(lines["from"]) ?? ""), cells, EntityJson.Str(lines["separator"]) ?? "|");
        if (rows.Count == 0) return null;
        if (rows.Count > MaxLines) return ActionOutcome.Refused(Msg($"At most {MaxLines} lines are taken.", $"حداکثر {MaxLines} ردیف پذیرفته می‌شود."));
        if (RecordLookups.Id(created.GetValueOrDefault("id")) is not { } parentId) return notSetUp;
        if (await services.GetRequiredService<RecordTypeRegistry>().GetAsync(EntityJson.Str(lines["recordType"]), ct) is not { } child
            || child.Field(EntityJson.Str(lines["parent"]) ?? "") is not { Type: "lookup" } parent || parent.Target != type.Key) return notSetUp;
        var find = lines["find"] as JsonObject;
        var none = new Dictionary<string, object?>(StringComparer.Ordinal);
        var now = DateTime.Now;
        foreach (var line in rows)
        {
            IReadOnlyDictionary<string, object?> found = none;
            if (find is not null && line.GetValueOrDefault(EntityJson.Str(find["cell"]) ?? "") is string { Length: > 0 } typed)
            {
                var result = await services.GetRequiredService<DataSourceExecutor>().QueryAsync(EntityJson.Str(find["source"]) ?? "",
                    [new(EntityJson.Str(find["param"]) ?? "", typed), new("pageSize", "1")], invocation.Culture, invocation.Roles, invocation.UserName, "core", ct);
                if (result.Status == DataStatus.Ok && result.Items?.FirstOrDefault() is IReadOnlyDictionary<string, object?> first) found = first;
            }
            if (Work(lines, line, found, now) is not { } worked) continue;
            var row = new Dictionary<string, object?>(StringComparer.Ordinal) { [parent.Name] = parentId };
            foreach (var (name, text) in worked)
            {
                if (RecordFields.Of(child, name) is not { } field) return notSetUp;
                var value = RecordValues.Convert(field, text, invocation.UserName);
                if (value is EntityJson.NotConvertible) return notSetUp;
                row[field.Name] = value;
            }
            if (await RecordWrites.CreateAsync(services, db, child, row, invocation.UserName, invocation.Roles, null, ct) is { } refused) return refused;
        }
        return null;
    }
}
