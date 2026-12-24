using System.Globalization;
using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Persistence.Context;

namespace PEMS.Web.Definitions;

// SCRUM-1350: "changes" on record.update and record.create: the step returns, as "changes" (step:{as}.changes), one line for each named field whose value differs, "label: old -> new", so a later step
// writes them into the history row of the record.
//   record.update: "changes": { "fields": { "title": "Title", "due-date": "DueDate" }, "empty": "null" }                     the row before the write with the row after it
//   record.create: "changes": { "against": "previousId", "fields": { ... } }                                                  the row whose id the value "previousId" holds with the new row
//                                                                                                                             (the next version of a record with the version it follows)
// fields (1 to 60) names a field and the label of its line, in the order of the lines; empty (default "-") stands for no value. No difference gives an empty text. A field the user may not read is left
// out, and so is the whole text when "against" names no row the user may see: the text never tells more than the user reads.
public static class RecordChanges
{
    public const string Parameter = "changes", Against = "against", Fields = "fields", Empty = "empty";
    public const int MaxFields = 60;
    private static readonly CatalogInputs Properties = CatalogInputs.Of("changes");

    public static bool Has(JsonObject? parameters) => parameters?[Parameter] is JsonObject;

    /// <summary>The definition check of <see cref="Parameter"/>.</summary>
    public static void Check(JsonObject parameters, List<DefinitionFieldError> errors)
    {
        if (parameters[Parameter] is not { } node) return;
        if (node is not JsonObject changes) { errors.Add(new("/" + Parameter, "wrong-type", "Def_Err_Type", "changes is { fields, empty, against }.")); return; }
        foreach (var p in changes) if (!Properties.Contains(p.Key)) errors.Add(new($"/{Parameter}/{p.Key}", "unknown-property", "Def_Err_UnknownProperty", $"'{p.Key}' is not a property of changes."));
        if (changes[Fields] is not JsonObject { Count: > 0 and <= MaxFields } fields || fields.Any(f => string.IsNullOrWhiteSpace(EntityJson.Str(f.Value))))
            errors.Add(new($"/{Parameter}/{Fields}", "required", "Def_Err_Required", $"fields is an object of 1 to {MaxFields} fields of the record, each with the label of its line."));
        else RecordFields.CheckNames(fields.Select(f => f.Key), $"/{Parameter}/{Fields}", errors);
        if (changes[Empty] is { } empty && EntityJson.Str(empty) is null) errors.Add(new($"/{Parameter}/{Empty}", "wrong-type", "Def_Err_Type", "empty is the text of a field without a value."));
        if (changes[Against] is { } against && EntityJson.Str(against) is not { Length: > 0 }) errors.Add(new($"/{Parameter}/{Against}", "wrong-type", "Def_Err_Type", "against names the value that holds the id of the row to compare with."));
    }

    /// <summary>A value as a line shows it: a date without its empty time, a number without trailing zeros.</summary>
    private static string Shown(object? value) => value switch
    {
        null or DBNull => "",
        DateTime d => d.TimeOfDay == TimeSpan.Zero ? d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) : d.ToString("s", CultureInfo.InvariantCulture),
        decimal n => n.ToString("0.############", CultureInfo.InvariantCulture),
        _ => EntityJson.Show(RecordValues.Shown(value)) ?? "",
    };

    /// <summary>The lines of the fields that differ between the two rows. Pure.</summary>
    public static string Text(JsonObject? parameters, IReadOnlyDictionary<string, object?> before, IReadOnlyDictionary<string, object?> after, IReadOnlySet<string>? hidden = null)
    {
        if (parameters?[Parameter] is not JsonObject changes) return "";
        var none = EntityJson.Str(changes[Empty]) ?? "-";
        var lines = new List<string>();
        foreach (var (field, label) in changes[Fields] as JsonObject ?? [])
        {
            if (hidden?.Contains(field) == true) continue;
            var (from, to) = (Shown(before.GetValueOrDefault(field)), Shown(after.GetValueOrDefault(field)));
            if (!string.Equals(from, to, StringComparison.Ordinal)) lines.Add($"{EntityJson.Str(label)}: {(from.Length == 0 ? none : from)} -> {(to.Length == 0 ? none : to)}");
        }
        return string.Join("\n", lines);
    }

    /// <summary>The text of a create: the new row against the row the value <see cref="Against"/> names; null when the step asks none, or the user sees no such row.</summary>
    public static async Task<string?> AgainstAsync(IServiceProvider services, PEMSDbContext db, RecordType type, JsonObject parameters, IReadOnlyDictionary<string, object?> row, ActionInvocation invocation, CancellationToken ct)
    {
        if (parameters[Parameter] is not JsonObject changes || EntityJson.Str(changes[Against]) is not { } name || RecordLookups.Id(invocation.Values.GetValueOrDefault(name)) is not { } id) return null;
        if (!await RecordRowAccess.CanSeeAsync(db, type, id, invocation.Roles, invocation.UserName, ct) || await RecordFields.RowAsync(db, type, id, ct) is not { } other) return null;
        return Text(parameters, other, row, type.HiddenFrom(invocation.Roles));
    }
}
